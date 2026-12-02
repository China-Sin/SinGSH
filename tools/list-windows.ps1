param([int]$TargetPid = 0)

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Collections.Generic;

public class WinEnum {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

  public static List<string> Dump(int targetPid) {
    var list = new List<string>();
    EnumWindows((h, l) => {
      uint pid; GetWindowThreadProcessId(h, out pid);
      if (pid != (uint)targetPid) return true;
      var sb = new StringBuilder(256);
      GetWindowTextW(h, sb, sb.Capacity);
      RECT r; GetWindowRect(h, out r);
      list.Add("hwnd=" + h + " vis=" + IsWindowVisible(h) + " min=" + IsIconic(h)
        + " rect=(" + r.Left + "," + r.Top + ")-(" + r.Right + "," + r.Bottom + ")"
        + " size=" + (r.Right - r.Left) + "x" + (r.Bottom - r.Top)
        + " title=[" + sb.ToString() + "]");
      return true;
    }, IntPtr.Zero);
    return list;
  }
}
'@

[WinEnum]::Dump($TargetPid) | ForEach-Object { Write-Output $_ }
