# Gera app\KoalaShot.exe, um executável único que já leva o .NET dentro. Feche o Koala Shot antes de rodar.
$ErrorActionPreference = 'Stop'
dotnet publish "$PSScriptRoot\src\KoalaShot.csproj" -c Release -o "$PSScriptRoot\app" --nologo -v minimal
exit $LASTEXITCODE
