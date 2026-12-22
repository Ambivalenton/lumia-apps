# Downloads the Visual Studio 2015 ISO from Microsoft and keeps only the
# installer packages needed to build Windows Phone 8.1 apps.
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'

$url = 'https://download.microsoft.com/download/0/B/C/0BC321A4-013F-479C-84E6-4A2F90B11269/vs2015.com_enu.iso'
$sha256 = '96463572892a0b4dd564f58fbbb1a38d705cad8ca46805dbb4fe6576255c6c01'
$packages = @(
    'BuildTools_MSBuild_x86'
    'BuildTools_MSBuildResMsi_x86'
    'communitycore'
    'CoreCon'
    'MobileTools\AddInCore'
    'PhoneAddon\SharedCore'
    'WindowsPhone81SDK'
)

$iso = Join-Path $env:RUNNER_TEMP 'vs2015.iso'
curl.exe --fail --location --silent --show-error --retry 3 --output $iso $url
if ($LASTEXITCODE -ne 0) { throw "Download failed (curl exit code $LASTEXITCODE)" }
if ((Get-FileHash $iso -Algorithm SHA256).Hash -ne $sha256) { throw 'The ISO has an unexpected checksum' }

$drive = (Mount-DiskImage -ImagePath $iso -PassThru | Get-Volume).DriveLetter
try {
    foreach ($package in $packages) {
        $target = Join-Path $Destination $package
        New-Item -ItemType Directory -Force $target | Out-Null
        Copy-Item "${drive}:\packages\$package\*" $target -Recurse
    }
}
finally {
    Dismount-DiskImage -ImagePath $iso | Out-Null
}
Remove-Item $iso
