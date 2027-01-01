[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidateSet('Start','Stop')][string]$Action,
    [switch]$NoOpen
)
# The permanent workspace is separate from Demo.cmd. It never uses --open or
# --stop on an unverified port. The application cannot be replaced by a foreign listener.
$ErrorActionPreference = 'Stop'
$appDir = Join-Path $PSScriptRoot 'app'
$exe = Join-Path $appDir 'PhotoQueue.Studio.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf) -or
    (Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ne '1.2.0.0') {
    throw 'Expected PhotoQueue Studio 1.2.0 in the configured release directory.'
}
$port = 5184
if ($env:PHOTOQUEUE_PORT) {
    if (![int]::TryParse($env:PHOTOQUEUE_PORT,[ref]$port) -or $port -lt 1025 -or $port -gt 65535) {
        throw 'PHOTOQUEUE_PORT must be between 1025 and 65535.'
    }
}
$url = "http://127.0.0.1:$port"
$folder = Join-Path $PSScriptRoot '.local\studio-control'
$record = Join-Path $folder ("owner-{0}.txt" -f $port)
function Get-StudioOwner {
    if (!(Test-Path -LiteralPath $record -PathType Leaf)) { return }
    $saved = [IO.File]::ReadAllText($record)
    if ($saved -notmatch '^(\d+) (\d+)$') { return }
    $number = [int]$Matches[1]
    $created = [long]$Matches[2]
    $proc = Get-Process -Id $number -ErrorAction SilentlyContinue
    if ($proc -and $proc.Path -eq $exe -and $proc.StartTime.ToUniversalTime().Ticks -eq $created) {
        return $proc
    }
}
function Test-StudioListener([Diagnostics.Process]$Process) {
    if (!$Process -or $Process.HasExited -or $Process.Path -ne $exe) { return $false }
    $match = @(Get-NetTCPConnection -LocalAddress '127.0.0.1' -State Listen -LocalPort $port -OwningProcess $Process.Id -ErrorAction SilentlyContinue)
    return ($match.Count -eq 1 -and !$Process.HasExited)
}
function Test-StudioPortBusy {
    $listeners = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
    return @($listeners | Where-Object { $_.Port -eq $port -and $_.Address.ToString() -in '127.0.0.1','0.0.0.0','::' }).Count -gt 0
}
function Invoke-OwnedStudio([Diagnostics.Process]$Process) {
    if (!(Test-StudioListener $Process)) { throw 'The verified Studio process does not own this port. No action was sent.' }
    Add-Type -AssemblyName System.Net.Http
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.UseProxy = $false
    $handler.AllowAutoRedirect = $false
    $client = [System.Net.Http.HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds(5)
    try {
        $system = $client.GetStringAsync("$url/api/system").GetAwaiter().GetResult() | ConvertFrom-Json
        if ($system.product -ne 'PhotoQueue' -or $system.build -ne '1.2.0' -or $system.isolated -ne $false -or
            $Process.HasExited -or (Get-StudioOwner).Id -ne $Process.Id) {
            throw 'Unexpected Studio session. No action was sent.'
        }
        if ($Action -eq 'Stop') {
            if (!(Test-StudioListener $Process)) { throw 'The port owner changed. No stop was sent.' }
            $client.DefaultRequestHeaders.Add('X-PhotoQueue','studio')
            $response = $client.PostAsync("$url/api/shutdown",$null).GetAwaiter().GetResult()
            if (!$response.IsSuccessStatusCode) { throw 'Finish or pause current work before stopping Studio.' }
            if (!$Process.WaitForExit(15000)) { throw 'Studio is still closing. No forced stop was attempted.' }
            Write-Host 'Studio stopped.'
        } else {
            Write-Host "PhotoQueue Studio 1.2.0  $url"
            if (!$NoOpen) { Start-Process -FilePath $url }
        }
    } finally { $client.Dispose() }
}
$owner = Get-StudioOwner
if ($owner) { Invoke-OwnedStudio $owner; exit 0 }
if ($Action -eq 'Stop') { Write-Host 'No running Studio was started by this launcher on the selected port.'; exit 0 }
if (Test-StudioPortBusy) { throw "Port $port is in use. No connection made. Use Demo.cmd or choose a free PHOTOQUEUE_PORT." }
[IO.Directory]::CreateDirectory($folder) | Out-Null
$info = New-Object System.Diagnostics.ProcessStartInfo
$info.FileName = $exe
$info.WorkingDirectory = $PSScriptRoot
$info.UseShellExecute = $false
# Keep the server in this console so Ctrl+C can reach it. Never take over an
# existing service. Only a genuine child process may acquire our owner record.
$server = [Diagnostics.Process]::Start($info)
$identity = '{0} {1}' -f $server.Id,$server.StartTime.ToUniversalTime().Ticks
try {
    for ($i=0; $i -lt 240 -and !$server.HasExited; $i++) {
        if (Test-StudioPortBusy) { break }
        Start-Sleep -Milliseconds 125
    }
    if ($server.HasExited) { throw "Studio failed to start (exit $($server.ExitCode))." }
    if (!(Test-StudioListener $server)) {
        throw 'Unable to verify the port owner. Use Ctrl+C in this console. No other session was contacted.'
    }
    [IO.File]::WriteAllText($record,$identity,[Text.Encoding]::ASCII)
    Invoke-OwnedStudio $server
    $server.WaitForExit()
    exit $server.ExitCode
} finally {
    if ($server.HasExited -and (Test-Path -LiteralPath $record) -and [IO.File]::ReadAllText($record) -ceq $identity) {
        [IO.File]::Delete($record)
    }
    $server.Dispose()
}
