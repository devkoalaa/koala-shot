# Testa a captura com um jogo falso em tela cheia (tests\Harness) e a tela de atalhos. Usa a tela por uns 40 s.
param([string]$OutDir = (Join-Path $env:TEMP 'koala-games'))
$ErrorActionPreference = 'Stop'
$app = Join-Path $PSScriptRoot '..\app' | Resolve-Path | Select-Object -ExpandProperty Path
$harness = Join-Path $PSScriptRoot 'Harness\bin\Release\net8.0-windows\Harness.exe'
. (Join-Path $PSScriptRoot 'lib.ps1')
$status = Join-Path $OutDir 'status.txt'
function IsGreen($path) {
  $b = New-Object Drawing.Bitmap $path; $bad = 0
  for ($y = 5; $y -lt $b.Height; $y += 25) { for ($x = 5; $x -lt $b.Width; $x += 25) { $c = $b.GetPixel($x, $y); if ($c.R -ne 0 -or [math]::Abs($c.G - 200) -gt 1 -or [math]::Abs($c.B - 80) -gt 1) { $bad++ } } }
  $r = "$($b.Width)x$($b.Height), $bad pontos errados"; $b.Dispose(); return @(($bad -eq 0), $r)
}
$proc = Start-Process (Join-Path $app 'KoalaShot.exe') -ArgumentList '--background' -PassThru
$game = $null
try {
  Pump 3500
  $n = 0
  foreach ($case in @(@('exclusive', '', 'tela cheia'), @('exclusive', 'DISABLEDXMAXIMIZEDWINDOWEDMODE', 'tela cheia exclusiva antiga'), @('borderless', '', 'janela sem borda'))) {
    Get-ChildItem $OutDir -Filter 'status.txt*' | Remove-Item
    $env:__COMPAT_LAYER = $case[1]
    $game = Start-Process $harness -ArgumentList 'game', $case[0], '6', "`"$status`"" -PassThru
    $env:__COMPAT_LAYER = $null
    $sw = [Diagnostics.Stopwatch]::StartNew(); while (-not (Test-Path "$status.pronto") -and $sw.ElapsedMilliseconds -lt 8000) { Pump 30 }
    Pump 500
    if ([T]::Pid([T]::GetForegroundWindow()) -ne $game.Id) { throw 'Abortado: o jogo falso não ficou em foco' }
    $t = [Diagnostics.Stopwatch]::StartNew()
    [T]::Keys([byte[]]@(0x2C)); $n++; $saved = WaitShot $n; $ms = $t.ElapsedMilliseconds
    Check "$($case[2]): Print Screen captura na hora" $saved "$ms ms"
    Pump 500
    Check "$($case[2]): nenhuma janela do Koala por cima" ([T]::FindWindow([NullString]::Value, $selName) -eq [IntPtr]::Zero -and [T]::FindWindow([NullString]::Value, 'Koala Shot - aviso') -eq [IntPtr]::Zero)
    $game.WaitForExit()
    if ($saved) {
      $g = IsGreen (Shots)[$n - 1].FullName; Check "$($case[2]): imagem certa" $g[0] $g[1]
      $img = $CB::GetImage(); Check "$($case[2]): copiada" ($null -ne $img) "$($img.Width)x$($img.Height)"
    }
    $s = Get-Content $status -Raw
    Check "$($case[2]): jogo não perdeu foco nem tela cheia" ($s -match 'foco_perdido=0 tela_cheia_perdida=0') $s
    Pump 700
  }

  # tela de atalhos, com o Koala fechado para o teclado ir só para ela
  Stop-Process -Id $proc.Id; $proc.WaitForExit()
  Get-ChildItem $OutDir -Filter 'status.txt*' | Remove-Item
  $game = Start-Process $harness -ArgumentList 'shortcuts', "`"$status`"" -PassThru
  $sw = [Diagnostics.Stopwatch]::StartNew(); while (-not (Test-Path "$status.pronto") -and $sw.ElapsedMilliseconds -lt 8000) { Pump 30 }
  Pump 200; $h = WaitWin 'Koala Shot'
  $at = @{}; Get-Content "$status.pronto" -Encoding UTF8 | ForEach-Object { $p = $_ -split ';'; $at[$p[0]] = @([int]$p[1], [int]$p[2]) }
  function Click($id) { $p = $at[$id]; [T]::Mouse($h, 0x200, 0, $p[0], $p[1]); [T]::Mouse($h, 0x201, 1, $p[0], $p[1]); [T]::Mouse($h, 0x202, 0, $p[0], $p[1]); Pump 250 }
  function TypeKeys([byte[]]$k) { if ([T]::GetForegroundWindow() -ne $h) { throw 'Abortado: o painel perdeu o foco' }; [T]::Keys($k); Pump 250 }
  Click 'atalho Area 0'; TypeKeys @(0x41)             # A sozinho: recusado, continua gravando
  TypeKeys @(0x11, 0x10, 0x58)                        # Ctrl+Shift+X: aceito
  Click 'atalho Area 1'; TypeKeys @(0x08)             # limpa o alternativo
  Click 'atalho Monitor 0'; TypeKeys @(0x11, 0x10, 0x58); TypeKeys @(0x77)  # repetido: recusado; F8: aceito
  TypeKeys @(0x1B)                                    # Esc fecha o painel
  if (-not $game.WaitForExit(3000)) { throw 'o painel não fechou' }
  $s = Get-Content $status -Raw -Encoding UTF8
  Check 'painel grava, recusa e limpa atalhos' ($s -match 'Area=Ctrl\+Shift\+X,-\|Monitor=F8,-\|') $s
}
finally {
  if ($game -and -not $game.HasExited) { Stop-Process -Id $game.Id }
  if (-not $proc.HasExited) { Stop-Process -Id $proc.Id }
  [void][T]::SetForegroundWindow($startWin)
  RestoreUser
}
'--- log'; Get-Content $log -Encoding UTF8
"Falhas: $fail"
exit $fail
