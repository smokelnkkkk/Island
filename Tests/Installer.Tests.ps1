[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Installer,
    [string]$PreviousInstaller,
    [ValidateSet('island', 'timely', 'mouse', 'both')][string[]]$Variants = @('island', 'timely', 'mouse', 'both')
)

$ErrorActionPreference = 'Stop'
$Installer = (Resolve-Path -LiteralPath $Installer).Path
if ($PreviousInstaller) { $PreviousInstaller = (Resolve-Path -LiteralPath $PreviousInstaller).Path }
$root = Join-Path (Split-Path -Parent $PSScriptRoot) ('artifacts\installer-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -Path $root -ItemType Directory | Out-Null
$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Island'
$desktopShortcut = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Island.lnk'
$canTestDesktop = -not [IO.File]::Exists($desktopShortcut)
$registry = [Microsoft.Win32.RegistryKey]::OpenBaseKey('CurrentUser', 'Registry64')
$uninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6AAA01A9-2E7A-48D0-8C32-83B676FE44E7}_is1'
$sharedData = [Environment]::GetFolderPath('LocalApplicationData')

function Confirm-Result([bool]$Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
}

function Get-InstallValue([string]$Name) {
    $key = $registry.OpenSubKey($uninstallKey)
    if (-not $key) { return $null }
    try { $key.GetValue($Name) } finally { $key.Dispose() }
}

function Get-StartupSnapshot {
    $key = $registry.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run')
    if (-not $key) { return @{ Island = $null; MouseBattery = $null } }
    try {
        @{ Island = $key.GetValue('Island'); MouseBattery = $key.GetValue('MouseBattery') }
    } finally { $key.Dispose() }
}

function Get-SettingsSnapshot {
    $settings = @{}
    foreach ($file in @('Island\settings.json', 'Timely\profile.json', 'Timely\widget.json', 'MouseBattery\settings.json')) {
        $path = Join-Path $sharedData $file
        $settings[$file] = if ([IO.File]::Exists($path)) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
    }
    $settings
}

