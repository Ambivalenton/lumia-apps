#Requires -RunAsAdministrator
# Installiert die neueste Version einer App per USB auf dem Lumia.
# Beim ersten Start richtet das Skript Microsofts Übertragungsprogramm AppDeployCmd ein.
param([string]$App = 'HalloLumia')
$ErrorActionPreference = 'Stop'

$deploy = "${env:ProgramFiles(x86)}\Microsoft SDKs\Windows Phone\v8.1\Tools\AppDeploy\AppDeployCmd.exe"
$temp = Join-Path $env:TEMP 'lumia-apps'
New-Item -ItemType Directory -Force $temp | Out-Null

function Save-Url([string]$Url, [string]$Path) {
    curl.exe --fail --location --retry 3 --output $Path $Url
    if ($LASTEXITCODE -ne 0) { throw "Download fehlgeschlagen: $Url" }
}

if (-not (Test-Path $deploy)) {
    # Gleiche ISO wie in ci/Get-WpSdk.ps1.
    $iso = Join-Path $temp 'vs2015.iso'
    Write-Host 'Lade das Windows-Phone-SDK von Microsoft (3,9 GB, nur beim ersten Mal) ...'
    Save-Url 'https://download.microsoft.com/download/0/B/C/0BC321A4-013F-479C-84E6-4A2F90B11269/vs2015.com_enu.iso' $iso
    if ((Get-FileHash $iso -Algorithm SHA256).Hash -ne '96463572892a0b4dd564f58fbbb1a38d705cad8ca46805dbb4fe6576255c6c01') {
        throw 'Die ISO-Datei ist beschädigt. Bitte noch einmal starten.'
    }
    $drive = (Mount-DiskImage -ImagePath $iso -PassThru | Get-Volume).DriveLetter
    try {
        foreach ($msi in 'CoreCon\MobileTools_WPSDKCore_net.msi', 'WindowsPhone81SDK\WindowsPhoneSdk-Desktop.msi') {
            Write-Host "Installiere $msi ..."
            $process = Start-Process msiexec.exe -Wait -PassThru -ArgumentList `
                '/i', "`"${drive}:\packages\$msi`"", '/qn', '/norestart', 'VSEXTUI=1'
            if ($process.ExitCode -notin 0, 3010) { throw "$msi ist mit Code $($process.ExitCode) fehlgeschlagen" }
        }
    }
    finally {
        Dismount-DiskImage -ImagePath $iso | Out-Null
    }
    Remove-Item $iso
}

# Silverlight-Apps kommen als .xap, WinRT-Apps wie Lotse als .appx.
$release = 'https://github.com/Ambivalenton/lumia-apps/releases/latest/download'
$package = $null
foreach ($type in 'xap', 'appx') {
    $file = Join-Path $temp "$App.$type"
    curl.exe --fail --location --silent --retry 3 --output $file "$release/$App.$type"
    if ($LASTEXITCODE -eq 0) { $package = $file; break }
}
if (-not $package) { throw "Im neuesten Release gibt es kein Paket für $App." }

Read-Host 'Lumia per USB anschließen, Bildschirm entsperren und offen lassen, dann Enter drücken'
& $deploy /installlaunch $package /targetdevice:de
if ($LASTEXITCODE -ne 0) { throw "Installation fehlgeschlagen (Code $LASTEXITCODE)" }
