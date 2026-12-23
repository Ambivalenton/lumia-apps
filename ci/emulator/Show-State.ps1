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
foreach ($path in "$data\BingConfiguration", "$data\BingConfiguration\BingConfiguration_de-DE.xml", "$data\BingConfiguration\Suchtaste", "$data\BingConfiguration\Suchtaste\BingConfiguration_de-DE.xml") {
    if (Test-Path $path) { icacls $path | Out-String | Write-Host }
}
foreach ($hive in Get-ChildItem "$(Join-Path (Split-Path $data) 'Users')\*\NTUSER.DAT*" -Force | Group-Object { $_.Directory.Name }) {
    $to = "$copy\$($hive.Name)"
    New-Item -ItemType Directory -Force $to | Out-Null
    $hive.Group | ForEach-Object { Copy-Item $_.FullName $to -Force -ErrorAction SilentlyContinue }
    Get-ChildItem $to -Force | ForEach-Object { $_.Attributes = 'Normal' }
    Write-Host "User $($hive.Name)"
    try { Invoke-Reg load HKLM\WpUserAfter "$to\NTUSER.DAT" } catch { Write-Host "$_"; continue }
    reg.exe query 'HKLM\WpUserAfter\Software\Microsoft\Internet Explorer\SearchProviders' /s | Out-String | Write-Host
    reg.exe query 'HKLM\WpUserAfter\Control Panel\International\Geo' | Out-String | Write-Host
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    Invoke-Reg unload HKLM\WpUserAfter
}
[GC]::Collect(); [GC]::WaitForPendingFinalizers()
Invoke-Reg unload HKLM\WpAfter
Dismount-VHD $image