function Invoke-TestProgram([string]$File, [string[]]$Arguments) {
    $info = [Diagnostics.ProcessStartInfo]::new($File)
    $info.UseShellExecute = $false
    $info.WorkingDirectory = Split-Path -Parent $File
    $info.Environment.Remove('DOTNET_ROOT') | Out-Null
    $info.Environment.Remove('DOTNET_ROOT_X64') | Out-Null
    foreach ($argument in $Arguments) { $info.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($info)
    try {
        if (-not $process.WaitForExit(60000)) {
            $process.Kill($true)
            throw "Timed out running $([IO.Path]::GetFileName($File))"
        }
        $process.ExitCode
    } finally { $process.Dispose() }
}

function Install-Variant($File, $Directory, $Log, $Language, $Components, $Tasks) {
    $arguments = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/NOCLOSEAPPLICATIONS',"/DIR=$Directory",
        "/LOG=$Log", "/LANG=$Language")
    if ($Components) { $arguments += "/COMPONENTS=$Components" }
    if ($Tasks) { $arguments += "/TASKS=$Tasks" }
    $exitCode = Invoke-TestProgram $File $arguments
    Confirm-Result ($exitCode -eq 0) "Installer failed ($exitCode). See $Log"
    Confirm-Result ((Get-InstallValue 'InstallLocation').TrimEnd('\') -eq $Directory) "Wrong installation directory. See $Log"
}

function Confirm-Variant($Directory, $Report, [bool]$Timely, [bool]$MouseBattery, [bool]$ExpectDesktop) {
    $island = Join-Path $Directory 'Island.exe'
    Confirm-Result ([IO.File]::Exists($island)) 'Island executable is absent.'
    foreach ($file in @('components\Timely\Timely.exe','components\Timely\TimelyWidget.exe')) {
        Confirm-Result ([IO.File]::Exists((Join-Path $Directory $file)) -eq $Timely) "Unexpected payload: $file"
    }
    Confirm-Result ([IO.File]::Exists((Join-Path $Directory 'components\MouseBattery\MouseBattery.exe')) -eq $MouseBattery) 'Unexpected MouseBattery payload.'
    Confirm-Result ([IO.File]::Exists((Join-Path $startMenu 'Island.lnk'))) 'Island Start menu shortcut is absent.'
    Confirm-Result ([IO.File]::Exists((Join-Path $startMenu 'Timely.lnk')) -eq $Timely) 'Unexpected Timely Start menu shortcut.'
    Confirm-Result ([IO.File]::Exists((Join-Path $startMenu 'Timely Widget.lnk')) -eq $Timely) 'Unexpected Timely Widget Start menu shortcut.'
    Confirm-Result ([IO.File]::Exists((Join-Path $startMenu 'MouseBattery.lnk')) -eq $MouseBattery) 'Unexpected MouseBattery Start menu shortcut.'
    if ($canTestDesktop) { Confirm-Result ([IO.File]::Exists($desktopShortcut) -eq $ExpectDesktop) 'Unexpected Island desktop shortcut.' }
    $exitCode = Invoke-TestProgram $island @('--components-smoke', $Report)
    Confirm-Result ($exitCode -eq 0) "Installed Island failed its runtime probe. See $Report"
    $lines = Get-Content -LiteralPath $Report
    Confirm-Result ($lines[0] -eq "Timely=$Timely; MouseBattery=$MouseBattery") "Wrong component detection. See $Report"
}

function Uninstall-Variant($Directory, $Log) {
    $location = Get-InstallValue 'InstallLocation'
    if (-not $location) { return }
    Confirm-Result ($location.TrimEnd('\') -eq $Directory) 'Refusing to uninstall a different copy of Island.'
    $uninstaller = Get-ChildItem -LiteralPath $Directory -File -Filter 'unins???.exe' | Select-Object -First 1
    Confirm-Result ($null -ne $uninstaller) 'Uninstaller missing.'
    $exitCode = Invoke-TestProgram $uninstaller.FullName @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$Log")
    Confirm-Result ($exitCode -eq 0) "Uninstaller failed ($exitCode). See $Log"
    for ($attempt = 0; $attempt -lt 50 -and (Get-InstallValue 'InstallLocation'); $attempt++) {
        Start-Sleep -Milliseconds 200
    }
    Confirm-Result (-not (Get-InstallValue 'InstallLocation')) "Uninstall entry remains. See $Log"
    foreach ($shortcut in @('Island','Timely','Timely Widget','MouseBattery')) {
        Confirm-Result (-not [IO.File]::Exists((Join-Path $startMenu "$shortcut.lnk"))) "Shortcut remains after uninstall: $shortcut"
    }
    Confirm-Result (-not [IO.File]::Exists((Join-Path $Directory 'Island.exe'))) 'Island executable remains after uninstall.'
    if ($canTestDesktop) { Confirm-Result (-not [IO.File]::Exists($desktopShortcut)) 'Desktop shortcut remains after uninstall.' }
}

$current = $null
try {
    $existing = $registry.OpenSubKey($uninstallKey)
    if ($existing) {
        $existing.Dispose()
        throw 'An Island installation is already registered in this account. Run the test under another Windows account.'
    }
    foreach ($shortcut in @('Island','Timely','Timely Widget','MouseBattery')) {
        Confirm-Result (-not [IO.File]::Exists((Join-Path $startMenu "$shortcut.lnk"))) "Existing Start menu shortcut: $shortcut"
    }
    $startup = Get-StartupSnapshot
    $settings = Get-SettingsSnapshot
    $cases = @(
        @{ Name = 'island'; Components = ''; Language = 'en'; Timely = $false; Mouse = $false; Desktop = $false },
        @{ Name = 'timely'; Components = 'island,timely'; Language = 'ru'; Timely = $true; Mouse = $false; Desktop = $false },
        @{ Name = 'mouse'; Components = 'island,mousebattery'; Language = 'en'; Timely = $false; Mouse = $true; Desktop = $false },
        @{ Name = 'both'; Components = 'island,timely,mousebattery'; Language = 'ru'; Timely = $true; Mouse = $true; Desktop = $canTestDesktop }
    )
    foreach ($variant in $cases.Where({ $_.Name -in $Variants })) {
        $name = $variant.Name
        $current = Join-Path $root $name
        $tasks = if ($variant.Desktop) { 'desktopicon,autostart' } else { '' }
        Install-Variant $Installer $current (Join-Path $root "$name-install.log") $variant.Language $variant.Components $tasks
        Confirm-Result ((Get-InstallValue 'DisplayVersion') -eq '1.0.0') 'Setup registered the wrong version.'
        Confirm-Variant $current (Join-Path $root "$name-runtime.txt") $variant.Timely $variant.Mouse $variant.Desktop
        $sentinel = Join-Path $current 'keep-me.txt'
        [IO.File]::WriteAllText($sentinel, 'File created independently of the installer.')
        Uninstall-Variant $current (Join-Path $root "$name-uninstall.log")
        Confirm-Result ([IO.File]::Exists($sentinel)) 'Uninstall removed an unrelated file.'
        $current = $null
        Write-Host "PASS fresh install, app and uninstall: $name"
    }

    if ($PreviousInstaller) {
        $current = Join-Path $root 'upgrade'
        Install-Variant $PreviousInstaller $current (Join-Path $root 'upgrade-before.log') 'en' 'island,timely' ''
        Confirm-Result ((Get-InstallValue 'DisplayVersion') -eq '0.9.0') 'Unexpected previous fixture version.'
        Install-Variant $Installer $current (Join-Path $root 'upgrade-install.log') 'en' 'island,timely,mousebattery' ''
        Confirm-Result ((Get-InstallValue 'DisplayVersion') -eq '1.0.0') 'Upgrade did not update the registered version.'
        Confirm-Variant $current (Join-Path $root 'upgrade-runtime.txt') $true $true $false
        Install-Variant $Installer $current (Join-Path $root 'reinstall.log') 'ru' 'island' ''
        Confirm-Variant $current (Join-Path $root 'reinstall-runtime.txt') $false $false $false
        Uninstall-Variant $current (Join-Path $root 'upgrade-uninstall.log')
        $current = $null
        Write-Host 'PASS fixture upgrade, reinstall and optional component removal'
    }

    $settingsAfter = Get-SettingsSnapshot
    foreach ($name in $settings.Keys) { Confirm-Result ($settings[$name] -eq $settingsAfter[$name]) "User data changed: $name" }
    $startupAfter = Get-StartupSnapshot
    foreach ($name in $startup.Keys) { Confirm-Result ($startup[$name] -eq $startupAfter[$name]) "User startup entry changed: $name" }
    Write-Host 'PASS user settings and startup state preserved'
} finally {
    try {
        if ($current) { Uninstall-Variant $current (Join-Path $root 'cleanup.log') }
    } finally {
        $registry.Dispose()
        Write-Host "Reports: $root"
    }
}
