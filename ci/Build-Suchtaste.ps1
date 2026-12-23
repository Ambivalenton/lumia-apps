# Tests the Suchtaste app on this machine, then builds it as .appx into dist/. Needs the SDK from Install-WpSdk.ps1.
# The test writes to the real registry paths, so run it on a build machine only.
# The phone needs arm, its emulator x86.
param([int]$BuildNumber = 0, [ValidateSet('arm', 'x86')][string]$Platform = 'arm')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$source = "$root\apps\Suchtaste"
$out = "$source\out"
$app = "$out\app"
$pf = ${env:ProgramFiles(x86)}
$csc = "$pf\MSBuild\14.0\Bin\csc.exe"
if (Test-Path $out) { Remove-Item $out -Recurse }
New-Item -ItemType Directory -Force $app, "$root\dist" | Out-Null
$core = Get-ChildItem "$source\Core\*.cs" | ForEach-Object { $_.FullName }

& $csc /nologo /platform:x64 /langversion:6 "/out:$out\Test.exe" "$source\Test\Test.cs" $core
if ($LASTEXITCODE -ne 0) { throw 'Compiling the test failed' }
& "$out\Test.exe"
if ($LASTEXITCODE -ne 0) { throw 'The test failed' }

$references = Get-ChildItem "$pf\Reference Assemblies\Microsoft\Framework\WindowsPhoneApp\v8.1\*.dll"
$winmd = Get-ChildItem "$pf\Windows Phone Kits\8.1" -Recurse -Filter Windows.winmd | Select-Object -First 1
if ($references.Count -lt 50 -or -not $winmd) { throw 'Windows Phone 8.1 reference files not found' }
$arguments = @('/noconfig', '/nostdlib+', '/target:appcontainerexe', "/platform:$Platform", '/optimize+', '/langversion:6', '/utf8output', '/nologo',
    '/highentropyva+', '/subsystemversion:6.02', '/nowarn:1701,1702,2008', "/out:$app\Suchtaste.exe", "/reference:$($winmd.FullName)")
$arguments += $references | ForEach-Object { "/reference:$($_.FullName)" }
$arguments += Get-ChildItem "$source\App\*.cs" | ForEach-Object { $_.FullName }
& $csc ($arguments + $core)
if ($LASTEXITCODE -ne 0) { throw 'Compiling Suchtaste failed' }

Copy-Item "$source\App\Assets" $app -Recurse
[xml]$xml = Get-Content "$source\App\AppxManifest.xml" -Encoding UTF8
$xml.Package.Identity.SetAttribute('Version', "1.0.$BuildNumber.0") # the phone only updates to a higher one
$xml.Package.Identity.SetAttribute('ProcessorArchitecture', $Platform)
$xml.Save("$app\AppxManifest.xml")

$tools = Get-ChildItem "$pf\Windows Kits\10\bin\*\x86\makepri.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName
& "$tools\makepri.exe" new /pr $app /cf "$source\App\priconfig.xml" /mn "$app\AppxManifest.xml" /of "$app\resources.pri" /o
if ($LASTEXITCODE -ne 0) { throw 'makepri failed' }
& "$tools\makeappx.exe" pack /d $app /p "$root\dist\Suchtaste.appx" /o /l
if ($LASTEXITCODE -ne 0) { throw 'makeappx failed' }
Write-Host "Built Suchtaste.appx ($((Get-Item "$root\dist\Suchtaste.appx").Length) bytes)"
