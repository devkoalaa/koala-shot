using System.Diagnostics;

namespace KoalaShot;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--wait", var pid]) // reabrindo como administrador: espera a instância antiga sair
        {
            try { using var old = Process.GetProcessById(int.Parse(pid)); old.WaitForExit(10_000); }
            catch (ArgumentException) { /* já saiu */ }
        }

        EventWaitHandle signal;
        try { signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\KoalaShot.Open"); }
        catch (UnauthorizedAccessException) { return; } // já está aberto como administrador
        using var mutex = new Mutex(true, @"Local\KoalaShot.Instance", out bool first);
        if (!first) { signal.Set(); return; }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write("Erro não tratado: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Erro fatal: " + e.ExceptionObject);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        Application.Run(new TrayApp(signal, quiet: args.Contains("--background")));
        signal.Dispose();
    }
}
