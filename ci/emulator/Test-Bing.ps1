# Searches with Windows' own search app while bing-server.py stands in for Bing, and writes screenshots and requests into the log.
. "$PSScriptRoot\Test-Lotse.ps1" -Apps @()
$log = "$env:RUNNER_TEMP\bing.txt"
netsh advfirewall firewall add rule name=site dir=in action=allow protocol=TCP localport=8099 | Out-Null
Start-Process python -ArgumentList "`"$PSScriptRoot\bing-server.py`" 8099" -WindowStyle Hidden -RedirectStandardOutput $log -RedirectStandardError "$log.err"
Invoke-Limited $deploy "/installlaunch `"$PSScriptRoot\..\..\dist\Lotse.appx`" /targetdevice:1" 400
Start-Sleep 45
Touch-Phone 622 637 # search key
Start-Sleep 12
Touch-Phone 577 584 # no location
Start-Sleep 15
Save-Desktop 'bing-home'
$letters = [ordered]@{ q = 368; w = 401; e = 433; r = 465; t = 498; y = 530; u = 563; i = 595 }
foreach ($letter in $letters.Keys) {
    Write-Host "@letter $letter"
    Touch-Phone 507 636 # Windows key
    Start-Sleep 4
    Touch-Phone 622 637
    Start-Sleep 8
    Touch-Phone 460 147 # search box
    Start-Sleep 5
    Touch-Phone $letters[$letter] 377
    Start-Sleep 2
    Save-Desktop "bing-$letter-typed"
    Touch-Phone 634 534 # enter
    Start-Sleep 12
    Save-Desktop "bing-$letter"
    Start-Sleep 25
    Save-Desktop "bing-$letter-later"
    if ($letter -eq 'q') {
        Touch-Phone 400 300 # one of the two links, if they are where the picture shows them
        Start-Sleep 20
        Save-Desktop 'bing-link'
    }
}
Get-Content $log, "$log.err" -ErrorAction SilentlyContinue | ForEach-Object { Write-Host $_ }
