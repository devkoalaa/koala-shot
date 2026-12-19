# Publica a versão do src\KoalaShot.csproj no GitHub Releases, com o KoalaShot.exe anexado.
# É de lá que o Koala Shot de cada pessoa baixa a atualização sozinho.
# Antes de rodar: suba o <Version> no .csproj, faça o commit e o push. Requer o GitHub CLI (gh).
param([string]$Notes = '')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$version = ([xml](Get-Content src\KoalaShot.csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$tag = "v$version"

if (git status --porcelain) { throw 'Há mudanças sem commit.' }
git fetch --quiet origin
if ((git rev-parse HEAD) -ne (git rev-parse '@{u}')) { throw 'O commit atual não está no GitHub: faça o push antes.' }
if (git ls-remote --tags origin "refs/tags/$tag") { throw "A versão $version já foi publicada. Suba o <Version> no .csproj." }

# compila em pasta separada, para não precisar fechar o Koala Shot que está aberto
$out = Join-Path $env:TEMP "koala-shot-$version"
dotnet publish src\KoalaShot.csproj -c Release -o $out --nologo -v minimal
if ($LASTEXITCODE) { throw 'A compilação falhou.' }

if ($Notes) { gh release create $tag "$out\KoalaShot.exe" --title "Koala Shot $version" --notes $Notes }
else { gh release create $tag "$out\KoalaShot.exe" --title "Koala Shot $version" --generate-notes }
if ($LASTEXITCODE) { throw 'Não publicou a versão.' }
Write-Host "Koala Shot $version publicado."
