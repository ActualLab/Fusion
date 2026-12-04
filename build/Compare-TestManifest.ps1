#!/usr/bin/env pwsh
# Checks a test run against the baseline manifest of the test restructuring (gates G1-G3 of
# docs/plans/test-restructuring/plan.md). Every baseline case that ran in the given mode must
# exist in the run under the same name, or be resolved by a row of mapping.tsv.
# Usage: build/Compare-TestManifest.ps1 -RunPath artifacts/tests/runs/<timestamp> [-Mode fast|full]
param(
    [Parameter(Mandatory = $true)] [string] $RunPath,
    [ValidateSet('fast', 'full')] [string] $Mode = 'fast',
    [string] $PlanPath = (Join-Path $PSScriptRoot '..' 'docs' 'plans' 'test-restructuring'),
    [string[]] $KnownFlaky = @()
)
$ErrorActionPreference = 'Stop'

$manifest = Import-Csv (Join-Path $PlanPath 'baseline-manifest.tsv') -Delimiter "`t"
$mappingPath = Join-Path $PlanPath 'mapping.tsv'
$mapping = @{}
if (Test-Path $mappingPath) {
    foreach ($row in Import-Csv $mappingPath -Delimiter "`t") {
        $mapping[$row.test] = $row
    }
}

$ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
$results = @{}
foreach ($trx in Get-ChildItem $RunPath -Filter '*.trx' -File) {
    foreach ($node in (Select-Xml -Path $trx.FullName -XPath '//t:UnitTestResult' -Namespace $ns)) {
        $r = $node.Node
        $outcome = $r.outcome
        if ($results.ContainsKey($r.testName) -and $results[$r.testName] -eq 'Passed') { continue }
        $results[$r.testName] = $outcome
    }
}

$outcomeColumn = if ($Mode -eq 'full') { 'full_outcome' } else { 'fast_outcome' }
$missing = [System.Collections.Generic.List[string]]::new()
$changed = [System.Collections.Generic.List[string]]::new()
$resolvedByMapping = 0
$baselineNames = [System.Collections.Generic.HashSet[string]]::new()
foreach ($row in $manifest) {
    $expected = $row.$outcomeColumn
    if ($expected -eq 'absent') { continue }
    [void]$baselineNames.Add($row.test)
    if ($results.ContainsKey($row.test)) {
        $actual = $results[$row.test]
        $flaky = $KnownFlaky | Where-Object { $row.test -like $_ }
        if ($actual -ne $expected -and -not ($actual -eq 'Passed' -and $expected -eq 'Failed') -and -not $flaky) {
            $changed.Add("$($row.test): $expected -> $actual")
        }
        continue
    }
    $map = $mapping[$row.test]
    if ($null -eq $map) {
        $missing.Add($row.test)
        continue
    }
    if ($map.kind -like 'deleted*') { $resolvedByMapping++; continue }
    # A [RequiresDb(...)] / [RequiresRedis] / [RequiresNode] case the runner excludes when the service is down
    if ($map.kind -eq 'excluded') { $resolvedByMapping++; continue }
    if ($map.kind -eq 'full-only' -and $Mode -eq 'fast') { $resolvedByMapping++; continue }
    $targets = @($map.target -split ';\s*' | Where-Object { $_ })
    $absent = @($targets | Where-Object { -not $results.ContainsKey($_) })
    if ($targets.Count -eq 0 -or $absent.Count -ne 0) {
        $missing.Add("$($row.test) (mapped: $($map.kind) -> $($map.target); absent: $($absent -join ', '))")
    }
    else {
        $resolvedByMapping++
    }
}
$added = @($results.Keys | Where-Object { -not $baselineNames.Contains($_) })

Write-Host "Mode: $Mode; baseline cases: $($baselineNames.Count); run cases: $($results.Count); new: $($added.Count); resolved by mapping: $resolvedByMapping"
if ($changed.Count -ne 0) {
    Write-Host "Outcome changes ($($changed.Count)):" -ForegroundColor Yellow
    $changed | ForEach-Object { Write-Host "  $_" }
}
if ($missing.Count -ne 0) {
    Write-Host "Missing baseline cases ($($missing.Count)):" -ForegroundColor Red
    $missing | Select-Object -First 200 | ForEach-Object { Write-Host "  $_" }
    exit 1
}
Write-Host 'Manifest gate: OK' -ForegroundColor Green
exit 0
