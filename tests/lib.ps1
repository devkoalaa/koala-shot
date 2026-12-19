# Funções comuns dos testes. Quem chama define $OutDir.
if (Get-Process KoalaShot -ErrorAction SilentlyContinue) { throw 'Feche o Koala Shot antes do teste.' }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices; using System.Threading;
public static class T {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string t);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, UIntPtr e);
  [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr h);
  [DllImport("user32.dll")] static extern bool CloseClipboard();
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
  public static int Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return (int)p; }
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool on);
  [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
  public static void Front(IntPtr h) {
    uint p, other = GetWindowThreadProcessId(GetForegroundWindow(), out p), mine = GetCurrentThreadId();
    AttachThreadInput(mine, other, true); SetForegroundWindow(h); AttachThreadInput(mine, other, false);
  }
  public struct R { public int L, T, Rr, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
  public static volatile bool Locked;
  public static void Lock(int ms) {
    Locked = false;
    var t = new Thread(() => { while (!OpenClipboard(IntPtr.Zero)) Thread.Sleep(5); Locked = true; Thread.Sleep(ms); CloseClipboard(); });
    t.IsBackground = true; t.Start();
    while (!Locked) Thread.Sleep(5);
  }
  public static void Keys(params byte[] k) {
    foreach (var x in k) { keybd_event(x,0,0,UIntPtr.Zero); Thread.Sleep(15); }
    for (int i=k.Length-1;i>=0;i--) { keybd_event(k[i],0,2,UIntPtr.Zero); Thread.Sleep(15); }
  }
  public static void Mouse(IntPtr h, uint m, int w, int x, int y) { PostMessage(h, m, (IntPtr)w, (IntPtr)((y<<16)|(x&0xFFFF))); }
}
'@
[void][T]::SetProcessDpiAwarenessContext([IntPtr]-4)
$CB = [System.Windows.Forms.Clipboard]
$fail = 0
function Check($name, $ok, $extra = '') { if (-not $ok) { $script:fail++ }; "{0}  {1}  {2}" -f $(if ($ok) { 'OK   ' } else { 'FALHA' }), $name, $extra }
function Pump($ms) { $sw = [Diagnostics.Stopwatch]::StartNew(); while ($sw.ElapsedMilliseconds -lt $ms) { [System.Windows.Forms.Application]::DoEvents(); Start-Sleep -Milliseconds 10 } }
function WaitWin($title, $ms = 4000) { $sw = [Diagnostics.Stopwatch]::StartNew(); do { $h = [T]::FindWindow([NullString]::Value, $title); if ($h -ne [IntPtr]::Zero) { return $h }; Pump 20 } while ($sw.ElapsedMilliseconds -lt $ms); return [IntPtr]::Zero }
function Shots { @(Get-ChildItem $OutDir -Filter 'Koala *.png' | Sort-Object Name) }
function WaitShot($n, $ms = 4000) { $sw = [Diagnostics.Stopwatch]::StartNew(); while ((Shots).Count -lt $n -and $sw.ElapsedMilliseconds -lt $ms) { Pump 30 }; (Shots).Count -ge $n }
# nunca manda teclas para um programa que o usuário abriu no meio do teste
if ($env:KOALA_SO_COM_FOCO_EM) {
  $sw = [Diagnostics.Stopwatch]::StartNew()
  while ((Get-Process -Id ([T]::Pid([T]::GetForegroundWindow()))).ProcessName -ne $env:KOALA_SO_COM_FOCO_EM) { if ($sw.ElapsedMilliseconds -gt 20000) { throw "Em uso: $((Get-Process -Id ([T]::Pid([T]::GetForegroundWindow()))).ProcessName) esta em foco" }; Start-Sleep -Milliseconds 300 }
}
$startWin = [T]::GetForegroundWindow(); $startPid = [T]::Pid($startWin)
function Press([byte[]]$keys) {
  $now = [T]::Pid([T]::GetForegroundWindow())
  if ($now -notin @(0, $PID, $startPid, $proc.Id)) { throw "Abortado: $((Get-Process -Id $now).ProcessName) entrou em foco" }
  [T]::Keys($keys)
}
$selName = "Koala Shot - sele$([char]0xE7)$([char]0xE3)o"
function Drag($h, $x1, $y1, $x2, $y2) {
  $o = [System.Windows.Forms.SystemInformation]::VirtualScreen
  $x1 -= $o.X; $x2 -= $o.X; $y1 -= $o.Y; $y2 -= $o.Y
  [T]::Mouse($h, 0x201, 1, $x1, $y1); [T]::Mouse($h, 0x200, 1, ($x1 + 30), ($y1 + 30)); [T]::Mouse($h, 0x200, 1, $x2, $y2)
}
function Drop($h, $x, $y) { $o = [System.Windows.Forms.SystemInformation]::VirtualScreen; [T]::Mouse($h, 0x202, 0, ($x - $o.X), ($y - $o.Y)) }
function Snap($path, $x, $y, $w, $hh) { $b = New-Object Drawing.Bitmap $w, $hh; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen($x, $y, 0, 0, $b.Size); $b.Save($path); $g.Dispose(); $b.Dispose() }

if (Test-Path $OutDir) { Get-ChildItem $OutDir -Filter '*.png' | Remove-Item }
New-Item -ItemType Directory -Force $OutDir | Out-Null

# guarda a área de transferência do usuário
$oldText = $null; $oldImg = $null; $oldFiles = $null
if ($CB::ContainsFileDropList()) { $oldFiles = $CB::GetFileDropList() } elseif ($CB::ContainsImage()) { $oldImg = $CB::GetImage() } elseif ($CB::ContainsText()) { $oldText = $CB::GetText() }

$cfg = Join-Path $app 'koala-shot.json'; $log = Join-Path $app 'koala-shot.log'
$cfgOld = if (Test-Path $cfg) { [IO.File]::ReadAllText($cfg) } else { $null }
[IO.File]::WriteAllText($cfg, (@{ SaveToDisk = $true; GameSound = $false; Folder = $OutDir; Shortcuts = @{ Window = @(@{ Mods = 'None'; Key = 'F9' }, $null) } } | ConvertTo-Json -Depth 5))
if (Test-Path $log) { Remove-Item $log }

function RestoreUser {
  if ($null -ne $cfgOld) { [IO.File]::WriteAllText($cfg, $cfgOld) } else { Remove-Item $cfg }
  if ($oldFiles) { $CB::SetFileDropList($oldFiles) } elseif ($oldImg) { $CB::SetImage($oldImg) } elseif ($oldText) { $CB::SetText($oldText) } else { $CB::Clear() }
}
