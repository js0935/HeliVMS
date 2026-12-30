param(
    [string]$Baseline = "",
    [string]$Current = "",
    [double]$ThresholdPercent = 25,
    [switch]$UpdateBaseline
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Baseline)) { $Baseline = Join-Path $root "benchmarks\results\baseline" }
if ([string]::IsNullOrWhiteSpace($Current)) { $Current = Join-Path $root "BenchmarkDotNet.Artifacts\results" }

# 機器雜訊較大的基準放寬門檻（§351）：Media 純解析（奈秒級）與 WebApi HTTP 端點。
$overrides = @{
    "MediaProbeBenchmarks.ParseDuration"          = 50
    "MediaProbeBenchmarks.ParseFrameTimestamps"   = 50
    "WebApiEndpointBenchmarks.GetAccessModels"    = 50
    "WebApiEndpointBenchmarks.GetHealth"          = 50
}

function Get-CsvFiles([string]$path) {
    if (Test-Path $path -PathType Leaf) { return @(Get-Item $path) }
    if (-not (Test-Path $path)) { return @() }
    return @(Get-ChildItem -Path $path -Filter "*-report.csv" | Where-Object { $_.Name -notlike "BenchmarkRun-joined-*" })
}

function ConvertTo-Nanoseconds([string]$text) {
    $value = ($text -replace '"', '' -replace ',', '').Trim()
    if ($value -match '^([0-9]+(\.[0-9]+)?)\s*(ns|μs|µs|us|ms|s)$') {
        $number = [double]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture)
        switch ($Matches[3]) {
            "ns" { return $number }
            "μs" { return $number * 1000 }
            "µs" { return $number * 1000 }
            "us" { return $number * 1000 }
            "ms" { return $number * 1000000 }
            "s"  { return $number * 1000000000 }
        }
    }
    return $null
}

function Read-Metrics([string]$path) {
    $metrics = @{}
    foreach ($file in Get-CsvFiles $path) {
        $type = $file.BaseName -replace '^HeliVMS\.Benchmarks\.', '' -replace '-report$', ''
        $rows = Import-Csv -Path $file.FullName
        if ($rows.Count -eq 0) { continue }
        $byMethod = @{}
        foreach ($row in $rows) {
            $method = $row.Method
            if ([string]::IsNullOrWhiteSpace($method)) { continue }
            $ns = ConvertTo-Nanoseconds $row.Mean
            if ($null -eq $ns) { continue }
            $job = if ($row.PSObject.Properties.Name -contains 'Job') { $row.Job } else { '' }
            $entry = @{ Ns = $ns; Job = $job }
            if (-not $byMethod.ContainsKey($method)) {
                $byMethod[$method] = $entry
            } elseif ($job -eq "ShortRun" -and $byMethod[$method].Job -ne "ShortRun") {
                $byMethod[$method] = $entry
            }
        }
        foreach ($method in $byMethod.Keys) {
            $metrics["$type.$method"] = $byMethod[$method].Ns
        }
    }
    return $metrics
}

function Format-Ns([double]$ns) {
    if ($ns -ge 1000000000) { return "{0:0.##} s" -f ($ns / 1000000000) }
    if ($ns -ge 1000000) { return "{0:0.##} ms" -f ($ns / 1000000) }
    if ($ns -ge 1000) { return "{0:0.##} us" -f ($ns / 1000) }
    return "{0:0.#} ns" -f $ns
}

if ($UpdateBaseline) {
    $files = Get-CsvFiles $Current
    if ($files.Count -eq 0) {
        Write-Host "找不到目前的基準結果：$Current（先執行 --quick 跑一次）"
        exit 2
    }
    New-Item -ItemType Directory -Force -Path $Baseline | Out-Null
    Get-ChildItem -Path $Baseline -Filter "*-report.csv" -ErrorAction SilentlyContinue | Remove-Item -Force
    foreach ($file in $files) {
        Copy-Item -Path $file.FullName -Destination (Join-Path $Baseline $file.Name) -Force
    }
    Write-Host "已更新基線（$($files.Count) 個 CSV）：$Baseline"
    exit 0
}

$baseMetrics = Read-Metrics $Baseline
$currentMetrics = Read-Metrics $Current
if ($baseMetrics.Count -eq 0) {
    Write-Host "找不到基線結果：$Baseline（先執行 dotnet run -c Release --project benchmarks\HeliVMS.Benchmarks -- --quick，再以 -UpdateBaseline 建立基線）"
    exit 2
}
if ($currentMetrics.Count -eq 0) {
    Write-Host "找不到目前結果：$Current（先執行 dotnet run -c Release --project benchmarks\HeliVMS.Benchmarks -- --quick）"
    exit 2
}

$regressions = 0
$warns = 0
$ok = 0
Write-Host ("基準比較（門檻預設 {0}%；Media／WebApi 放寬 50%）" -f $ThresholdPercent)
Write-Host ("{0,-52} {1,12} {2,12} {3,9} {4,7}  {5}" -f "Benchmark", "Baseline", "Current", "Delta", "Limit", "Status")

foreach ($key in ($baseMetrics.Keys | Sort-Object)) {
    $base = [double]$baseMetrics[$key]
    $limit = if ($overrides.ContainsKey($key)) { $overrides[$key] } else { $ThresholdPercent }
    if (-not $currentMetrics.ContainsKey($key)) {
        Write-Host ("{0,-52} {1,12} {2,12} {3,9} {4,7}  {5}" -f $key, (Format-Ns $base), "-", "-", ("{0}%" -f $limit), "MISSING")
        $regressions += 1
        continue
    }
    $current = [double]$currentMetrics[$key]
    $delta = if ($base -gt 0) { (($current - $base) / $base) * 100.0 } else { 0.0 }
    $status = if ($delta -gt $limit) { "REGRESSION" } elseif ($delta -gt ($limit * 0.5)) { "WARN" } else { "OK" }
    if ($status -eq "REGRESSION") { $regressions += 1 } elseif ($status -eq "WARN") { $warns += 1 } else { $ok += 1 }
    Write-Host ("{0,-52} {1,12} {2,12} {3,8:0.0}% {4,7}  {5}" -f $key, (Format-Ns $base), (Format-Ns $current), $delta, ("{0}%" -f $limit), $status)
}

foreach ($key in ($currentMetrics.Keys | Sort-Object)) {
    if (-not $baseMetrics.ContainsKey($key)) {
        Write-Host ("{0,-52} {1,12} {2,12} {3,9} {4,7}  {5}" -f $key, "-", (Format-Ns ([double]$currentMetrics[$key])), "-", "-", "NEW")
    }
}

Write-Host ("結果：OK {0}／WARN {1}／REGRESSION {2}（MISSING 視為 REGRESSION）" -f $ok, $warns, $regressions)
if ($regressions -gt 0) {
    Write-Host "有基準超過門檻，請檢查變更或確認後以 -UpdateBaseline 更新基線。"
    exit 1
}
exit 0
