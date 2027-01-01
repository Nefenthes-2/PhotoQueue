[CmdletBinding()]
param(
    [string]$Output = (Join-Path $PSScriptRoot 'app'),
    [string]$WebBuild = (Join-Path ([System.IO.Path]::GetTempPath()) 'PhotoQueue-Web'),
    [switch]$UseInstalledWebPackages,
    [switch]$WithoutDefense,
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
function Assert-ToolResult([string]$stage) {
    if ($LASTEXITCODE -ne 0) { throw "$stage failed ($LASTEXITCODE)" }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    $WebBuild = [System.IO.Path]::GetFullPath($WebBuild)
    $Output = [System.IO.Path]::GetFullPath($Output)
    New-Item -ItemType Directory -Force -Path $WebBuild | Out-Null
    if ($WithoutDefense -and ((Test-Path -LiteralPath "$WebBuild\public\defense") -or
            (Test-Path -LiteralPath "$Output\wwwroot\defense"))) {
        throw 'Use an isolated -WebBuild and -Output without a cached defense folder.'
    }
    Copy-Item -Path 'src\Web\src','src\Web\index.html','src\Web\tsconfig.json','src\Web\vite.config.js','src\Web\package*.json' -Destination $WebBuild -Recurse -Force
    New-Item -ItemType Directory -Force -Path "$WebBuild\public" | Out-Null
    Get-ChildItem -LiteralPath 'src\Web\public' | Where-Object { -not $WithoutDefense -or $_.Name -ne 'defense' } |
        Copy-Item -Destination "$WebBuild\public" -Recurse -Force
    Push-Location -LiteralPath $WebBuild
    try {
        if (-not $UseInstalledWebPackages) {
            npm.cmd ci --no-fund --no-audit --ignore-scripts
            Assert-ToolResult 'npm ci'
        }
        npm.cmd run build
        Assert-ToolResult 'Web build'
    } finally { Pop-Location }

    if (-not $SkipTests) {
        dotnet test tests/Tests.csproj -c Release -m:1 -p:UseSharedCompilation=false
        Assert-ToolResult 'Tests'
    }
    dotnet publish src/Studio/Studio.csproj -c Release -r win-x64 --self-contained true -m:1 -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:UseSharedCompilation=false -o $Output
    Assert-ToolResult 'Publish'

    $webRoot = Join-Path $Output 'wwwroot'
    $notices = Join-Path $Output 'notices'
    New-Item -ItemType Directory -Force -Path $webRoot,$notices | Out-Null
    Copy-Item -Path "$WebBuild\dist\*" -Destination $webRoot -Recurse -Force
    if ((Test-Path -LiteralPath 'study\results\web\comparison.html') -and (Test-Path -LiteralPath 'study\results\web\queue-report.js')) {
        Copy-Item -LiteralPath 'study\results\web\queue-report.js' -Destination $webRoot -Force
        $archived = [IO.File]::ReadAllText((Resolve-Path -LiteralPath 'study\results\web\comparison.html').Path)
        $label = [IO.File]::ReadAllText((Resolve-Path -LiteralPath 'src\Web\archive.html').Path)
        if (-not $archived.Contains('<main>')) { throw 'Cannot mark the archived report.' }
        [IO.File]::WriteAllText((Join-Path $webRoot 'comparison.html'),$archived.Replace('<main>',"<main>$label"),[Text.UTF8Encoding]::new($false))
        $index = Join-Path $webRoot 'index.html'
        $html = [IO.File]::ReadAllText($index).Replace('</head>','<meta name="photoqueue-study" content="available"></head>')
        [IO.File]::WriteAllText($index,$html,[Text.UTF8Encoding]::new($false))
    }
    foreach ($module in @('react','react-dom','scheduler','lucide-react','@fontsource-variable\onest')) {
        $license = Join-Path $WebBuild "node_modules\$module\LICENSE"
        if (Test-Path -LiteralPath $license) {
            Copy-Item -LiteralPath $license -Destination (Join-Path $notices ((Split-Path $module -Leaf) + '.txt'))
        }
    }
    $nuget = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget\packages' }
    Copy-Item -LiteralPath "$nuget\netvips.native.win-x64\8.18.8\THIRD-PARTY-NOTICES.md" -Destination "$notices\libvips.md"
    Copy-Item -LiteralPath "$nuget\netvips.native.win-x64\8.18.8\versions.json" -Destination "$notices\libvips-versions.json"
    foreach ($pkg in @('microsoft.netcore.app.runtime.win-x64','microsoft.aspnetcore.app.runtime.win-x64')) {
        $runtime = Get-ChildItem (Join-Path $nuget $pkg) -Directory | Where-Object { $_.Name -match '^10\.0\.\d+$' } | Sort-Object { [Version]$_.Name } -Descending | Select-Object -First 1
        if ($runtime) {
            foreach ($file in @('LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')) {
                $src = Join-Path $runtime.FullName $file
                if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination "$notices\$pkg-$file" }
            }
        }
    }
    Write-Output "PhotoQueue Studio is ready in $Output"
} finally { Pop-Location }
