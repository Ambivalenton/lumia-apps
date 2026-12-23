# Replaces the emulator's image by the one of Windows Phone 8.1 Update 1, from Microsoft's ISO.
$ErrorActionPreference = 'Stop'
$url = 'https://download.microsoft.com/download/E/7/D/E7D9744A-06A6-46FB-AEA4-50FAAEC6CE73/windowsphone81sdkupdate1.iso'
$iso = Join-Path $env:RUNNER_TEMP 'update1.iso'
curl.exe --fail --location --silent --show-error --retry 3 --output $iso $url
if ($LASTEXITCODE -ne 0) { throw 'Download failed' }
$drive = (Mount-DiskImage -ImagePath $iso -PassThru | Get-Volume).DriveLetter
$target = Join-Path $env:RUNNER_TEMP 'update1'
Start-Process msiexec.exe -Wait -ArgumentList '/a', "`"${drive}:\packages\WindowsPhone81GDR1VHD\WindowsPhoneSDK-VHD.msi`"", '/qn', "TARGETDIR=`"$target`""
$found = Get-ChildItem $target -Recurse -Filter *.vhd | Select-Object -First 1
if (-not $found) { throw 'No image in the package' }
$image = "${env:ProgramFiles(x86)}\Microsoft SDKs\Windows Phone\v8.1\Emulation\Images\flash.vhd"
Set-ItemProperty $image IsReadOnly $false
Move-Item $found.FullName $image -Force
Dismount-DiskImage -ImagePath $iso | Out-Null
Remove-Item $iso
Get-Item $image | ForEach-Object { Write-Host "$($_.Length) $($_.FullName)" }
