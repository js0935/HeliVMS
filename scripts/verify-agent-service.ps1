# 2-2 Windows 服務錄影切換：一鍵自檢（需要系統管理員）
#
# 用法（系統管理員 PowerShell）：
#   powershell -ExecutionPolicy Bypass -File scripts\verify-agent-service.ps1
#
# 做什麼（照 docs/FIELD-VERIFICATION-CHECKLISTS.md §1 的第 1～4、6～7 步）：
#   1. 找 HeliVMS.Agent.exe（publish\HeliVMS\agent 或 App bin\agent 或同目錄）
#   2. sc create（binPath=<agent exe>、start= auto）＋ sc description
#   3. sc start → 等 5 秒 → sc query（STATE : 4 RUNNING）
#   4. 看 C:\HeliVMSData\recording.heartbeat（或 HELIVMS_DATA）的 ProcessId／UpdatedUtc，
#      等 35 秒再看一次（排程週期 30 秒 → 有更新＝服務真的在錄）
#   5. sc stop → sc delete（收尾，回到原狀）
#
# 輸出同時印在畫面上並寫到 %TEMP%\helivms-agent-verify.txt。
# 注意：第 3 步服務啟動後會真的開始錄影（會起 ffmpeg、寫段到錄影根目錄），
#       腳本結尾會停止並卸載服務；「關閉桌面仍錄」那一步（先開桌面再關掉）要另外手動做。

$ErrorActionPreference = 'Continue'
$service = 'HeliVMS.Agent'
$report = Join-Path $env:TEMP 'helivms-agent-verify.txt'
$lines = New-Object System.Collections.Generic.List[string]

function Log([string]$text) {
    $lines.Add($text)
    Write-Host $text
}

function RunSc([string[]]$scArgs) {
    $out = (& sc.exe @scArgs 2>&1 | Out-String).Trim()
    $code = $LASTEXITCODE
    Log ("sc " + ($scArgs -join ' ') + "  -> exit=$code")
    if ($out.Length -gt 0) { Log $out }
    return $code
}

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Log "FAIL 不是系統管理員（$($identity.Name)）：請以『以系統管理員身分執行』重跑本腳本"
    $lines | Set-Content -Encoding UTF8 $report
    Write-Host "報告：$report"
    exit 1
}

Log "== 2-2 服務錄影切換自檢 $(Get-Date -Format o) =="
Log "user=$($identity.Name)"

$candidates = @(
    (Join-Path $PSScriptRoot '..\publish\HeliVMS\agent\HeliVMS.Agent.exe'),
    (Join-Path $PSScriptRoot '..\src\HeliVMS.App\bin\Release\net10.0-windows\agent\HeliVMS.Agent.exe'),
    (Join-Path $PSScriptRoot '..\publish\HeliVMS\HeliVMS.Agent.exe')
) | ForEach-Object { [IO.Path]::GetFullPath($_) }

$exe = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $exe) {
    Log "FAIL 找不到 HeliVMS.Agent.exe（試過：$($candidates -join ' ; ')）"
    $lines | Set-Content -Encoding UTF8 $report
    Write-Host "報告：$report"
    exit 1
}

Log "agent=$exe"

# 1. 基準
$baseline = (& sc.exe query $service 2>&1 | Out-String)
Log "== baseline sc query =="
Log $baseline.Trim()
$exists = $baseline -notmatch '1060'

# 2. 安裝（已存在就跳過 create，避免 1073）
if (-not $exists) {
    RunSc @('create', $service, 'binPath=', $exe, 'start=', 'auto', 'DisplayName=', 'HeliVMS Agent') | Out-Null
    RunSc @('description', $service, 'HeliVMS background recording agent (single recording owner lease).') | Out-Null
}
else {
    Log 'INFO 服務已存在，跳過 create'
}

Log '== sc qc =='
RunSc @('qc', $service) | Out-Null

# 3. 啟動
RunSc @('start', $service) | Out-Null
Start-Sleep -Seconds 5
Log '== sc query after start =='
RunSc @('query', $service) | Out-Null

# 4. 心跳（資料根：HELIVMS_DATA 或 C:\HeliVMSData）
$root = if ($env:HELIVMS_DATA) { $env:HELIVMS_DATA } else { 'C:\HeliVMSData' }
$heartbeat = Join-Path $root 'recording.heartbeat'
Log "heartbeat=$heartbeat exists=$(Test-Path $heartbeat)"
if (Test-Path $heartbeat) { Log (Get-Content $heartbeat -Raw).Trim() }
Start-Sleep -Seconds 35
if (Test-Path $heartbeat) {
    Log '== heartbeat after 35s =='
    Log (Get-Content $heartbeat -Raw).Trim()
    Log ("heartbeat mtime=" + (Get-Item $heartbeat).LastWriteTime.ToString('o'))
}

# 5. 收尾：停止＋卸載
RunSc @('stop', $service) | Out-Null
Start-Sleep -Seconds 3
RunSc @('delete', $service) | Out-Null
Start-Sleep -Seconds 2
Log '== sc query after delete =='
RunSc @('query', $service) | Out-Null

Log '== done =='
$lines | Set-Content -Encoding UTF8 $report
Write-Host "報告：$report"
