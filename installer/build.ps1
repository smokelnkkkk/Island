[CmdletBinding()]
param(
    [string]$InnoCompiler,
    [string]$Dotnet,
    [string]$PackageCache,
    [string]$ReusePayload
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$localCompiler = Join-Path $root '.tools\inno-6.7.4\ISCC.exe'
if (-not $InnoCompiler) {
    if (Test-Path -LiteralPath $localCompiler) {
        $InnoCompiler = $localCompiler
    } else {
        $InnoCompiler = (Get-Command ISCC.exe -CommandType Application).Source
    }
}
$InnoCompiler = (Resolve-Path -LiteralPath $InnoCompiler).Path
$outputRoot = Join-Path $root 'artifacts\installer'
$version = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'Island.csproj'))).Project.PropertyGroup.Version

function Run-BuildTool($Tool, [string[]]$Arguments) {
    & $Tool @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Build command failed ($LASTEXITCODE): $Tool"
    }
}

function Copy-RuntimeNotices($AssetsPath, $Destination) {
    $assets = Get-Content -Raw -LiteralPath $AssetsPath | ConvertFrom-Json
    $downloads = @($assets.project.frameworks.PSObject.Properties.Value.downloadDependencies)
    $packages = $assets.packageFolders.PSObject.Properties.Name
    foreach ($package in @('Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.WindowsDesktop.App.Runtime.win-x64')) {
        $dependency = $downloads | Where-Object name -EQ $package | Select-Object -First 1
        if (-not $dependency) { throw "Missing runtime package in build: $package" }
        $versions = @($dependency.version -split '[\[\],]' | ForEach-Object { $_.Trim() } |
            Where-Object { $_ } | Select-Object -Unique)
        if ($versions.Length -ne 1) { throw "Expected an exact runtime package version: $package" }
        $number = $versions[0]
        $relativePath = Join-Path $package.ToLowerInvariant() $number
        $folder = $packages | ForEach-Object { Join-Path $_ $relativePath } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
        if (-not $folder) { throw "Runtime package unavailable: $package $number" }
        $target = Join-Path $Destination $relativePath
        New-Item -ItemType Directory -Path $target -Force | Out-Null
        $notices = @(Get-ChildItem -LiteralPath $folder -File | Where-Object Name -Match '^(LICENSE|THIRD.?PARTY.?NOTICES)(\.txt|\.md)?$')
        if (-not ($notices | Where-Object Name -Match '^LICENSE')) { throw "Runtime license unavailable: $package $number" }
        $notices | Copy-Item -Destination $target
    }
}

