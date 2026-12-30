param(
    [switch]$SkipBenchmarks,
    [double]$ThresholdPercent = 25
)

# §353 一鍵驗證：11 個 .NET 測試專案 → Web vitest → 效能基準（--quick）＋門檻比較。
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_UI_LANGUAGE = "en"

$projects = @(
    "HeliVMS.Alarms.Tests",
    "HeliVMS.Api.Tests",
    "HeliVMS.App.Tests",
    "HeliVMS.Devices.Tests",
    "HeliVMS.Licensing.Tests",
    "HeliVMS.Media.Tests",
    "HeliVMS.Qctek.Tests",
    "HeliVMS.Recording.Tests",
    "HeliVMS.Rtc.Tests",
    "HeliVMS.Shared.Tests",
    "HeliVMS.Storage.Tests"
)

$failed = @()
Push-Location $root
try {
    foreach ($name in $projects) {
        Write-Host "===== dotnet test $name ====="
        dotnet test "tests\$name\$name.csproj" -c Release --nologo -v q
        if ($LASTEXITCODE -ne 0) {
            $failed += $name
        }
    }

    Write-Host "===== npm test -- --run (src\HeliVMS.Web) ====="
    Push-Location "src\HeliVMS.Web"
    try {
        npm test -- --run
        if ($LASTEXITCODE -ne 0) {
            $failed += "vitest"
        }
    } finally {
        Pop-Location
    }

    if (-not $SkipBenchmarks) {
        Write-Host "===== benchmarks (--quick) ====="
        dotnet run -c Release --project "benchmarks\HeliVMS.Benchmarks\HeliVMS.Benchmarks.csproj" -- --quick
        if ($LASTEXITCODE -ne 0) {
            $failed += "benchmarks"
        } else {
            Write-Host "===== bench-compare ====="
            powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\bench-compare.ps1" -ThresholdPercent $ThresholdPercent
            $compareCode = $LASTEXITCODE
            if ($compareCode -eq 2) {
                Write-Host "找不到基線（結束碼 2）：先執行 scripts\bench-compare.ps1 -UpdateBaseline 建立基線；本次略過門檻判定。"
            } elseif ($compareCode -ne 0) {
                $failed += "bench-compare"
            }
        }
    } else {
        Write-Host "已指定 -SkipBenchmarks：略過效能基準與門檻比較。"
    }

    if ($failed.Count -gt 0) {
        Write-Host ("驗證失敗：" + ($failed -join ", "))
        exit 1
    }

    Write-Host "驗證全部通過。"
    exit 0
} finally {
    Pop-Location
}
