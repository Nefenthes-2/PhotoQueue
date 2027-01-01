[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)] [string]$DatabaseFolder,
    [string]$Results = (Join-Path $PSScriptRoot 'series'),
    [string]$Destination = (Join-Path $PSScriptRoot '..\PhotoQueue-fixtures-550.zip')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = (Resolve-Path -LiteralPath $DatabaseFolder).ProviderPath
$temp = [System.IO.Path]::GetTempPath().TrimEnd('\')
if ((Split-Path -Parent $root) -ne $temp -or (Split-Path -Leaf $root) -notmatch '^pq-measured-[a-zA-Z0-9]{6}$') {
    throw 'Only an isolated PhotoQueue measurement folder is allowed.'
}
$archive = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if (Test-Path -LiteralPath $archive) { throw 'Choose a new archive name.' }
$plan = Get-Content -LiteralPath (Join-Path $Results 'plan.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$files = @{}
foreach ($item in $plan.plan) {
    $seed = [string]$item.seed
    if ($seed -notmatch '^\d{6}$') { throw 'Invalid seed.' }
    $folder = Join-Path $Results "raw\$seed"
    $report = Get-Content -LiteralPath "$folder\together\report.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    $batch = $report.plan.batchId
    if ($batch -notmatch '^[a-f0-9]{32}$' -or $report.state -ne 'done' -or !$report.plan.measure) { throw 'Invalid study.' }
    $items = @(Import-Csv -LiteralPath "$folder\photos.csv" -Encoding UTF8)
    if ($items.Count -ne 50) { throw 'Unexpected batch size.' }
    foreach ($row in $items) {
        $id = [int]$row.id
        if ($id -lt 1 -or $id -gt 50 -or $row.format -notin @('jpg','webp','png')) { throw 'Unexpected image.' }
        $inputFile = Join-Path $root "$batch\$id\source"
        $hash = (Get-FileHash -LiteralPath $inputFile -Algorithm SHA256).Hash
        if ($hash -ne $row.source_sha256) { throw "Original mismatch in $seed / $id" }
        $key = 'PhotoQueue-inputs/{0}/{1:D4}.{2}' -f $seed,$id,$row.format
        $files.Add($key,@{Path=$inputFile;Hash=$hash})
    }
}
if ($files.Count -ne 550) { throw 'Expected 550 originals.' }
$zip = [System.IO.Compression.ZipFile]::Open($archive,[System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($name in ($files.Keys | Sort-Object)) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$files[$name].Path,$name,[System.IO.Compression.CompressionLevel]::NoCompression) | Out-Null
    }
} finally { $zip.Dispose() }
$zip = [System.IO.Compression.ZipFile]::OpenRead($archive)
try {
    if ($zip.Entries.Count -ne $files.Count) { throw 'Wrong archive size.' }
    foreach ($entry in $zip.Entries) {
        $stream = $entry.Open()
        try {
            if ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash -ne $files[$entry.FullName].Hash) { throw 'Corrupt archived input.' }
        } finally { $stream.Dispose() }
    }
} finally { $zip.Dispose() }
Write-Output 'All 550 original file hashes checked before and after packaging.'
Get-FileHash -LiteralPath $archive -Algorithm SHA256 | Format-List
