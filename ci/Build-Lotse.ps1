# Builds the Lotse browser as .appx into dist/. Needs the SDK from Install-WpSdk.ps1 and Node.
param([int]$BuildNumber = 0)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$lotse = "$root\apps\Lotse"
$out = "$lotse\out"
$pf = ${env:ProgramFiles(x86)}

# The Visual Studio core package also holds the targets for WinRT apps.
$xaml = "$pf\MSBuild\Microsoft\WindowsXaml\v14.0"
if (-not (Test-Path "$xaml\Microsoft.Windows.UI.Xaml.CSharp.targets")) {
    $source = Get-ChildItem "$env:RUNNER_TEMP\vs-core" -Recurse -Filter Microsoft.Windows.UI.Xaml.CSharp.targets |
        Where-Object { $_.FullName -match 'v14\.0' } | Select-Object -First 1
    if (-not $source) { throw 'Targets for WinRT apps not found in the Visual Studio core package' }
    Get-ChildItem "$env:RUNNER_TEMP\vs-core" -Recurse -Filter *Xaml*.targets | ForEach-Object { Write-Host $_.FullName }
    Get-ChildItem "$env:RUNNER_TEMP\vs-core" -Recurse -Directory | Where-Object { $_.FullName -match 'WindowsXaml' } | ForEach-Object { Write-Host $_.FullName }
    Get-ChildItem "$env:RUNNER_TEMP\wpsdk","$pf\MSBuild" -Recurse -Filter *Xaml* | ForEach-Object { Write-Host $_.FullName }
    New-Item -ItemType Directory -Force $xaml | Out-Null
    Copy-Item "$($source.DirectoryName)\*" $xaml -Recurse -Force
}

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

$manifest = "$lotse\App\Package.appxmanifest"
[xml]$xml = Get-Content $manifest -Encoding UTF8
$xml.Package.Identity.SetAttribute('Version', "1.0.$BuildNumber.0")
$xml.Save($manifest)

$tools = Get-ChildItem "$pf\Windows Kits\10\bin\*\x86\makepri.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName
& "$pf\MSBuild\14.0\Bin\MSBuild.exe" "$lotse\App\Lotse.csproj" /t:Rebuild /p:Configuration=Release /p:Platform=ARM `
    /p:VisualStudioVersion=14.0 /p:GenerateAppxPackageOnBuild=true "/p:AppxPackageDir=$env:RUNNER_TEMP\lotse-appx\" `
    "/p:MakePriExeFullPath=$tools\makepri.exe" "/p:MakeAppxExeFullPath=$tools\makeappx.exe" /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw 'Build of Lotse failed' }

$appx = @(Get-ChildItem "$env:RUNNER_TEMP\lotse-appx" -Recurse -Filter *.appx | Where-Object { $_.FullName -notmatch 'Dependencies' })
if ($appx.Count -ne 1) { throw "Expected one .appx, found $($appx.Count)" }

# A package without these parts would install but not work.
& "$tools\makeappx.exe" unpack /p $appx[0].FullName /d "$env:RUNNER_TEMP\lotse-check" /o /q
if ($LASTEXITCODE -ne 0) { throw 'The package cannot be unpacked' }
foreach ($file in 'Lotse.exe', 'BouncyCastle.Crypto.dll', 'resources.pri', 'AppxManifest.xml', 'web\shim.js', 'web\polyfills.js', 'web\typescript.js', 'web\compiler.html', 'web\probe.html', 'web\reader.js', 'web\page.css', 'web\lite.txt', 'web\roots.pem', 'web\filter-easylist.txt', 'web\filter-german.txt') {
    if (-not (Test-Path "$env:RUNNER_TEMP\lotse-check\$file")) { throw "$file is missing in the package" }
}
Get-Content "$env:RUNNER_TEMP\lotse-check\AppxManifest.xml" | Write-Host
Copy-Item $appx[0].FullName "$root\dist\Lotse.appx"
Write-Host "Built Lotse.appx ($($appx[0].Length) bytes)"
