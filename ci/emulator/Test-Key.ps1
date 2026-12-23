# Presses the search key in the emulator, before and after a restart, and writes screenshots into the log.
param([Parameter(Mandatory)][string]$Case)
. "$PSScriptRoot\Test-Lotse.ps1" -Apps @()
$dist = "$PSScriptRoot\..\..\dist"

function Press-Search([string]$Name) {
    Touch-Phone 507 636 # Windows key
    Start-Sleep 5
    Touch-Phone 622 637 # search key
    Start-Sleep 6
    Save-Desktop "$Case-$Name"
    Start-Sleep 20
    Save-Desktop "$Case-$Name-later"
}

Invoke-Limited $deploy "/installlaunch `"$dist\Lotse.appx`" /targetdevice:1" 400
Start-Sleep 45
Save-Desktop "$Case-lotse"
Press-Search 'key'
Get-VM | ForEach-Object { Write-Host "$($_.Name) $($_.State) $($_.Uptime)"; Restart-VM $_ -Force }
Start-Sleep 150
Get-VM | ForEach-Object { Write-Host "$($_.Name) $($_.State) $($_.Uptime)" }
Save-Desktop "$Case-restarted"
Press-Search 'key-after-restart'
