# Builds windows\WakeWordMaker.exe with Windows' own C# compiler (.NET Framework 4.8): nothing to install.
# The maker's scripts (scripts\*) are built into the .exe; the app copies them out when it starts.
# Run: powershell -ExecutionPolicy Bypass -File windows\build.ps1

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = Split-Path -Parent $here
$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw 'The .NET Framework 4 C# compiler was not found.' }

$resources = Get-ChildItem (Join-Path $repo 'scripts') -File |
    Where-Object { $_.Extension -in '.sh', '.py', '.txt' } |
    ForEach-Object { '/resource:' + $_.FullName + ',scripts/' + $_.Name }

$out = Join-Path $here 'WakeWordMaker.exe'
$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
    "/out:$out",
    "/r:$fw\WPF\PresentationFramework.dll", "/r:$fw\WPF\PresentationCore.dll", "/r:$fw\WPF\WindowsBase.dll",
    "/r:$fw\System.Xaml.dll", '/r:System.dll', '/r:System.Core.dll'
)
$icon = Join-Path $here 'icon.ico'
if (Test-Path $icon) { $cscArgs += "/win32icon:$icon" }
$cscArgs += $resources
$cscArgs += (Join-Path $here 'WakeWordMaker.cs')

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Write-Host "Built $out"
