# SPDX-License-Identifier: BSD-3-Clause
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Install')] [string] $ProfilePath,
    [Parameter(ParameterSetName = 'Install')] [switch] $StartAtLogin,
    [Parameter(Mandatory, ParameterSetName = 'Remove')] [switch] $Uninstall
)
$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if ($identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run the installer in a normal, non-elevated PowerShell session.'
}
if (Get-Process -Name DualBootBridge -ErrorAction SilentlyContinue) {
    throw 'Exit DualBoot Bridge from the tray before installing or removing it.'
}

$name = 'DualBoot Bridge'
$dir = Join-Path $env:LOCALAPPDATA "Programs\$name"
$app = Join-Path $dir 'DualBootBridge.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) "$name.lnk"
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$entry = '"{0}" --tray' -f $app
$old = if (Test-Path -LiteralPath $run) { (Get-Item -LiteralPath $run).GetValue($name) }
$exists = Test-Path -LiteralPath $app
$linked = Test-Path -LiteralPath $shortcut
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)

# Refuse to overwrite a different application or an existing custom shortcut.
foreach ($item in @($dir, $app, $shortcut)) {
    if ((Test-Path -LiteralPath $item) -and
        ((Get-Item -LiteralPath $item -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected reparse point: $item"
    }
}
if (($exists -and (Get-Item -LiteralPath $app).VersionInfo.ProductName -ne $name) -or
    ($linked -and ($link.TargetPath -ne $app -or $link.Arguments)) -or
    ($null -ne $old -and $old -ne $entry)) {
    throw 'Another file, shortcut or login entry uses this name. Check the existing installation.'
}

if (-not $Uninstall) {
    $built = @(& (Join-Path $PSScriptRoot 'build.ps1') -ProfilePath $ProfilePath)
    $built | Select-Object -SkipLast 1 | Write-Host
    $source = $built[-1]
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Build failed.' }
    [void][IO.Directory]::CreateDirectory($dir)
}
if ($exists) {
    $backupDir = Join-Path $env:LOCALAPPDATA ('DualBootBridge\backups\' + [guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($backupDir)
    $backup = Join-Path $backupDir 'DualBootBridge.exe'
    [IO.File]::Copy($app, $backup, $false)
    if ((Get-FileHash -LiteralPath $app).Hash -ne (Get-FileHash -LiteralPath $backup).Hash) {
        throw 'Failed to verify backup. Original installation retained.'
    }
    Write-Host "Private rollback copy: $backup"
}
if ($Uninstall) {
    $protocol = 'HKCU:\Software\Classes\dualbootbridge'
    if ((Test-Path -LiteralPath $protocol) -and
        (Get-Item -LiteralPath $protocol).GetValue('DualBootBridgeOwner') -eq $app) {
        & (Join-Path $PSScriptRoot 'start-button.ps1') -Disable
    }
    if ($old -eq $entry) { Remove-ItemProperty -LiteralPath $run -Name $name }
    if ($linked) { Remove-Item -LiteralPath $shortcut }
    if ($exists) { Remove-Item -LiteralPath $app }
    Write-Host 'Removed the tray app. Private backups, profiles and EFI are unchanged.'
    return
}

$addedLogin = $false
try {
    [IO.File]::Copy($source, $app, $exists)
    if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $app).Hash) {
        throw 'The installed file does not match the build.'
    }
    if (-not $linked) {
        $link.TargetPath = $app
        $link.WorkingDirectory = $dir
        $link.IconLocation = "$app,0"
        $link.Description = 'DualBoot Bridge | macOS / Windows'
        $link.Save()
        if ($shell.CreateShortcut($shortcut).TargetPath -ne $app) { throw 'Shortcut verification failed.' }
    }
    if ($StartAtLogin -and $null -eq $old) {
        if (-not (Test-Path -LiteralPath $run)) { [void](New-Item -Path $run) }
        [void](New-ItemProperty -LiteralPath $run -Name $name -PropertyType String -Value $entry)
        $addedLogin = $true
    }
    $tray = Start-Process -FilePath $app -ArgumentList '--tray' -WindowStyle Hidden -PassThru
    if ($tray.WaitForExit(1200)) { throw 'Tray process did not stay running.' }
    Write-Output $app
} catch {
    if ($addedLogin -and (Get-Item -LiteralPath $run).GetValue($name) -eq $entry) {
        Remove-ItemProperty -LiteralPath $run -Name $name
    }
    if (-not $linked -and (Test-Path -LiteralPath $shortcut) -and $shell.CreateShortcut($shortcut).TargetPath -eq $app) {
        Remove-Item -LiteralPath $shortcut
    }
    if ($exists) { [IO.File]::Copy($backup, $app, $true) }
    elseif ((Test-Path -LiteralPath $app) -and
            (Get-FileHash -LiteralPath $app).Hash -eq (Get-FileHash -LiteralPath $source).Hash) {
        Remove-Item -LiteralPath $app
    }
    throw
}
