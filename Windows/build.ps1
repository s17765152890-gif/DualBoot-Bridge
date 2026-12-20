# SPDX-License-Identifier: BSD-3-Clause
[CmdletBinding()]
param(
    [string] $ProfilePath,
    [string] $OutputRoot = (Join-Path $env:LOCALAPPDATA 'DualBootBridge\build'),
    [switch] $TestsOnly
)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'Requires .NET Framework 4.8 x64.' }
$framework = Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full'
if ($framework.Release -lt 528040) { throw 'Requires .NET Framework 4.8 or later.' }
if (-not $TestsOnly) {
    if (-not $ProfilePath) { throw 'Pass -ProfilePath with a private machine binding file.' }
    $ProfilePath = (Resolve-Path -LiteralPath $ProfilePath).Path
}
$build = New-Item -ItemType Directory -Path (Join-Path $OutputRoot ([guid]::NewGuid().ToString('N')))
function Invoke-BridgeCompiler([string[]]$CompilerArgs) {
    & $compiler /nologo /codepage:65001 /warnaserror+ /platform:x64 /optimize+ @CompilerArgs
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    $shared = @('/r:System.Management.dll', '/r:System.Web.Extensions.dll',
                'Runtime.cs', 'Requests.cs', 'Storage.cs', 'Workflow.cs')
    $test = Join-Path $build.FullName 'WindowsTests.exe'
    Invoke-BridgeCompiler (@('/target:exe', "/out:$test", '..\tests\WindowsTests.cs') + $shared)
    & $test
    if ($LASTEXITCODE -ne 0) { throw 'Host tests failed.' }
    if ($TestsOnly) { return }
    $generator = Join-Path $build.FullName 'MakeIcon.exe'
    $icon = Join-Path $build.FullName 'Bridge.ico'
    Invoke-BridgeCompiler @('/target:exe', '/define:BUILD_ICON', "/out:$generator", '/r:System.Drawing.dll', 'Artwork.cs')
    & $generator $icon
    if ($LASTEXITCODE -ne 0) { throw 'Could not render icon.' }
    $app = Join-Path $build.FullName 'DualBootBridge.exe'
    Invoke-BridgeCompiler (@('/target:winexe', "/out:$app", "/win32icon:$icon", '/win32manifest:app.manifest',
        "/resource:$ProfilePath,bridge.profile", '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll',
        'Program.cs', 'TrayMenu.cs', 'Artwork.cs') + $shared)
    $check = Start-Process -FilePath $app -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru
    if ($check.ExitCode -ne 0) { throw "Menu/profile check failed ($($check.ExitCode))." }
    Write-Host 'PASS menu and private binding'
    Write-Output $app
} finally { Pop-Location }
