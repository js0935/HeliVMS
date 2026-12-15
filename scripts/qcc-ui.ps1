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
#   powershell -File scripts\qcc-ui.ps1 -Action tree  -Process QC_Live -Window QC_CMS
#   powershell -File scripts\qcc-ui.ps1 -Action tree  -ProcessId 1234 -Window QC_CMS -Id 1052
#   powershell -File scripts\qcc-ui.ps1 -Action shot  -Out "$env:TEMP\qcc.png"
#
# Why 'tree': the playback dialog's device list is a SysTreeView32. UI Automation exposes the
# control but not its items (owner-drawn), so "which device/channel is selected" - the one fact
# the visual check depends on - is only readable through the common control's own messages.
# 'tree' prints every item with its client rect and marks the caret item with '*'.
#
# WARNING: do not send MCM_SETCURSEL / WM_NOTIFY(MCN_SELECT) to SysMonthCal32 - QC_Live exits
# and QCC restarts it (measured 2026-12-14 12:03). Click the calendar cell with -Action clickxy
# instead: the "today" cell sits at control-rect origin + (137, 196) on a 960x348 calendar.

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('dump', 'click', 'clickxy', 'shot', 'date', 'tree')]
    [string]$Action,

    [string]$Process = 'QC_Live',
    [string]$Window = 'QC_CMS',
    [int]$ProcessId = 0,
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
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(
      IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
  [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
  [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr VirtualAllocEx(
      IntPtr proc, IntPtr addr, UIntPtr size, uint type, uint protect);
  [DllImport("kernel32.dll", SetLastError = true)] public static extern bool VirtualFreeEx(
      IntPtr proc, IntPtr addr, UIntPtr size, uint type);
  [DllImport("kernel32.dll", SetLastError = true)] public static extern bool WriteProcessMemory(
      IntPtr proc, IntPtr addr, byte[] buf, UIntPtr size, out UIntPtr written);
  [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadProcessMemory(
      IntPtr proc, IntPtr addr, byte[] buf, UIntPtr size, out UIntPtr read);
  [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);

  // SMTO_ABORTIFHUNG: a modal/hung QCC must not hang the probe (SendMessage would).
  public static bool Send(IntPtr h, uint msg, IntPtr w, IntPtr l, out IntPtr result) {
    return SendMessageTimeout(h, msg, w, l, 0x0002, 2000, out result) != IntPtr.Zero;
  }

  public static IntPtr FindClass(IntPtr parent, string cls, int id) {
    IntPtr found = IntPtr.Zero;
    EnumChildWindows(parent, (h, p) => {
      var sb = new StringBuilder(256);
      GetClassName(h, sb, 256);
      var name = sb.ToString();
      // WinForms hosts the common control in a subclassed window class
      // (WindowsForms10.SysTreeView32.app.0....); the dotted-segment match keeps the
      // self-test fixture usable without loosening this to "anything containing".
      if ((name == cls || name.Contains("." + cls + ".")) &&
          (id < 0 || GetDlgCtrlID(h) == id)) { found = h; return false; }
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
    param([string]$Name, [string]$Title, [int]$ProcessId = 0)
    if ($ProcessId -le 0) {
        $proc = Get-Process $Name -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $proc) { throw "process $Name not found" }
        $ProcessId = $proc.Id
    }
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $ProcessId)
    $windows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children, $cond)
    foreach ($w in $windows) {
        if ($Title -eq '' -or $w.Current.Name -eq $Title) { return $w }
    }
    throw "window '$Title' not found in process $ProcessId"
}

# --- SysTreeView32 reader -------------------------------------------------
# TVM_GETITEMW takes a POINTER, and a pointer from this process means nothing in the target:
# the TVITEMW, its text buffer and the RECT all have to live in the target's memory
# (VirtualAllocEx + Read/WriteProcessMemory). Sending the local pointer instead "succeeds"
# and reads back an empty string, which is indistinguishable from an empty tree.
$TVM_GETITEMRECT = 0x1104
$TVM_GETCOUNT = 0x1105
$TVM_GETNEXTITEM = 0x110A
$TVM_GETITEMW = 0x113E
$TVGN_ROOT = 0
$TVGN_NEXT = 1
$TVGN_CHILD = 4
$TVGN_CARET = 9
$TREE_ITEM_OFF = 0
$TREE_TEXT_OFF = 64
$TREE_RECT_OFF = 1088
$TREE_MEM_SIZE = 2048
$TREE_TEXT_CHARS = 512

function Invoke-TreeMessage {
    param([IntPtr]$Hwnd, [uint32]$Message, [IntPtr]$WParam, [IntPtr]$LParam)
    $result = [IntPtr]::Zero
    if (-not [QccUi]::Send($Hwnd, $Message, $WParam, $LParam, [ref]$result)) {
        throw ("SysTreeView32 message 0x{0:X4} timed out (is the window responding?)" -f $Message)
    }
    return $result
}

function Read-TreeItemText {
    param([IntPtr]$Hwnd, [IntPtr]$Proc, [IntPtr]$Mem, [IntPtr]$Item)
    $buf = New-Object byte[] 56
    [BitConverter]::GetBytes([uint32]0x0011).CopyTo($buf, 0)   # TVIF_HANDLE | TVIF_TEXT
    [BitConverter]::GetBytes([int64]$Item).CopyTo($buf, 8)     # hItem
    [BitConverter]::GetBytes([int64]($Mem.ToInt64() + $TREE_TEXT_OFF)).CopyTo($buf, 24)  # pszText
    [BitConverter]::GetBytes([int32]$TREE_TEXT_CHARS).CopyTo($buf, 32)                   # cchTextMax
    $written = [UIntPtr]::Zero
    if (-not [QccUi]::WriteProcessMemory($Proc, $Mem, $buf, [UIntPtr]::new($buf.Length), [ref]$written)) {
        throw 'WriteProcessMemory(TVITEMW) failed'
    }
    Invoke-TreeMessage $Hwnd $TVM_GETITEMW ([IntPtr]::Zero) $Mem | Out-Null
    $text = New-Object byte[] ($TREE_TEXT_CHARS * 2)
    $read = [UIntPtr]::Zero
    if (-not [QccUi]::ReadProcessMemory($Proc, [IntPtr]($Mem.ToInt64() + $TREE_TEXT_OFF), $text, [UIntPtr]::new($text.Length), [ref]$read)) {
        throw 'ReadProcessMemory(item text) failed'
    }
    $s = [Text.Encoding]::Unicode.GetString($text)
    $nul = $s.IndexOf([char]0)
    if ($nul -ge 0) { $s = $s.Substring(0, $nul) }
    return $s
}

function Read-TreeItemRect {
    param([IntPtr]$Hwnd, [IntPtr]$Proc, [IntPtr]$Mem, [IntPtr]$Item)
    # TVM_GETITEMRECT overloads RECT.left with the item handle.
    $buf = New-Object byte[] 16
    [BitConverter]::GetBytes([int64]$Item).CopyTo($buf, 0)
    $written = [UIntPtr]::Zero
    [QccUi]::WriteProcessMemory($Proc, [IntPtr]($Mem.ToInt64() + $TREE_RECT_OFF), $buf, [UIntPtr]::new(16), [ref]$written) | Out-Null
    Invoke-TreeMessage $Hwnd $TVM_GETITEMRECT ([IntPtr]1) ([IntPtr]($Mem.ToInt64() + $TREE_RECT_OFF)) | Out-Null
    $rect = New-Object byte[] 16
    $read = [UIntPtr]::Zero
    [QccUi]::ReadProcessMemory($Proc, [IntPtr]($Mem.ToInt64() + $TREE_RECT_OFF), $rect, [UIntPtr]::new(16), [ref]$read) | Out-Null
    $l = [BitConverter]::ToInt32($rect, 0); $t = [BitConverter]::ToInt32($rect, 4)
    $r = [BitConverter]::ToInt32($rect, 8); $b = [BitConverter]::ToInt32($rect, 12)
    return @{ X = $l; Y = $t; W = ($r - $l); H = ($b - $t) }
}

function Show-TreeItems {
    param([IntPtr]$Hwnd, [IntPtr]$Proc, [IntPtr]$Mem, [IntPtr]$Item, [int]$Depth, [IntPtr]$Caret)
    while ($Item -ne [IntPtr]::Zero) {
        $text = Read-TreeItemText $Hwnd $Proc $Mem $Item
        $rect = Read-TreeItemRect $Hwnd $Proc $Mem $Item
        $mark = ' '
        if ($Item -eq $Caret) { $mark = '*' }
        Write-Output ("{0}{1} '{2}' rect={3},{4} {5}x{6}" -f ('  ' * $Depth), $mark, $text, $rect.X, $rect.Y, $rect.W, $rect.H)
        $child = Invoke-TreeMessage $Hwnd $TVM_GETNEXTITEM ([IntPtr]$TVGN_CHILD) $Item
        if ($child -ne [IntPtr]::Zero) { Show-TreeItems $Hwnd $Proc $Mem $child ($Depth + 1) $Caret }
        $Item = Invoke-TreeMessage $Hwnd $TVM_GETNEXTITEM ([IntPtr]$TVGN_NEXT) $Item
    }
}

switch ($Action) {
    'dump' {
        $main = Get-MainWindow $Process $Window $ProcessId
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
        $main = Get-MainWindow $Process $Window $ProcessId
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
        $main = Get-MainWindow $Process $Window $ProcessId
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
    'tree' {
        $main = Get-MainWindow $Process $Window $ProcessId
        $parent = [IntPtr]$main.Current.NativeWindowHandle
        $ctrlId = -1
        if ($Id -ne '') { $ctrlId = [int]$Id }
        $hwnd = [QccUi]::FindClass($parent, 'SysTreeView32', $ctrlId)
        if ($hwnd -eq [IntPtr]::Zero) {
            throw "SysTreeView32 not found under '$Window' (pass -Id to pick a specific tree)"
        }
        $treePid = [uint32]0
        [QccUi]::GetWindowThreadProcessId($hwnd, [ref]$treePid) | Out-Null
        # PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_QUERY_INFORMATION
        $proc = [QccUi]::OpenProcess(0x0438, $false, $treePid)
        if ($proc -eq [IntPtr]::Zero) {
            $err = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
            throw ("OpenProcess({0}) failed: {1}" -f $treePid, [ComponentModel.Win32Exception]::new($err).Message)
        }
        $mem = [IntPtr]::Zero
        try {
            # MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE
            $mem = [QccUi]::VirtualAllocEx($proc, [IntPtr]::Zero, [UIntPtr]::new($TREE_MEM_SIZE), 0x3000, 0x04)
            if ($mem -eq [IntPtr]::Zero) { throw 'VirtualAllocEx failed' }
            $count = Invoke-TreeMessage $hwnd $TVM_GETCOUNT ([IntPtr]::Zero) ([IntPtr]::Zero)
            $caret = Invoke-TreeMessage $hwnd $TVM_GETNEXTITEM ([IntPtr]$TVGN_CARET) ([IntPtr]::Zero)
            Write-Output ("TREE hwnd={0} pid={1} items={2} caret={3}" -f $hwnd, $treePid, $count, $caret)
            $root = Invoke-TreeMessage $hwnd $TVM_GETNEXTITEM ([IntPtr]$TVGN_ROOT) ([IntPtr]::Zero)
            if ($root -eq [IntPtr]::Zero) { Write-Output 'TREE has no items' }
            else { Show-TreeItems $hwnd $proc $mem $root 0 $caret }
        } finally {
            if ($mem -ne [IntPtr]::Zero) { [QccUi]::VirtualFreeEx($proc, $mem, [UIntPtr]::Zero, 0x8000) | Out-Null }
            [QccUi]::CloseHandle($proc) | Out-Null
        }
    }
    'shot' {
        Add-Type -AssemblyName System.Drawing
        $main = Get-MainWindow $Process $Window $ProcessId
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
