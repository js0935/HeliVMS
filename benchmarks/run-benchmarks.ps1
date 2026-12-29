param(
    [switch]$InProcess = $true,
    [string]$Filter = "*"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "benchmarks\HeliVMS.Benchmarks\HeliVMS.Benchmarks.csproj"

Push-Location $root
try {
    $env:DOTNET_CLI_UI_LANGUAGE = "en"
    dotnet build $project -c Release --nologo -v q
    $argsList = @("run", "-c", "Release", "--no-build", "--project", $project, "--", "--filter", $Filter)
    if ($InProcess) {
        $argsList += "--inProcess"
    } else {
        $argsList += @("--buildTimeout", "600")
    }
    dotnet @argsList
} finally {
    Pop-Location
}