function New-WizardImage($SourceIcon, $Destination, $Width, $Height, $IconSize) {
    $icon = [Drawing.Icon]::new($SourceIcon, 256, 256)
    $logo = $icon.ToBitmap()
    $surface = [Drawing.Bitmap]::new($Width, $Height)
    $graphics = [Drawing.Graphics]::FromImage($surface)
    try {
        $graphics.Clear([Drawing.Color]::FromArgb(27, 29, 34))
        $graphics.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.DrawImage($logo, [Drawing.Rectangle]::new(
            [int](($Width - $IconSize) / 2), [int](($Height - $IconSize) / 2), $IconSize, $IconSize))
        $surface.Save($Destination, [Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $graphics.Dispose()
        $surface.Dispose()
        $logo.Dispose()
        $icon.Dispose()
    }
}

if (-not $Dotnet) {
    $localDotnet = Join-Path $root '.island-sdk\dotnet.exe'
    if (Test-Path -LiteralPath $localDotnet) { $Dotnet = $localDotnet }
    else { $Dotnet = (Get-Command dotnet.exe -CommandType Application).Source }
}
$Dotnet = (Resolve-Path -LiteralPath $Dotnet).Path
if ($ReusePayload) {
    $payload = (Resolve-Path -LiteralPath $ReusePayload).Path
    $buildRoot = Split-Path -Parent $payload
} else {
    $buildRoot = Join-Path $outputRoot ('build-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff'))
    $payload = Join-Path $buildRoot 'payload'
    New-Item -ItemType Directory -Path $payload | Out-Null
    Write-Host "Payload: $payload"

    $env:DOTNET_CLI_HOME = Join-Path $outputRoot 'cli'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_NOLOGO = '1'
    $restoreOptions = @()
    if ($PackageCache) {
        $env:NUGET_PACKAGES = (Resolve-Path -LiteralPath $PackageCache).Path
        $restoreOptions = @("-p:RestoreSources=$env:NUGET_PACKAGES", '-p:NuGetAudit=false')
    }

    foreach ($project in @('Island.csproj', 'MouseBattery\MouseBattery.csproj')) {
        $publishDir = Join-Path $buildRoot ([IO.Path]::GetFileNameWithoutExtension($project))
        $publish = @('publish', (Join-Path $root $project), '-c', 'Release', '-r', 'win-x64',
            '--self-contained', 'true', '--artifacts-path', $buildRoot, '-o', $publishDir,
            '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
            '-p:DebugType=none', '-p:DebugSymbols=false', '-p:ContinuousIntegrationBuild=true')
        Run-BuildTool $Dotnet ($publish + $restoreOptions)
        Copy-Item -LiteralPath (Join-Path $publishDir ([IO.Path]::GetFileNameWithoutExtension($project) + '.exe')) -Destination $payload
    }

    Run-BuildTool (Join-Path $root 'Timely\build.cmd') @($payload)
}

$licenses = Join-Path $payload 'licenses'
New-Item -ItemType Directory -Path $licenses -Force | Out-Null
Copy-RuntimeNotices (Join-Path $buildRoot 'obj\Island\project.assets.json') $licenses
Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $Dotnet) 'LICENSE.txt') -Destination (Join-Path $licenses 'Microsoft-Dotnet-Library-License.txt')
Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $InnoCompiler) 'license.txt') -Destination (Join-Path $licenses 'Inno-Setup-LICENSE.txt')
$projectLicense = Get-Content -LiteralPath (Join-Path $root 'LICENSE') -Raw
$runtimeTerms = @'
Third-party runtime terms

The MIT license above applies to the Island project. This installer also
distributes separately licensed runtime components. By continuing, you
accept the applicable Microsoft runtime terms and Windows SDK terms.

.NET Library License
https://dotnet.microsoft.com/dotnet_library_license.htm

Windows SDK license
https://learn.microsoft.com/legal/windows-sdk/license

The installed licenses directory contains the runtime license and notice
files. THIRD-PARTY-NOTICES.md identifies the third-party components.
'@
[IO.File]::WriteAllText((Join-Path $payload 'setup-license.txt'), $projectLicense.TrimEnd() + [Environment]::NewLine * 2 + $runtimeTerms)
Add-Type -AssemblyName System.Drawing
$logo = Join-Path $root 'Assets\Island.ico'
New-WizardImage $logo (Join-Path $payload 'wizard.png') 164 314 130
New-WizardImage $logo (Join-Path $payload 'wizard-small.png') 55 55 51

foreach ($app in @('Island', 'MouseBattery', 'Timely', 'TimelyWidget')) {
    $exe = Get-Item -LiteralPath (Join-Path $payload "$app.exe")
    if ($exe.VersionInfo.FileVersion -ne "$version.0" -or $exe.VersionInfo.CompanyName -ne 'smokelnk') {
        throw "Unexpected release metadata: $app"
    }
}

Run-BuildTool $InnoCompiler @('/Qp', "/O$outputRoot", "/DPayloadDir=$payload", "/DBuildVersion=$version", (Join-Path $PSScriptRoot 'Island.iss'))
Get-Item -LiteralPath (Join-Path $outputRoot "Island-Setup-$version-x64.exe") | Select-Object FullName, Length
