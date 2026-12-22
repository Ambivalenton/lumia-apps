# Builds the Lotse browser as .appx into dist/. Needs the SDK from Install-WpSdk.ps1 and Node.
param([int]$BuildNumber = 0)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$lotse = "$root\apps\Lotse"
$out = "$lotse\out"
$pf = ${env:ProgramFiles(x86)}

# Web parts, filter lists and certificates.
New-Item -ItemType Directory -Force "$out\web", "$out\lib", "$root\dist" | Out-Null
Push-Location "$lotse\Web"
npm ci --no-audit --no-fund --silent
if ($LASTEXITCODE -ne 0) { throw 'npm failed' }
node build.js "$out\web"
if ($LASTEXITCODE -ne 0) { throw 'Web build failed' }
Pop-Location
& "$PSScriptRoot\Get-LotseData.ps1" -Destination "$out\web"
Copy-Item "$lotse\Assets\lite.txt" "$out\web"

# The TLS library, in the edition for Windows Phone 8.1.
$package = "$env:RUNNER_TEMP\bouncycastle.zip"
curl.exe --fail --location --silent --show-error --retry 4 --output $package https://api.nuget.org/v3-flatcontainer/portable.bouncycastle/1.8.2/portable.bouncycastle.1.8.2.nupkg
if ($LASTEXITCODE -ne 0) { throw 'BouncyCastle download failed' }
if ((Get-FileHash $package -Algorithm SHA256).Hash -ne '982051b68664e0332e405267b39612e13e25010eeafeaaa13a99640a08460c77') { throw 'BouncyCastle has an unexpected checksum' }
Expand-Archive $package "$env:RUNNER_TEMP\bouncycastle" -Force
Copy-Item -LiteralPath "$env:RUNNER_TEMP\bouncycastle\lib\portable-net40+sl5+win8+wp8+wpa81\BouncyCastle.Crypto.dll" "$out\lib"

# The SDK packages lack the project type for WinRT apps. Without XAML files the compiler and the two
# packaging tools are all it takes.
$app = "$out\app"
if (Test-Path $app) { Remove-Item $app -Recurse }
New-Item -ItemType Directory $app | Out-Null
$references = Get-ChildItem "$pf\Reference Assemblies\Microsoft\Framework\WindowsPhoneApp\v8.1\*.dll"
$winmd = Get-ChildItem "$pf\Windows Phone Kits\8.1" -Recurse -Filter Windows.winmd | Select-Object -First 1
if ($references.Count -lt 50 -or -not $winmd) { throw 'Windows Phone 8.1 reference files not found' }
$arguments = @('/noconfig', '/nostdlib+', '/target:appcontainerexe', '/platform:arm', '/optimize+', '/debug:pdbonly', '/langversion:6',
    '/utf8output', '/nologo', '/highentropyva+', '/subsystemversion:6.02', '/define:NETFX_CORE,WINDOWS_PHONE_APP', '/nowarn:1701,1702,2008,4014',
    '/main:Lotse.App', "/out:$app\Lotse.exe", "/reference:$($winmd.FullName)", "/reference:$out\lib\BouncyCastle.Crypto.dll")
$arguments += $references | ForEach-Object { "/reference:$($_.FullName)" }
$arguments += Get-ChildItem "$lotse\App\*.cs", "$lotse\Core\*.cs" | ForEach-Object { $_.FullName }
& "$pf\MSBuild\14.0\Bin\csc.exe" $arguments
if ($LASTEXITCODE -ne 0) { throw 'Compiling Lotse failed' }

Copy-Item "$out\web", "$lotse\App\Assets" $app -Recurse
Copy-Item "$out\lib\BouncyCastle.Crypto.dll" $app
Move-Item "$app\Lotse.pdb" "$out\Lotse.pdb" -Force
[xml]$xml = Get-Content "$lotse\App\AppxManifest.xml" -Encoding UTF8
$xml.Package.Identity.SetAttribute('Version', "1.0.$BuildNumber.0") # the phone only updates to a higher one
$xml.Save("$app\AppxManifest.xml")

$tools = Get-ChildItem "$pf\Windows Kits\10\bin\*\x86\makepri.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName
Get-ChildItem "$root\apps\HalloLumia" -Recurse -Include *.xml, *.pri | Where-Object { $_.FullName -match 'obj' } | ForEach-Object { # TODO
    Write-Host $_.FullName
    if ($_.Name -match 'priconfig') { Get-Content $_.FullName | Write-Host }
    if ($_.Name -match 'pri$') { Write-Host ([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($_.FullName), 0, 8)) }
}
foreach ($v in '6.3.0', '8.1.0', '6.2.1', '10.0.0') {
    (Get-Content "$lotse\App\priconfig.xml" -Raw).Replace('6.3.1', $v) | Set-Content "$out\p.xml"
    & "$tools\makepri.exe" new /pr $app /cf "$out\p.xml" /mn "$app\AppxManifest.xml" /of "$out\$v.pri" /o | Out-Null
    if (Test-Path "$out\$v.pri") { Write-Host "$v $([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$out\$v.pri"), 0, 8))" }
}
& "$tools\makepri.exe" new /pr $app /cf "$lotse\App\priconfig.xml" /mn "$app\AppxManifest.xml" /of "$app\resources.pri" /o
if ($LASTEXITCODE -ne 0) { throw 'makepri failed' }
$appx = "$root\dist\Lotse.appx"
& "$tools\makeappx.exe" pack /d $app /p $appx /o /l
if ($LASTEXITCODE -ne 0) { throw 'makeappx failed' }

# A package without these parts would install but not work.
$check = "$out\check"
& "$tools\makeappx.exe" unpack /p $appx /d $check /o /l | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'The package cannot be unpacked' }
foreach ($file in 'Lotse.exe', 'BouncyCastle.Crypto.dll', 'resources.pri', 'AppxManifest.xml', 'web\shim.js', 'web\polyfills.js', 'web\typescript.js', 'web\compiler.js', 'web\compiler.html', 'web\probe.html', 'web\reader.js', 'web\page.css', 'web\lite.txt', 'web\roots.pem', 'web\filter-easylist.txt', 'web\filter-german.txt') {
    if (-not (Test-Path "$check\$file")) { throw "$file is missing in the package" }
}
Write-Host "Built Lotse.appx ($((Get-Item $appx).Length) bytes)"
