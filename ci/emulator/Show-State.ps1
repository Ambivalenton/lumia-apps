# Stops the emulator and lists what Windows has made of the settings for the search key.
$ErrorActionPreference = 'Stop'
$paths = Get-VM | ForEach-Object { $drive = ($_ | Get-VMHardDiskDrive).Path; Stop-VM $_ -TurnOff -Force; $drive }
Start-Sleep 5
$image = $paths | Select-Object -First 1
Write-Host $image
. "$PSScriptRoot\Mount-Phone.ps1" -Image $image -ReadOnly
$copy = "$env:RUNNER_TEMP\hive"
New-Item -ItemType Directory -Force $copy | Out-Null
Copy-Item "$system\config\SYSTEM*" $copy -Force
Get-ChildItem $copy -Force | ForEach-Object { $_.Attributes = 'Normal' }
Invoke-Reg load HKLM\WpAfter "$copy\SYSTEM"
reg.exe query HKLM\WpAfter\SearchMaps\Configuration | Out-String | Write-Host
reg.exe query HKLM\WpAfter\SearchMaps /s /f Bing | Out-String | Write-Host
foreach ($file in Get-ChildItem "$data\BingConfiguration" -Recurse -Force) {
    if ($file.PSIsContainer) { Write-Host "[$($file.FullName)] $($file.LastWriteTime)"; continue }
    if ($file.Name -notmatch '^BingConfiguration_.*-DE') { if ($file.Name -notlike 'BingConfiguration_*') { Write-Host "$($file.FullName) $($file.Length)" }; continue }
    $line = [regex]::Match([IO.File]::ReadAllText($file.FullName), '<SearchEnabled[^>]*>').Value
    Write-Host "$($file.FullName) $($file.Length) $($file.LastWriteTime) $line"
}
[GC]::Collect(); [GC]::WaitForPendingFinalizers()
Invoke-Reg unload HKLM\WpAfter
Dismount-VHD $image
