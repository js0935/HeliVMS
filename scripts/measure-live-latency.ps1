# 量測即時監看的延遲與更新率（單一 RTSP 來源，比對幾種 ffmpeg 緩衝選項）
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File scripts\measure-live-latency.ps1 `
#       -Url rtsp://192.168.1.50:554/stream1 -Seconds 20
#
#   # 只量預設與某個 -max_delay（微秒由 -MaxDelayMs 換算）
#   powershell -ExecutionPolicy Bypass -File scripts\measure-live-latency.ps1 `
#       -Url rtsp://192.168.1.50:554/stream1 -Variants default,max_delay -MaxDelayMs 200
#
# 為什麼需要它（REMAINING-WORK §2 列 7）：QCV8001 有「緩衝長度／頻寬限制」設定，
# 但 HeliVMS 的即時監看沒有量過「改 ffmpeg 緩衝選項到底省不省延遲／掉不掉幀」。
# 沒量就加設定只是多一個沒人懂的旋鈕，所以先量：這支腳本用與 RtspClient 同一組
# 參數（-rtsp_transport tcp、-use_wallclock_as_timestamps 1、-progress pipe:2），
# 只換緩衝選項，回報每一種的「幀數／平均 fps／延遲中位數／延遲最大」。
#
# 延遲怎麼算：-use_wallclock_as_timestamps 會把每個封包的時間戳改成「本機收到它的
# 牆鐘時刻」，-progress 每秒吐出的 out_time_us 就是最後一格解出來的時刻（微秒）；
# 延遲 = 現在牆鐘 − out_time_us，即「這條串流現在離現場多遠」（與主視窗診斷列同一口徑）。
#
# 變體：
#   default   - 與 RtspClient 完全相同（不帶緩衝選項）
#   max_delay - 額外帶 -max_delay <MaxDelayMs*1000>（解封裝器最大延遲，微秒）
#   nobuffer  - 額外帶 -fflags nobuffer（盡量不緩衝）
#
# 輸出同時印在畫面上並寫到 %TEMP%\helivms-live-latency.txt。

param(
    [Parameter(Mandatory = $true)][string]$Url,
    [int]$Seconds = 20,
    [string[]]$Variants = @('default', 'max_delay', 'nobuffer'),
    [int]$MaxDelayMs = 200,
    [string]$Ffmpeg = ''
)

$ErrorActionPreference = 'Stop'

function Resolve-Ffmpeg {
    param([string]$Explicit)
    if (-not [string]::IsNullOrWhiteSpace($Explicit)) { return $Explicit }
    if (-not [string]::IsNullOrWhiteSpace($env:HELIVMS_FFMPEG)) { return $env:HELIVMS_FFMPEG }
    $cmd = Get-Command ffmpeg -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    throw '找不到 ffmpeg：請用 -Ffmpeg 指定，或設定 HELIVMS_FFMPEG 環境變數。'
}

function Get-Median([double[]]$values) {
    if ($values.Count -eq 0) { return [double]::NaN }
    $sorted = $values | Sort-Object
    $mid = [int][Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 1) { return $sorted[$mid] }
    return ($sorted[$mid - 1] + $sorted[$mid]) / 2
}

$ffmpegPath = Resolve-Ffmpeg -Explicit $Ffmpeg
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("url=$Url seconds=$Seconds maxDelayMs=$MaxDelayMs ffmpeg=$ffmpegPath")
$lines.Add('variant  frames  fps   latency_ms_median  latency_ms_max  errors')
$lines.Add('-------  ------  ----  -----------------  --------------  ------')

foreach ($variant in $Variants) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ffmpegPath
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardOutput = $true
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true

    # 與 RtspClient.BuildDecodeArguments 同一組前段參數，只換緩衝選項。
    # 注意：Windows PowerShell 5.1（.NET Framework）沒有 ProcessStartInfo.ArgumentList，
    # 只能組 Arguments 字串；每個參數各自加雙引號，避免路徑含空白時被拆開。
    $ffArgs = @('-hide_banner', '-loglevel', 'error', '-rtsp_transport', 'tcp',
                '-use_wallclock_as_timestamps', '1')
    switch ($variant) {
        'max_delay' { $ffArgs += @('-max_delay', ([string]($MaxDelayMs * 1000))) }
        'nobuffer' { $ffArgs += @('-fflags', 'nobuffer') }
        'default' { }
        default { throw "未知的變體「$variant」（可用：default、max_delay、nobuffer）" }
    }
    $ffArgs += @('-progress', 'pipe:2', '-stats_period', '1', '-i', $Url, '-an', '-f', 'null', '-')
    $psi.Arguments = ($ffArgs | ForEach-Object { '"' + ($_ -replace '"', '\"') + '"' }) -join ' '

    $proc = [System.Diagnostics.Process]::Start($psi)
    $latencies = New-Object System.Collections.Generic.List[double]
    $errors = New-Object System.Collections.Generic.List[string]
    $lastFrame = -1
    $lastFps = ''
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)

    # ReadLineAsync＋Wait(500)：同步的 ReadLine 會在「ffmpeg 還活著但沒吐字」時卡死，
    # 逾時就永遠不會被檢查到（連不上的來源就是這種情況）。
    $reader = $proc.StandardError
    $pending = $reader.ReadLineAsync()
    while ([DateTime]::UtcNow -lt $deadline -and -not $proc.HasExited) {
        if (-not $pending.Wait(500)) { continue }
        $line = $pending.Result
        if ($null -eq $line) { break }
        $pending = $reader.ReadLineAsync()
        if ($line -match '^out_time_us=(\d+)$') {
            $us = [double]$Matches[1]
            if ($us -gt 0) {
                $nowMs = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                $latencies.Add($nowMs - ($us / 1000.0))
            }
        }
        elseif ($line -match '^frame=(\d+)$') { $lastFrame = [int]$Matches[1] }
        elseif ($line -match '^fps=(.+)$') { $lastFps = $Matches[1] }
        elseif ($line.Trim().Length -gt 0 -and $errors.Count -lt 3) { $errors.Add($line.Trim()) }
    }

    # 注意：Windows PowerShell 5.1（.NET Framework）沒有 Kill(bool entireProcessTree)，只有 Kill()。
    try { if (-not $proc.HasExited) { $proc.Kill() } } catch { }
    try { $proc.WaitForExit(5000) | Out-Null } catch { }

    $samples = $latencies.ToArray()
    $median = if ($samples.Count -gt 0) { [Math]::Round((Get-Median $samples), 0) } else { 'n/a' }
    $max = if ($samples.Count -gt 0) { [Math]::Round(($samples | Measure-Object -Maximum).Maximum, 0) } else { 'n/a' }
    $fpsText = if ([string]::IsNullOrWhiteSpace($lastFps)) { 'n/a' } else { $lastFps }
    $errText = if ($errors.Count -gt 0) { ($errors -join ' | ') } else { '' }

    $row = '{0,-7}  {1,6}  {2,-4}  {3,-17}  {4,-14}  {5}' -f $variant, $lastFrame, $fpsText, $median, $max, $errText
    $lines.Add($row)
    Write-Output $row
}

$outPath = Join-Path $env:TEMP 'helivms-live-latency.txt'
[System.IO.File]::WriteAllLines($outPath, $lines, (New-Object System.Text.UTF8Encoding($false)))
Write-Output ''
Write-Output "結果已寫到 $outPath"
