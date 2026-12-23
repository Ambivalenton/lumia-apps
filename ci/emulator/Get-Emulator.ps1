# Takes the Windows Phone 8.1 emulator and its tools from Microsoft's Visual Studio 2015 ISO.
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$url = 'https://download.microsoft.com/download/0/B/C/0BC321A4-013F-479C-84E6-4A2F90B11269/vs2015.com_enu.iso'
$sha256 = '96463572892a0b4dd564f58fbbb1a38d705cad8ca46805dbb4fe6576255c6c01'
$iso = Join-Path $env:RUNNER_TEMP 'vs2015.iso'
curl.exe --fail --location --silent --show-error --retry 3 --output $iso $url
if ($LASTEXITCODE -ne 0) { throw 'Download failed' }
if ((Get-FileHash $iso -Algorithm SHA256).Hash -ne $sha256) { throw 'The ISO has an unexpected checksum' }
$drive = (Mount-DiskImage -ImagePath $iso -PassThru | Get-Volume).DriveLetter
foreach ($package in 'CoreCon', 'MobileTools\XdeHost', 'MobileTools\xdeconfigurator', 'MobileTools\wpsdkcore', 'WindowsPhone81SDK', 'WindowsPhone81VHD') {
    New-Item -ItemType Directory -Force "$Destination\$package" | Out-Null
    Copy-Item "${drive}:\packages\$package\*" "$Destination\$package" -Recurse
}
Dismount-DiskImage -ImagePath $iso | Out-Null
Remove-Item $iso
