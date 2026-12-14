# QCC UI automation for the playback bench (ASCII only).
#
# Why this exists: the operator's visual check needs QCC sitting at the playback dialog with
# the device and date already selected, and the playback window in 4-pane at the live edge.
# Every control below is owner-drawn, so UI Automation only gives us AutomationId + HWND;
# InvokePattern is not supported and PostMessage(BM_CLICK) is what works.
#
# Control ids (QC_Live / QC_CMS_Class, QCC 3.x):
#   錄影回放 33011   即時監控 33010   1分割 33055   4分割 33056   8分割 33057
#   playback dialog: 選擇時間日期 1046   播放 1001   頻道 1047   選擇監控主機 1050
#   QC_Playback (QC_CMS_Play_Class): 4分割 33381  結尾 33378  播放 33375  暫停 33374
#                                   開頭 33370   離開 33363/33361
#
# Examples:
#   powershell -File scripts\qcc-ui.ps1 -Action dump  -Process QC_Live -Window QC_CMS
#   powershell -File scripts\qcc-ui.ps1 -Action click -Process QC_Live -Window QC_CMS -Id 33011
#   powershell -File scripts\qcc-ui.ps1 -Action clickxy -X 515 -Y 444
#   powershell -File scripts\qcc-ui.ps1 -Action shot  -Out "$env:TEMP\qcc.png"
#
# WARNING: do not send MCM_SETCURSEL / WM_NOTIFY(MCN_SELECT) to SysMonthCal32 - QC_Live exits
# and QCC restarts it (measured 2026-12-14 12:03). Click the calendar cell with -Action clickxy
# instead: the "today" cell sits at control-rect origin + (137, 196) on a 960x348 calendar.

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dump', 'click', 'clickxy', 'shot', 'date')]
    [string]$Action,

    [string]$Process = 'QC_Live',
    [string]$Window = 'QC_CMS',
    [string]$Id = '',
    [int]$X = 0,
    [int]$Y = 0,
    [int]$Year = 0,
    [int]$Month = 0,
    [int]$Day = 0,
    [string]$Out = "$env:TEMP\qcc-ui.png"
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class QccUi {
  public delegate bool EnumProc(IntPtr h, IntPtr p);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr p);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, ref SYSTEMTIME l);

  public static IntPtr FindClass(IntPtr parent, string cls, int id) {
    IntPtr found = IntPtr.Zero;
    EnumChildWindows(parent, (h, p) => {
      var sb = new StringBuilder(256);
      GetClassName(h, sb, 256);
      if (sb.ToString() == cls && (id < 0 || GetDlgCtrlID(h) == id)) { found = h; return false; }
      return true;
    }, IntPtr.Zero);
    return found;
  }
}
[StructLayout(LayoutKind.Sequential)]
public struct SYSTEMTIME {
  public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
}
"@

function Get-MainWindow {
    param([string]$Name, [string]$Title)
    $proc = Get-Process $Name -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $proc) { throw "process $Name not found" }
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
    $windows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children, $cond)
    foreach ($w in $windows) {
        if ($Title -eq '' -or $w.Current.Name -eq $Title) { return $w }
    }
    throw "window '$Title' not found in $Name"
}

switch ($Action) {
    'dump' {
        $main = Get-MainWindow $Process $Window
        Write-Output ("WINDOW name='{0}' class='{1}' rect={2}" -f $main.Current.Name, $main.Current.ClassName, $main.Current.BoundingRectangle)
        $all = $main.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition)
        foreach ($e in $all) {
            $r = $e.Current.BoundingRectangle
            Write-Output ("  {0} name='{1}' id='{2}' class='{3}' enabled={4} rect={5},{6},{7},{8}" -f `
                $e.Current.ControlType.ProgrammaticName, $e.Current.Name, $e.Current.AutomationId,
                $e.Current.ClassName, $e.Current.IsEnabled, [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height)
        }
    }
    'click' {
        if ($Id -eq '') { throw '-Id is required for -Action click' }
        $main = Get-MainWindow $Process $Window
        $target = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)))
        if (-not $target) { throw "control id=$Id not found" }
        $hwnd = $target.Current.NativeWindowHandle
        if ($hwnd -ne 0) {
            [QccUi]::PostMessage([IntPtr]$hwnd, 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
            Write-Output "posted BM_CLICK id=$Id hwnd=$hwnd"
        } else {
            $r = $target.Current.BoundingRectangle
            $cx = [int]($r.X + $r.Width / 2); $cy = [int]($r.Y + $r.Height / 2)
            [QccUi]::SetCursorPos($cx, $cy) | Out-Null
            Start-Sleep -Milliseconds 120
            [QccUi]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
            [QccUi]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
            Write-Output "clicked $cx,$cy (id=$Id has no hwnd)"
        }
    }
    'clickxy' {
        [QccUi]::SetCursorPos($X, $Y) | Out-Null
        Start-Sleep -Milliseconds 120
        [QccUi]::mouse_event(0x0002, 0, 0, 0, [IntPtr]::Zero)
        Start-Sleep -Milliseconds 60
        [QccUi]::mouse_event(0x0004, 0, 0, 0, [IntPtr]::Zero)
        Write-Output "clicked $X,$Y"
    }
    'date' {
        # Diagnostic only: reads the calendar selection. Setting it via MCM crashes QC_Live.
        $main = Get-MainWindow $Process $Window
        $cal = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'SysMonthCal32')))
        if (-not $cal) { throw 'calendar not found (is the playback dialog open?)' }
        $dlg = $main.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')))
        $r = $cal.Current.BoundingRectangle
        $st = New-Object SYSTEMTIME
        $st.wYear = [uint16]$Year; $st.wMonth = [uint16]$Month; $st.wDay = [uint16]$Day
        [QccUi]::SendMessage([IntPtr]$cal.Current.NativeWindowHandle, 0x1001, [IntPtr]::Zero, [ref]$st) | Out-Null
        Write-Output ("calendar rect={0},{1} {2}x{3}; current selection={4}-{5}-{6}" -f `
            [int]$r.X, [int]$r.Y, [int]$r.Width, [int]$r.Height, $st.wYear, $st.wMonth, $st.wDay)
        Write-Output ("today cell is at {0},{1}" -f ([int]$r.X + 137), ([int]$r.Y + 196))
        if ($dlg) { Write-Output ("dialog hwnd={0}" -f $dlg.Current.NativeWindowHandle) }
    }
    'shot' {
        Add-Type -AssemblyName System.Drawing
        $main = Get-MainWindow $Process $Window
        $r = $main.Current.BoundingRectangle
        $w = [int]$r.Width; $h = [int]$r.Height
        $bmp = New-Object System.Drawing.Bitmap($w, $h)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, (New-Object System.Drawing.Size($w, $h)))
        $bmp.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
        $g.Dispose(); $bmp.Dispose()
        Write-Output "shot $Out ${w}x${h}"
    }
}
