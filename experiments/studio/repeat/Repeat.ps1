[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Application,
    [Parameter(Mandatory = $true)][string]$Inputs,
    [string]$Output = 'Results',
    [ValidatePattern('^[0-9a-fA-F]{64}$')]
    [string]$BuildSha256 = 'BA08145265A29ACA5846AE356B0359D6F7E684623ACD2E41C9759E1B5C057415',
    [switch]$Run
)

# A check without -Run only verifies the binary and the 550 synthetic fixtures.
# Data capture always creates a new output directory and new temporary databases.
$ErrorActionPreference = 'Stop'
$binary = (Resolve-Path -LiteralPath $Application).ProviderPath
$sources = (Resolve-Path -LiteralPath $Inputs).ProviderPath
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$node = (Get-Command node.exe -CommandType Application | Select-Object -First 1).Source
$base = Join-Path $PSScriptRoot 'PhotoService'
$hash = $BuildSha256.ToLowerInvariant()

function Test-PhotoQueueBinary {
    if ((Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash -ne $hash) {
        throw 'Executable does not match the declared SHA-256.'
    }
}

function Invoke-PhotoQueueNode {
    param([string[]]$Arguments)
    & $node @Arguments
    if ($LASTEXITCODE -ne 0) { throw ('Node.js failed while processing ' + $Arguments[0]) }
}

Push-Location -LiteralPath $base
try {
    Test-PhotoQueueBinary
    Invoke-PhotoQueueNode -Arguments @('study/fixtures.mjs', $sources)
    if (-not $Run) {
        Write-Output 'Check only. Add -Run for all 924 runs.'
        return
    }
    if (Test-Path -LiteralPath $target) { throw 'Choose a new, empty output path that does not exist.' }
    foreach ($protected in @($base, $sources, (Split-Path -Parent $binary))) {
        if ($target.StartsWith($protected.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Output must be outside the application, source code and input files.'
        }
    }
    $null = New-Item -ItemType Directory -Path $target
    $main = Join-Path $target 'main'
    $first = Join-Path $main 'series'
    $second = Join-Path $main 'reverse'
    $results = Join-Path $main 'results'
    $db = $null
    & $node 'study/run.mjs' $binary $first --fixtures $sources | ForEach-Object {
        if ($_ -match '^\S+ Isolated database (.+)$') { $db = $Matches[1].Trim() }
        Write-Output $_
    }
    if ($LASTEXITCODE -ne 0 -or -not $db -or -not (Test-Path -LiteralPath (Join-Path $db 'studio.db'))) {
        throw 'Forward pass failed. Preserve the output for diagnosis.'
    }
    Test-PhotoQueueBinary
    Invoke-PhotoQueueNode -Arguments @('study/run.mjs', $binary, $second, $first, $db)
    Test-PhotoQueueBinary
    Invoke-PhotoQueueNode -Arguments @('study/analysis.mjs', '--from', $first, $second, $results)
    $driver = Join-Path $PSScriptRoot 'lab/2026/workers/factors.mjs'
    Invoke-PhotoQueueNode -Arguments @($driver, $binary, $sources, (Join-Path $target 'workers'))
    Test-PhotoQueueBinary
    $driver = Join-Path $PSScriptRoot 'lab/2026/short/small.mjs'
    Invoke-PhotoQueueNode -Arguments @($driver, $binary, $sources, (Join-Path $target 'short'), '--sha256', $hash)
    Test-PhotoQueueBinary
    Write-Output 'Completed. Pass the new output directory to check.py --new.'
}
finally {
    Pop-Location
}
