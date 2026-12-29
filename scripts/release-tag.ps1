param(
    [switch]$CreateTag
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $root "Directory.Build.props"
$changelogPath = Join-Path $root "CHANGELOG.md"
$artifactsDir = Join-Path $root "artifacts"

if (-not (Test-Path $propsPath)) { throw "找不到 Directory.Build.props" }
if (-not (Test-Path $changelogPath)) { throw "找不到 CHANGELOG.md" }

$props = Get-Content $propsPath -Raw
$match = [regex]::Match($props, "<Version>\s*([^<\s]+)\s*</Version>")
if (-not $match.Success) { throw "Directory.Build.props 找不到 <Version>" }
$version = $match.Groups[1].Value
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "版本號不是語意化版本：$version" }

$changelog = Get-Content $changelogPath -Raw
$heading = "## [$version]"
$start = $changelog.IndexOf($heading, [StringComparison]::Ordinal)
if ($start -lt 0) { throw "CHANGELOG.md 找不到 $heading 段落（版本不一致）" }

$rest = $changelog.Substring($start)
$next = [regex]::Match($rest.Substring($heading.Length), "(?m)^## \[")
$section = if ($next.Success) { $rest.Substring(0, $heading.Length + $next.Index).TrimEnd() } else { $rest.TrimEnd() }

$notes = @(
    "# HeliVMS v$version",
    "",
    $section
) -join "`n"

New-Item -ItemType Directory -Force -Path $artifactsDir | Out-Null
$notesPath = Join-Path $artifactsDir "release-notes-v$version.md"
Set-Content -Path $notesPath -Value $notes -Encoding UTF8

Write-Host "版本：$version（與 CHANGELOG 一致）"
Write-Host "版本說明：$notesPath"
Write-Host "標籤：v$version"

if ($CreateTag) {
    Push-Location $root
    try {
        $existing = git tag --list "v$version"
        if ($existing) {
            throw "標籤 v$version 已存在"
        }
        git tag -a "v$version" -F $notesPath
        Write-Host "已建立 annotated tag v$version（尚未 push；請執行 git push origin v$version）"
    } finally {
        Pop-Location
    }
} else {
    Write-Host "（預設不建立標籤；確認後加 -CreateTag，再 git push origin v$version）"
}
