# 清除孤兒 ffmpeg／ffprobe（父行程已不存在的）
#
# 用法（系統管理員 PowerShell）：
#   powershell -ExecutionPolicy Bypass -File scripts\cleanup-orphan-ffmpeg.ps1          # 只列出
#   powershell -ExecutionPolicy Bypass -File scripts\cleanup-orphan-ffmpeg.ps1 -Kill   # 列出並終止
#
# 為什麼需要：服務（HeliVMS.Agent，LocalSystem）被停止／逾時終止後，它的 ffmpeg 子行程不會跟著結束，
# 會繼續寫 .tmp、佔磁碟（2026-12-16 現場：13 個孤兒）。這些孤兒屬 LocalSystem，一般帳號砍不掉，
# 需要系統管理員。只砍「父行程已不存在」的 ffmpeg／ffprobe；服務或桌面正在錄的（父行程還活著）不動。
#
# 輸出同時印在畫面上並寫到 %TEMP%\helivms-orphan-ffmpeg.txt。

param([switch]$Kill)

$ErrorActionPreference = 'Continue'
$report = Join-Path $env:TEMP 'helivms-orphan-ffmpeg.txt'
$lines = New-Object System.Collections.Generic.List[string]

function Log([string]$text) {
    $lines.Add($text)
    Write-Host $text
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Log "FAIL 不是系統管理員（$($identity.Name)）：請以『以系統管理員身分執行』重跑本腳本"
    $lines | Set-Content -Encoding UTF8 $report
    Write-Host "報告：$report"
    exit 1
}

Log "== 清除孤兒 ffmpeg $(Get-Date -Format o) =="
Log "user=$($identity.Name)"

$all = @(Get-CimInstance Win32_Process)
$alive = @{}
foreach ($p in $all) {
    $alive[[int]$p.ProcessId] = $true
}

$targets = @($all | Where-Object {
    ($_.Name -ieq 'ffmpeg.exe' -or $_.Name -ieq 'ffprobe.exe') -and
    ([int]$_.ParentProcessId -le 0 -or -not $alive.ContainsKey([int]$_.ParentProcessId))
})

if ($targets.Count -eq 0) {
    Log '沒有孤兒 ffmpeg／ffprobe。'
} else {
    Log ("找到 {0} 個孤兒：" -f $targets.Count)
    foreach ($t in $targets) {
        Log ("  pid={0} parent={1} start={2} {3}" -f $t.ProcessId, $t.ParentProcessId, $t.CreationDate, $t.Name)
    }

    if ($Kill) {
        $killed = 0
        foreach ($t in $targets) {
            try {
                Stop-Process -Id ([int]$t.ProcessId) -Force -ErrorAction Stop
                $killed++
            } catch {
                Log ("  終止失敗 pid={0}: {1}" -f $t.ProcessId, $_.Exception.Message)
            }
        }
        Log ("已終止 {0} / {1} 個孤兒。" -f $killed, $targets.Count)
    } else {
        Log '（只列出；加上 -Kill 才會終止）'
    }
}

$lines | Set-Content -Encoding UTF8 $report
Write-Host "報告：$report"
