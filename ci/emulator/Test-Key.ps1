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

if ($Case -eq 'web') {
    $site = "$env:RUNNER_TEMP\site"
    New-Item -ItemType Directory -Force $site | Out-Null
    [IO.File]::WriteAllText("$site\index.html", '<!DOCTYPE html><title>Lotse</title><p><a href="lotse:suche">Lotse</a></p><script>location.href = "lotse:suche"</script>')
    netsh advfirewall firewall add rule name=site dir=in action=allow protocol=TCP localport=8099 | Out-Null
    Start-Process python -ArgumentList "-m http.server 8099 --directory `"$site`"" -WindowStyle Hidden
}
Invoke-Limited $deploy "/installlaunch `"$dist\Lotse.appx`" /targetdevice:1" 400
Start-Sleep 45
Save-Desktop "$Case-lotse"
if ($Case -eq 'clock') {
    # As after an outage: the phone starts with an old date. The phone takes its time from this machine.
    # Restart-VM counts its time limit by the clock and fails once that jumps, so this resets the phone directly.
    Set-Date (Get-Date).AddYears(-10) | Out-Null
    Get-WmiObject -Namespace root\virtualization\v2 -Class Msvm_ComputerSystem -Filter "Caption='Virtual Machine'" |
        ForEach-Object { Write-Host "Reset: $($_.RequestStateChange(11).ReturnValue)" }
    Start-Sleep 150
    Save-Desktop "$Case-old-date"
    Press-Search 'old-date-key'
    Touch-Phone 433 584 # the left button, "recommended" where Internet Explorer asks
    Start-Sleep 25
    Save-Desktop "$Case-old-date-tapped"
    Set-Date (Get-Date).AddYears(10) | Out-Null
    Start-Sleep 60
}
Press-Search 'key'
Touch-Phone 433 584 # the left button, "recommended" where Internet Explorer asks
Start-Sleep 25
Save-Desktop "$Case-tapped"
Start-Sleep 50
Save-Desktop "$Case-tapped-later"
Press-Search 'key-again'
Touch-Phone 392 637 # back key
Start-Sleep 6
Save-Desktop "$Case-back"
Press-Search 'key-third'
Touch-Phone 507 636
Start-Sleep 5
Touch-Phone 605 165 # Internet Explorer
Start-Sleep 8
Save-Desktop "$Case-browser"
Touch-Phone 376 566 # its open pages
Start-Sleep 5
Save-Desktop "$Case-pages"
Get-VM | ForEach-Object { Write-Host "$($_.Name) $($_.State) $($_.Uptime)"; Restart-VM $_ -Force }
Start-Sleep 150
Get-VM | ForEach-Object { Write-Host "$($_.Name) $($_.State) $($_.Uptime)" }
Save-Desktop "$Case-restarted"
Press-Search 'key-after-restart'
