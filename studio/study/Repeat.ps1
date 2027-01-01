[CmdletBinding()]
param(
    [string]$Application,
    [string]$Inputs,
    [string]$Output,
    [switch]$Run
)
# Dry check by default. Only -Run delegates to the original two-pass experiment.
# No data folder, originals or result tree from a previous experiment is reused.
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath $PSScriptRoot).Parent.FullName
if (-not $Application) {
    $Application = Join-Path $root 'artifacts\service-1.2.0\app\PhotoQueue.Studio.exe'
    if (-not (Test-Path -LiteralPath $Application)) { $Application = Join-Path $root 'app\PhotoQueue.Studio.exe' }
}
$binary = (Resolve-Path -LiteralPath $Application).ProviderPath
$version = (Get-Item -LiteralPath $binary).VersionInfo.ProductVersion
if ($version -notmatch '^1\.2\.0(?:\+|$)') { throw 'Specify the Studio 1.2.0 executable with -Application.' }
if ($Inputs) { $Inputs = (Resolve-Path -LiteralPath $Inputs).ProviderPath }
if ($Output) { $Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output) }
$node = (Get-Command node.exe -CommandType Application | Select-Object -First 1).Source
$checksum = (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash
Push-Location -LiteralPath $root
try {
    if (-not $Inputs) {
        $Inputs = Join-Path $root 'PhotoQueue-inputs'
        if (-not (Test-Path -LiteralPath $Inputs)) {
            $archive = Join-Path $root 'PhotoQueue-fixtures-550.zip'
            $expected = '4F57A1719FCEE3AFE2F6D92AAE38F096486DF1F1321D3DFC4196C93A19783C8D'
            if (-not (Test-Path -LiteralPath $archive)) { throw 'Supply -Inputs <PhotoQueue-inputs> or place PhotoQueue-fixtures-550.zip beside Demo.cmd.' }
            if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw 'Wrong fixture archive SHA-256.' }
            $folder = Join-Path $root '.local\fixtures-550-4F57A171'
            $Inputs = Join-Path $folder 'PhotoQueue-inputs'
            if (-not (Test-Path -LiteralPath $folder)) {
                Add-Type -AssemblyName System.IO.Compression.FileSystem
                [System.IO.Compression.ZipFile]::ExtractToDirectory($archive,$folder)
            }
        }
    }
    $Inputs = (Resolve-Path -LiteralPath $Inputs).ProviderPath
    Write-Output "Studio $version  $binary"
    Write-Output "SHA-256 $checksum"
    Write-Output "Inputs $Inputs"
    & $node study/fixtures.mjs $Inputs
    if ($LASTEXITCODE) { throw 'Input check failed.' }
    $samples = Join-Path (Split-Path -Parent $binary) 'Samples\361001'
    $originals = @(Get-ChildItem -LiteralPath (Join-Path $Inputs '361001') -File)
    if ($originals.Count -ne 50 -or @(Get-ChildItem -LiteralPath $samples -File).Count -ne 50) { throw 'Unexpected example set.' }
    foreach ($original in $originals) {
        $included = Join-Path $samples $original.Name
        if ((Get-FileHash -LiteralPath $original.FullName).Hash -ne (Get-FileHash -LiteralPath $included).Hash) {
            throw "Unexpected example image $included"
        }
    }
    if (-not $Run) {
        Write-Output 'All 50 embedded sources match 361001. Check only. No server, measurement or new results.'
        return
    }

    if (-not $Output) { $Output = Join-Path $root ('.local\study-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
    if (Test-Path -LiteralPath $Output) { throw 'Specify a new, unused output directory.' }
    foreach ($protected in @('study','app','src','docs','tests','demo')) {
        $prefix = (Join-Path $root $protected) + '\'
        if ($Output.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase)) { throw 'Choose an output outside application sources and archives.' }
    }
    $null = New-Item -ItemType Directory -Path $Output
    $first = Join-Path $Output 'series'
    $back = Join-Path $Output 'reverse'
    $results = Join-Path $Output 'results'
    $log = Join-Path $Output 'run.log'
    $db = $null
    Write-Output "New study $Output"
    & $node study/run.mjs $binary $first --fixtures $Inputs | ForEach-Object {
        if ($_ -match '^\S+ Isolated database (.+)$') { $db = $Matches[1].Trim() }
        [IO.File]::AppendAllText($log,$_ + [Environment]::NewLine)
        Write-Output $_
    }
    if ($LASTEXITCODE -or -not $db -or -not (Test-Path -LiteralPath (Join-Path $db 'studio.db'))) {
        throw 'Forward pass failed. Preserve the logs and isolated data for inspection.'
    }
    if ((Get-FileHash -LiteralPath $binary).Hash -ne $checksum) { throw 'Binary changed during study.' }
    & $node study/run.mjs $binary $back $first $db | ForEach-Object {
        [IO.File]::AppendAllText($log,$_ + [Environment]::NewLine)
        Write-Output $_
    }
    if ($LASTEXITCODE) { throw 'Reverse pass failed. Preserve the logs and isolated data for inspection.' }
    if ((Get-FileHash -LiteralPath $binary).Hash -ne $checksum) { throw 'Binary changed during study.' }
    & $node study/render.mjs --from $first $back $results
    if ($LASTEXITCODE) { throw 'Analysis failed.' }
    & (Join-Path $PSScriptRoot 'Crosscheck.ps1') -Results $results
    Write-Output "Verified study $results"
    Write-Output "Retained isolated database $db"
} finally { Pop-Location }
