# Teste de ponta a ponta: abre o app real, aperta as teclas reais e confere a área de transferência.
# Usa a tela por alguns segundos. Guarda e devolve texto/imagem/arquivos que estavam copiados.
param([string]$OutDir = (Join-Path $env:TEMP 'koala-e2e'))
$ErrorActionPreference = 'Stop'
$app = Join-Path $PSScriptRoot '..\app' | Resolve-Path | Select-Object -ExpandProperty Path
. (Join-Path $PSScriptRoot 'lib.ps1')

# alvo conhecido: metade vermelha, metade azul, em 200,200 tamanho 600x400
$f = New-Object System.Windows.Forms.Form
$f.FormBorderStyle = 'None'; $f.StartPosition = 'Manual'; $f.AutoScaleMode = 'None'; $f.TopMost = $true; $f.ShowInTaskbar = $false
$f.Bounds = New-Object Drawing.Rectangle 200, 200, 600, 400
$f.Add_Paint({ param($s, $e) $e.Graphics.FillRectangle([Drawing.Brushes]::Red, 0, 0, 300, 400); $e.Graphics.FillRectangle([Drawing.Brushes]::Blue, 300, 0, 300, 400) })
$f.Show(); Pump 300

$proc = Start-Process (Join-Path $app 'KoalaShot.exe') -PassThru
try {
  Check 'app abre mostrando o painel' ((WaitWin 'Koala Shot' 8000) -ne [IntPtr]::Zero)
  Pump 500

  # o painel fecha sozinho quando outra janela vem para a frente
  [T]::Front($f.Handle); Pump 600
  Check 'painel fecha ao sair dele' (-not [T]::IsWindowVisible([T]::FindWindow([NullString]::Value, 'Koala Shot')))

  # 1. Print Screen + arrastar
  $before = [T]::GetForegroundWindow(); Press @(0x2C); $h = WaitWin $selName
  Check 'Print Screen abre a seleção' ($h -ne [IntPtr]::Zero)
  Pump 300
  Check 'seleção está com o foco do teclado' ([T]::GetForegroundWindow() -eq $h)
  Drag $h 400 300 599 449; Pump 200
  Snap (Join-Path $OutDir 'ver-selecao.png') 160 160 680 480
  Drop $h 599 449
  Check 'arquivo salvo' (WaitShot 1)
  Check 'foco volta para o programa anterior' ([T]::GetForegroundWindow() -eq $before)
  Pump 400
  $img = $CB::GetImage()
  Check 'imagem copiada tem 200x150' ($img -and $img.Width -eq 200 -and $img.Height -eq 150) "$($img.Width)x$($img.Height)"
  $file = New-Object Drawing.Bitmap (Shots)[0].FullName
  $bad = 0; $bmp = New-Object Drawing.Bitmap $img
  for ($y = 0; $y -lt 150; $y += 3) { for ($x = 0; $x -lt 200; $x++) {
    $want = if ($x -lt 100) { [Drawing.Color]::Red.ToArgb() } else { [Drawing.Color]::Blue.ToArgb() }
    if ($bmp.GetPixel($x, $y).ToArgb() -ne $want -or $file.GetPixel($x, $y).ToArgb() -ne $want) { $bad++ } } }
  $file.Dispose()
  Check 'pixels exatos (cópia e arquivo)' ($bad -eq 0) "$bad errados"
  Check 'formato PNG também disponível' ($CB::ContainsData('PNG'))
  Snap (Join-Path $OutDir 'ver-aviso.png') ([System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Right - 400) ([System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Bottom - 116) 392 108

  # 2. Win+Shift+S + clique = janela inteira
  Press @(0x5B, 0x10, 0x53); $h = WaitWin $selName
  Check 'Win+Shift+S abre o Koala Shot' ($h -ne [IntPtr]::Zero)
  Pump 300
  $o = [System.Windows.Forms.SystemInformation]::VirtualScreen
  [T]::Mouse($h, 0x201, 1, (450 - $o.X), (350 - $o.Y)); [T]::Mouse($h, 0x202, 0, (450 - $o.X), (350 - $o.Y))
  [void](WaitShot 2); Pump 400
  $img = $CB::GetImage(); Check 'clique captura a janela (600x400)' ($img.Width -eq 600 -and $img.Height -eq 400) "$($img.Width)x$($img.Height)"

  # 3. Esc cancela sem mexer em nada
  $CB::SetText('intacto'); Press @(0x2C); $h = WaitWin $selName; Pump 300; Press @(0x1B); Pump 500
  Check 'Esc cancela e preserva o que estava copiado' ([T]::FindWindow([NullString]::Value, $selName) -eq [IntPtr]::Zero -and $CB::GetText() -eq 'intacto' -and (Shots).Count -eq 2)

  # 4. Ctrl+Print Screen = monitor
  Press @(0x11, 0x2C); [void](WaitShot 3); Pump 500
  $img = $CB::GetImage(); $m = [System.Windows.Forms.Screen]::FromPoint([System.Windows.Forms.Cursor]::Position).Bounds
  Check 'Ctrl+Print Screen copia o monitor' ($img.Width -eq $m.Width -and $img.Height -eq $m.Height) "$($img.Width)x$($img.Height)"

  # 4b. atalho configurado (F9 = janela ativa) e recorte da última captura
  [void][T]::SetForegroundWindow($f.Handle); Pump 200; Press @(0x78); [void](WaitShot 4); Pump 400
  $img = $CB::GetImage(); Check 'F9 configurado captura a janela ativa' ($img.Width -eq 600 -and $img.Height -eq 400) "$($img.Width)x$($img.Height)"
  Press @(0x10, 0x2C); $h = WaitWin $selName; Pump 300
  Press @(0x43); Pump 150   # o último print abre desenhando: C escolhe a ferramenta de recorte
  $s =[System.Windows.Forms.Screen]::FromPoint([System.Windows.Forms.Cursor]::Position).Bounds
  $cx = $s.X + ($s.Width - 600) / 2; $cy = $s.Y + ($s.Height - 400) / 2
  Drag $h ($cx + 250) ($cy + 50) ($cx + 349) ($cy + 109); Pump 150
  Snap (Join-Path $OutDir 'ver-recorte.png') ($cx - 100) ($cy - 60) 800 520
  Drop $h ($cx + 349) ($cy + 109); Pump 300
  Press @(0x0D); [void](WaitShot 5); Pump 400   # Enter copia a área recortada
  $bmp = New-Object Drawing.Bitmap $CB::GetImage()
  Check 'recortar a última captura' ($bmp.Width -eq 100 -and $bmp.Height -eq 60 -and $bmp.GetPixel(10, 10).ToArgb() -eq [Drawing.Color]::Red.ToArgb() -and $bmp.GetPixel(90, 50).ToArgb() -eq [Drawing.Color]::Blue.ToArgb()) "$($bmp.Width)x$($bmp.Height)"

  # 5. outro programa trava a área de transferência por 2,5 s
  $CB::SetText('velho'); Press @(0x2C); $h = WaitWin $selName; Pump 300
  Drag $h 400 300 499 399; [T]::Lock(2500); Drop $h 499 399; Pump 3500
  $img = $CB::GetImage(); Check 'copia mesmo com 2,5 s de trava' ($img -and $img.Width -eq 100) "$($img.Width)x$($img.Height)"

  # 6. trava longa demais: avisa e mantém o arquivo
  $CB::SetText('velho'); Press @(0x2C); $h = WaitWin $selName; Pump 300
  Drag $h 400 300 499 399; [T]::Lock(7000); Drop $h 499 399; Pump 6200
  Snap (Join-Path $OutDir 'ver-aviso-erro.png') ([System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Right - 400) ([System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea.Bottom - 116) 392 108
  Check 'trava de 7 s: avisa e o arquivo está salvo' ((Shots).Count -eq 7 -and [IO.File]::ReadAllText($log) -match 'travada por')
  Pump 1500

  # 7. 20 capturas seguidas
  $memBefore = (Get-Process -Id $proc.Id).PrivateMemorySize64 / 1MB
  $good = 0
  for ($i = 1; $i -le 20; $i++) {
    $CB::SetText("x$i"); Press @(0x2C); $h = WaitWin $selName; Pump 120
    $w = 100 + $i; Drag $h 400 300 (399 + $w) 399; Drop $h (399 + $w) 399; [void](WaitShot (7 + $i)); Pump 300
    $img = $CB::GetImage(); if ($img -and $img.Width -eq $w) { $good++ }
  }
  Check '20 capturas seguidas' ($good -eq 20) "$good/20"

  # 8. o conteúdo sobrevive ao app
  Pump 500; $mem = [math]::Round((Get-Process -Id $proc.Id).PrivateMemorySize64 / 1MB)
  Stop-Process -Id $proc.Id; $proc.WaitForExit(); Pump 300
  $img = $CB::GetImage(); Check 'imagem continua copiada com o app fechado' ($img -and $img.Width -eq 120)
  Check 'memória não cresce com o uso' ($mem - $memBefore -lt 15) "$([math]::Round($memBefore)) MB antes das 20 capturas, $mem MB depois"
}
finally {
  if (-not $proc.HasExited) { Stop-Process -Id $proc.Id }
  $f.Close()
  [void][T]::SetForegroundWindow($startWin)
  RestoreUser
}
'--- log'; Get-Content $log -Encoding UTF8 | Select-Object -First 14
"Falhas: $fail"
exit $fail
