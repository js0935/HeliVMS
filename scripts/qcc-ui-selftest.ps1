# Self-test for `qcc-ui.ps1 -Action tree`, with no QCC in the loop.
#
# Why this exists: reading the playback dialog's device list is the one fact the
# operator's visual check depends on ("which channel did I actually open?"), and
# every way of getting it wrong is silent. Handing TVM_GETITEMW a pointer from this
# process instead of one allocated in the target reads back an empty string - which
# looks exactly like an empty tree. A wrong window-class match finds no tree at all.
# A rect read once and reused paints every row at the same y. All three exit 0 and
# only the printed values are wrong, and the windows that would have shown it are
# the operator's eyes.
#
# The fixture is a real WinForms TreeView, i.e. the control WinForms wraps in
# 'WindowsForms10.SysTreeView32.app.0...'. That dotted class name is why the reader
# cannot match the plain class name, and this is the only place that path runs.
#
# Pure ASCII on purpose: Windows PowerShell 5.1 reads a BOM-less script as ANSI.

param(
    [int]$TimeoutSeconds = 20
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$tool = Join-Path $PSScriptRoot 'qcc-ui.ps1'
if (-not (Test-Path $tool)) { throw "not found: $tool" }

$fixturePath = Join-Path $env:TEMP ('qcc-ui-fixture-' + [Guid]::NewGuid().ToString('N') + '.ps1')
$fixture = @'
Add-Type -AssemblyName System.Windows.Forms

$form = New-Object System.Windows.Forms.Form
$form.Text = 'tree-fixture'
$form.Width = 420
$form.Height = 320
$form.StartPosition = 'Manual'
$form.Left = 40
$form.Top = 40

$tree = New-Object System.Windows.Forms.TreeView
$tree.Dock = 'Fill'
$tree.Name = 'fixtureTree'
$tree.ShowLines = $true

$dev1 = $tree.Nodes.Add('DEV-01')
$dev1.Nodes.Add('CH-01') | Out-Null
$dev1.Nodes.Add('CH-02') | Out-Null
$dev2 = $tree.Nodes.Add('DEV-02')
$dev2.Nodes.Add('CH-11') | Out-Null
$dev2.Nodes.Add('CH-12') | Out-Null
$tree.ExpandAll()
$tree.SelectedNode = $dev2.Nodes[0]

$form.Controls.Add($tree)
[System.Windows.Forms.Application]::Run($form)
'@

Set-Content -LiteralPath $fixturePath -Value $fixture -Encoding ASCII

function Invoke-TreeAction {
    param([int]$ProcessId)
    # 'Stop' (set above) turns the reader's stderr into a terminating error, which would
    # abort the retry loop on the very first "window not up yet" - the one case the loop
    # exists for. Keep 'Continue' just for this call and read the text instead.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $text = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $tool `
            -Action tree -ProcessId $ProcessId -Window 'tree-fixture' 2>&1 | Out-String
    } finally {
        $ErrorActionPreference = $previous
    }
    return $text
}

function Add-Check {
    param([string]$Name, [bool]$Ok, [string]$Detail = '')
    $script:checks.Add([pscustomobject]@{ Name = $Name; Ok = $Ok; Detail = $Detail })
}

$checks = New-Object System.Collections.Generic.List[object]
$fixtureProcess = $null
$output = ''

try {
    # -STA: WinForms requires a single-threaded apartment under powershell.exe.
    $fixtureProcess = Start-Process -FilePath 'powershell.exe' -PassThru -ArgumentList @(
        '-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', $fixturePath)

    # The window needs a moment to exist; the reader itself must not wait, so retry here.
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        $output = Invoke-TreeAction $fixtureProcess.Id
        if ($output -match 'TREE hwnd=') { break }
        Start-Sleep -Milliseconds 500
    }

    Add-Check 'reader prints a TREE header with the item count' `
        ($output -match 'TREE hwnd=\d+ pid=\d+ items=6 caret=\d+') $output

    foreach ($label in @('DEV-01', 'CH-01', 'CH-02', 'DEV-02', 'CH-11', 'CH-12')) {
        Add-Check "item '$label' is read back" ($output -match ("'" + $label + "'"))
    }

    # Indentation is the only signal that the tree was walked as a tree rather than
    # as a flat list of siblings: children are printed two spaces deeper than parents.
    # The caret column sits where the depth indent would, so the selected child (CH-11)
    # shows '  * ' - the '*' is what says depth 1, not the spaces.
    Add-Check 'parents sit at depth 0 and children at depth 1' `
        (($output -match "(?m)^  'DEV-01'") -and ($output -match "(?m)^    'CH-01'") -and
         ($output -match "(?m)^    'CH-12'"))

    # The caret is the selected device/channel; 'items=' alone cannot say which one.
    $caretLines = [regex]::Matches($output, '(?m)^\s*\* ')
    Add-Check 'exactly one item is marked as the caret' ($caretLines.Count -eq 1) "count=$($caretLines.Count)"
    Add-Check 'the caret marks the selected node (CH-11)' `
        ($output -match "(?m)^  \* 'CH-11'") $output

    # TVM_GETITEMRECT must run per item: reusing one read gives equal y for every row,
    # and a local RECT handed to the target leaves the numbers untouched (0,0 0x0).
    $rects = [regex]::Matches($output, 'rect=(-?\d+),(-?\d+) (\d+)x(\d+)')
    Add-Check 'every item has a rect' ($rects.Count -eq 6) "count=$($rects.Count)"
    if ($rects.Count -eq 6) {
        $ys = @($rects | ForEach-Object { [int]$_.Groups[2].Value })
        $sizesOk = @($rects | Where-Object { [int]$_.Groups[3].Value -gt 0 -and [int]$_.Groups[4].Value -gt 0 }).Count -eq 6
        $increasing = $true
        for ($i = 1; $i -lt $ys.Count; $i++) {
            if ($ys[$i] -le $ys[$i - 1]) { $increasing = $false }
        }
        Add-Check 'rect heights and widths are non-zero' $sizesOk
        Add-Check 'rects advance down the tree' $increasing ("ys=" + ($ys -join ','))
    }
} finally {
    if ($fixtureProcess -and -not $fixtureProcess.HasExited) {
        Stop-Process -Id $fixtureProcess.Id -Force -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath $fixturePath -Force -ErrorAction SilentlyContinue
}

$failed = @($checks | Where-Object { -not $_.Ok })
foreach ($check in $checks) {
    if ($check.Ok) { Write-Output ("PASS  " + $check.Name) }
    else { Write-Output ("FAIL  " + $check.Name + $(if ($check.Detail) { "  <- " + $check.Detail } else { '' })) }
}

if ($failed.Count -gt 0) {
    Write-Output ''
    Write-Output '--- reader output ---'
    Write-Output $output
    Write-Output ('SELFTEST FAIL: {0} of {1} checks failed' -f $failed.Count, $checks.Count)
    exit 1
}

Write-Output ('SELFTEST PASS ({0} checks)' -f $checks.Count)
exit 0
