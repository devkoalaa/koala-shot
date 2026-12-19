using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace KoalaShot;

internal enum UpdateOutcome { UpToDate, Ready, Failed }

internal readonly record struct UpdateResult(UpdateOutcome Outcome, Version? Version = null, string? Error = null);

/// <summary>
/// Atualização pelo GitHub Releases. Baixa o KoalaShot.exe da versão mais nova, confere e troca o arquivo
/// no disco com o programa aberto; a versão nova passa a valer quando ele reiniciar.
/// </summary>
internal static class Updater
{
    private const string Repository = "devkoalaa/koala-shot";
    private const string LatestApi = $"https://api.github.com/repos/{Repository}/releases/latest";
    private const string DownloadPrefix = $"https://github.com/{Repository}/releases/download/";
    private const string AssetName = "KoalaShot.exe";
    public const string ReleasesPage = $"https://github.com/{Repository}/releases/latest";

    private static bool _running;

    /// <summary>Versão já trocada no disco, esperando o programa reiniciar.</summary>
    public static Version? Pending { get; private set; }

    private static string Exe => Environment.ProcessPath!;
    private static string Old => Exe + ".old";
    private static string Fresh => Exe + ".new";

    /// <summary>Apaga o que sobrou da atualização anterior. Chamado ao iniciar.</summary>
    public static void CleanUp()
    {
        foreach (string file in new[] { Old, Fresh })
            try { File.Delete(file); }
            catch (Exception ex) { Log.Write($"Não apagou {Path.GetFileName(file)}: {ex.Message}"); }
    }

    public static async Task<UpdateResult> CheckAsync()
    {
        if (Pending is not null) return new(UpdateOutcome.Ready, Pending);
        if (_running) return new(UpdateOutcome.UpToDate);
        _running = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("KoalaShot/" + AppVersion.Text);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            using var answer = await http.GetAsync(LatestApi, timeout.Token);
            if (answer.StatusCode == HttpStatusCode.NotFound) return new(UpdateOutcome.UpToDate); // nenhuma versão publicada
            answer.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(timeout.Token));
            var release = doc.RootElement;

            string tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v'), out var parsed)) throw new InvalidDataException($"Versão ilegível: {tag}");
            var latest = AppVersion.Normalize(parsed);
            if (latest <= AppVersion.Current) return new(UpdateOutcome.UpToDate);

            var asset = release.GetProperty("assets").EnumerateArray()
                .FirstOrDefault(a => a.GetProperty("name").GetString() == AssetName);
            if (asset.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"A versão {latest} não traz o {AssetName}");
            string url = asset.GetProperty("browser_download_url").GetString() ?? "";
            if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) throw new InvalidDataException("Endereço de download inesperado");
            long size = asset.GetProperty("size").GetInt64();
            string? digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;

            await DownloadAsync(http, url, timeout.Token);
            Verify(size, digest);
            Swap();

            Pending = latest;
            Log.Write($"Atualização {latest} baixada; vale ao reiniciar");
            return new(UpdateOutcome.Ready, latest);
        }
        catch (Exception ex)
        {
            Log.Write("Atualização falhou: " + ex.Message);
            try { File.Delete(Fresh); } catch { /* fica para o próximo início */ }
            return new(UpdateOutcome.Failed, Error: ex is OperationCanceledException ? "A internet demorou demais." : ex.Message);
        }
        finally { _running = false; }
    }

    private static async Task DownloadAsync(HttpClient http, string url, CancellationToken cancel)
    {
        using var download = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel);
        download.EnsureSuccessStatusCode();
        await using var file = new FileStream(Fresh, FileMode.Create, FileAccess.Write, FileShare.None);
        await download.Content.CopyToAsync(file, cancel);
    }

    /// <summary>O arquivo baixado tem que ser exatamente o que o GitHub diz ter publicado.</summary>
    private static void Verify(long size, string? digest)
    {
        if (new FileInfo(Fresh).Length != size) throw new InvalidDataException("O download veio incompleto");
        const string prefix = "sha256:";
        if (digest is null || !digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;
        using var file = File.OpenRead(Fresh);
        string hash = Convert.ToHexString(SHA256.HashData(file));
        if (!hash.Equals(digest[prefix.Length..], StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("O download veio corrompido");
    }

    /// <summary>O Windows deixa renomear um programa aberto: o antigo sai do caminho e o novo assume o nome.</summary>
    private static void Swap()
    {
        File.Delete(Old);
        File.Move(Exe, Old);
        try { File.Move(Fresh, Exe); }
        catch { File.Move(Old, Exe); throw; }
    }
}
