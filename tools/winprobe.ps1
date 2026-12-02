Add-Type -TypeDefinition @'
using System;
using System.Text;
using System.Runtime.InteropServices;
public class WinProbe {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int c);
  [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
  public struct RECT { public int Left, Top, Right, Bottom; }
}
'@

$pids = @(Get-Process SkillTimer -ErrorAction SilentlyContinue | ForEach-Object { $_.Id })
if ($pids.Count -eq 0) { Write-Output 'NO-SKILLTIMER-PROCESS'; exit }
Write-Output ('pids=' + ($pids -join ','))

$found = New-Object System.Collections.ArrayList
$cb = {
  param($h, $l)
  $p = 0
  [void][WinProbe]::GetWindowThreadProcessId($h, [ref]$p)
  if ($pids -contains [int]$p) {
    $len = [WinProbe]::GetWindowTextLength($h)
    $sb = New-Object System.Text.StringBuilder ($len + 2)
    [void][WinProbe]::GetWindowText($h, $sb, $len + 1)
    $r = New-Object WinProbe+RECT
    [void][WinProbe]::GetWindowRect($h, [ref]$r)
    $ex = [WinProbe]::GetWindowLong($h, -20)
    $layered    = ($ex -band 0x00080000) -ne 0
    $transparent= ($ex -band 0x00000020) -ne 0
    $tool       = ($ex -band 0x00000080) -ne 0
    [void]$found.Add([pscustomobject]@{
      pid = $p; hwnd = $h.ToInt64(); title = $sb.ToString(); vis = [WinProbe]::IsWindowVisible($h)
      w = ($r.Right - $r.Left); h = ($r.Bottom - $r.Top); x = $r.Left; y = $r.Top
      layered = $layered; transparent = $transparent; tool = $tool })
  }
  return $true
}
[void][WinProbe]::EnumWindows($cb, [IntPtr]::Zero)
$found | ForEach-Object {
  Write-Output ('pid={0} title=[{1}] visible={2} rect={3}x{4} @({5},{6}) layered={7} clickthrough={8} toolwindow={9}' -f `
    $_.pid, $_.title, $_.vis, $_.w, $_.h, $_.x, $_.y, $_.layered, $_.transparent, $_.tool)
}
$over = $found | Where-Object { $_.layered -and $_.w -gt 200 }
if ($null -eq $over) { Write-Output 'VERDICT: no layered window found' }
else { $over | ForEach-Object { Write-Output ('VERDICT: overlay visible=' + $_.vis + ' clickthrough=' + $_.transparent) } }
