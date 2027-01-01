[CmdletBinding()]
param([string]$Results = (Join-Path $PSScriptRoot 'results'))
# Independent of the JS parser and of the .NET scheduler. Recompute the main
# table directly from exported photo assignments, without the generated runs.
$ErrorActionPreference = 'Stop'
function Assert-StudyValue([double]$Actual,[double]$Expected,[string]$Label) {
    if ([double]::IsNaN($Actual) -or [math]::Abs($Actual - $Expected) -gt 0.000002) {
        throw "$Label differs ($Actual vs $Expected)"
    }
}
$rows = @(Import-Csv -LiteralPath (Join-Path $Results 'assignments.csv') -Encoding UTF8)
$summary = @(Import-Csv -LiteralPath (Join-Path $Results 'summary.csv') -Encoding UTF8 | Where-Object { $_.scope -eq 'all' })
$manifest = @(Import-Csv -LiteralPath (Join-Path $Results 'inputs.csv') -Encoding UTF8)
if ($rows.Count -ne 24200 -or $summary.Count -ne 22 -or $manifest.Count -ne 550) { throw 'Incomplete results' }
$known = @{}
$hashes = [Collections.Generic.HashSet[string]]::new()
foreach ($item in $manifest) {
    if (-not $hashes.Add($item.source_sha256)) { throw 'Duplicate input digest' }
    $known.Add("$($item.seed)/$($item.id)",$item)
}
$groups = @{}
foreach ($row in $rows) {
    $id = "$($row.seed)/$($row.id)"
    $src = $known[$id]
    if ($null -eq $src -or $row.prediction_ms -ne $src.prediction_ms) { throw "Unknown forecast $id" }
    $key = "$($row.mode)/$($row.method)"
    $run = "$($row.pass)/$($row.seed)"
    if (-not $groups.ContainsKey($key)) {
        $groups[$key] = @{
            ids = [Collections.Generic.HashSet[string]]::new()
            waits = [Collections.Generic.List[int]]::new()
            large = [Collections.Generic.List[int]]::new()
            lengths = @{}
            service = 0L
            total = 0L
            late = 0
            bigLate = 0
        }
    }
    $g = $groups[$key]
    if (-not $g.ids.Add("$run/$($row.id)")) { throw "Duplicate observation $id" }
    $release = if ($row.mode -eq 'together') { 0 } elseif ($row.mode -eq 'paced') { [int]([math]::Floor(([int]$row.id - 1)/5)*600) } else { throw 'Unknown schedule' }
    $delay = [int]$row.start_ms - $release
    $time = [int]$row.end_ms - [int]$row.start_ms
    if ($delay -lt 0 -or $time -lt 1 -or $delay -ne [int]$row.wait_ms -or $time -ne [int]$row.service_ms) { throw "Time mismatch $id" }
    $g.waits.Add($delay)
    $g.total += $delay + $time
    $g.service += $time
    if ($delay -gt 6000) { $g.late++ }
    if ([int]$src.width * [int]$src.height -ge 4000000) {
        $g.large.Add($delay)
        if ($delay -gt 6000) { $g.bigLate++ }
    }
    if ([int]$row.end_ms -gt [int]$g.lengths[$run]) { $g.lengths[$run] = [int]$row.end_ms }
}
if ($groups.Count -ne 22) { throw 'Missing method or mode' }
foreach ($record in $summary) {
    $key = "$($record.mode)/$($record.method)"
    $g = $groups[$key]
    $base = $groups["$($record.mode)/FIFO"]
    if ($g.ids.Count -ne 1100 -or $g.lengths.Count -ne 22 -or $g.large.Count -ne 220) { throw "Missing rows in $key" }
    $g.waits.Sort()
    $g.large.Sort()
    Assert-StudyValue $record.mean_ms ($g.total/1100) "$key mean"
    Assert-StudyValue $record.mean_wait_ms (($g.total-$g.service)/1100) "$key wait"
    Assert-StudyValue $record.service_ms ($g.service/1100) "$key service"
    Assert-StudyValue $record.delta_pct (100*($g.total/$base.total-1)) "$key vs FIFO"
    Assert-StudyValue $record.large_mean_wait_ms (($g.large | Measure-Object -Average).Average) "$key large"
    Assert-StudyValue $record.duration_ms (($g.lengths.Values | Measure-Object -Average).Average) "$key duration"
    Assert-StudyValue $record.late_pct (100*$g.late/1100) "$key late"
    Assert-StudyValue $record.large_late_pct (100*$g.bigLate/220) "$key large late"
    Assert-StudyValue $record.p95_wait_ms $g.waits[1044] "$key P95"
    Assert-StudyValue $record.p99_large_wait_ms $g.large[217] "$key P99"
}
Write-Output 'Verified 550 unique inputs, 24200 assignments and 10 metrics for each of the 22 main table rows.'
