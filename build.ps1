# Compiles HwMonitor.exe with the C# compiler built into Windows (no SDK needed).
$ErrorActionPreference = 'Stop'
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = Get-ChildItem -LiteralPath "$PSScriptRoot\src" -Filter *.cs | ForEach-Object { $_.FullName }

$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/utf8output'
    "/out:$PSScriptRoot\HwMonitor.exe"
    "/lib:$fw,$fw\WPF"
    '/r:PresentationCore.dll', '/r:PresentationFramework.dll', '/r:WindowsBase.dll', '/r:System.Xaml.dll'
    '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Management.dll', '/r:System.Core.dll'
) + $src

& "$fw\csc.exe" $cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed (close HwMonitor first if it is running)" }
Write-Host "OK: HwMonitor.exe"
