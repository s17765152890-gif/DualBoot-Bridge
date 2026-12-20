# SPDX-License-Identifier: BSD-3-Clause
# Register the optional confirmation link for this user only. No EFI operations.
[CmdletBinding(DefaultParameterSetName = 'Enable')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Enable')] [switch] $Enable,
    [Parameter(ParameterSetName = 'Enable')] [switch] $StartPortableAtLogin,
    [Parameter(Mandatory, ParameterSetName = 'Disable')] [switch] $Disable
)
$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
if ($identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run from a normal user session.'
}
$dir = Join-Path $env:LOCALAPPDATA 'Programs\DualBoot Bridge'
$app = Join-Path $dir 'DualBootBridge.exe'
$key = 'HKCU:\Software\Classes\dualbootbridge'
$cmd = '"{0}" --open "%1"' -f $app
$nodes = @("$key\shell\open\command", "$key\shell\open", "$key\shell", $key)
$exists = Test-Path -LiteralPath $key
$portable = Join-Path $dir 'StartButton\Windhawk'
$windhawk = Join-Path $portable 'windhawk.exe'
$startup = Join-Path ([Environment]::GetFolderPath('Startup')) 'DualBoot Bridge - Start.lnk'
$linked = Test-Path -LiteralPath $startup
$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($startup)

if ($exists) {
    $root = Get-Item -LiteralPath $key
    if ($root.GetValue('DualBootBridgeOwner') -ne $app -or
        $root.GetValue('') -ne 'URL:DualBoot Bridge' -or
        $root.GetValueNames() -notcontains 'URL Protocol' -or
        $root.ValueCount -ne 3 -or $root.SubKeyCount -ne 1 -or
        (Get-Item -LiteralPath $nodes[0]).GetValue('') -ne $cmd) {
        throw 'The URI handler differs from this installation. Check it manually.'
    }
    foreach ($node in $nodes[0..2]) {
        $part = Get-Item -LiteralPath $node
        if (($node -eq $nodes[0] -and ($part.SubKeyCount -ne 0 -or $part.ValueCount -ne 1)) -or
            ($node -ne $nodes[0] -and ($part.SubKeyCount -ne 1 -or $part.ValueCount -ne 0))) {
            throw 'Unexpected protocol settings. No changes made.'
        }
    }
} elseif ($Enable -and (Test-Path -LiteralPath 'Registry::HKEY_CLASSES_ROOT\dualbootbridge')) {
    throw 'This URI scheme is already registered by another program.'
}
if ($linked -and ($shortcut.TargetPath -ne $windhawk -or $shortcut.Arguments -ne '-tray-only')) {
    throw 'A different shortcut already uses this name.'
}

function Assert-BridgePortable {
    $settings = Get-Content -LiteralPath "$portable\AppData\Engine\settings.ini"
    $allowed = Join-Path $env:windir 'SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartMenuExperienceHost.exe'
    $sig = Get-AuthenticodeSignature -LiteralPath $windhawk
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'Michael Maltsev' -or
        (Get-Item -LiteralPath $windhawk).VersionInfo.ProductName -ne 'Windhawk' -or
        (Get-Content -LiteralPath "$portable\windhawk.ini") -notcontains 'Portable=1' -or
        $settings -notcontains 'Exclude=*' -or $settings -notcontains "Include=$allowed") {
        throw 'Verify the dedicated portable installation and its Start-only scope.'
    }
}

if ($Disable) {
    if ($linked) {
        $running = Get-Process -Name windhawk -ErrorAction SilentlyContinue
        if ($running -and $running.Path -eq $windhawk) {
            if (@($running).Count -ne 1) { throw 'Close the dedicated Windhawk instance first.' }
            Assert-BridgePortable
            $exit = Start-Process -FilePath $windhawk -ArgumentList '-exit -wait' -PassThru -WindowStyle Hidden
            if (-not $exit.WaitForExit(15000) -or -not $running.WaitForExit(3000)) {
                throw 'Close the dedicated Windhawk instance and retry.'
            }
        }
        Remove-Item -LiteralPath $startup
    }
    if ($exists) {
        foreach ($node in $nodes) {
            if ((Get-Item -LiteralPath $node).SubKeyCount -ne 0) { throw 'Protocol changed.' }
            Remove-Item -LiteralPath $node
        }
    }
    Write-Host 'Removed the optional link and matching login shortcut. Shared themes are managed separately.'
    return
}

$info = (Get-Item -LiteralPath $app).VersionInfo
if ($info.ProductName -ne 'DualBoot Bridge' -or [version]$info.FileVersion -lt [version]'0.2.1.0') {
    throw 'Install DualBoot Bridge 0.2.1 or later first.'
}
if ($StartPortableAtLogin) { Assert-BridgePortable }

$created = @()
try {
    if (-not $exists) {
        [void](New-Item -Path $key -Value 'URL:DualBoot Bridge')
        $created = @($key)
        [void](New-ItemProperty -LiteralPath $key -Name 'DualBootBridgeOwner' -PropertyType String -Value $app)
        [void](New-ItemProperty -LiteralPath $key -Name 'URL Protocol' -PropertyType String -Value '')
        foreach ($node in $nodes[2..0]) {
            [void](New-Item -Path $node)
            $created = @($node) + $created
        }
        Set-Item -LiteralPath $nodes[0] -Value $cmd
    }
    if ((Get-Item -LiteralPath 'Registry::HKEY_CLASSES_ROOT\dualbootbridge\shell\open\command').GetValue('') -ne $cmd) {
        throw 'Could not verify the active handler.'
    }
    if ($StartPortableAtLogin -and -not $linked) {
        $shortcut.TargetPath = $windhawk
        $shortcut.WorkingDirectory = $portable
        $shortcut.Arguments = '-tray-only'
        $shortcut.Description = 'DualBoot Bridge | Start menu button'
        $shortcut.Save()
    }
} catch {
    foreach ($node in $created) {
        if ((Get-Item -LiteralPath $node).SubKeyCount -eq 0) { Remove-Item -LiteralPath $node }
    }
    throw
}
Write-Host 'Registered the macOS confirmation link for the current user.'
