# Changes the emulator's image before its first start, the way the app Suchtaste changes a phone.
# control: nothing. old: as in build 36. fixed, default: as now, with both forms of the address.
# app: only prepares a phone like Erik's and gives apps the right to write, so that Suchtaste itself can switch.
param([Parameter(Mandatory)][ValidateSet('control', 'old', 'fixed', 'default', 'app')][string]$Case)
$ErrorActionPreference = 'Stop'
if ($Case -eq 'control') { return }
$image = "${env:ProgramFiles(x86)}\Microsoft SDKs\Windows Phone\v8.1\Emulation\Images\flash.vhd"
Set-ItemProperty $image IsReadOnly $false
$disk = Mount-VHD $image -Passthru | Get-Disk
if ($disk.IsOffline) { Set-Disk $disk.Number -IsOffline $false }
if ((Get-Disk $disk.Number).IsReadOnly) { Set-Disk $disk.Number -IsReadOnly $false }
Get-Partition -DiskNumber $disk.Number | Format-Table PartitionNumber, Offset, Size, Type, DriveLetter | Out-String | Write-Host
foreach ($part in @{ Name = 'main'; Offset = 88193 * 512 }, @{ Name = 'data'; Offset = 9483625 * 512 }) {
    New-Item -ItemType Directory -Force "C:\image\$($part.Name)" | Out-Null
    Get-Partition -DiskNumber $disk.Number | Where-Object Offset -eq $part.Offset | Add-PartitionAccessPath -AccessPath "C:\image\$($part.Name)"
}
$system = 'C:\image\main\Windows\System32'
$base = 'C:\image\data\SharedData\BingConfiguration'
$update = '7.2'

# What Windows itself has built on a phone in use.
New-Item -ItemType Directory -Force "$base\$update" | Out-Null
Copy-Item "$system\SearchMaps\BingConfiguration\*.xml" $base
Copy-Item "$system\SearchMaps\BingConfiguration\*.xml" "$base\$update"
$folder = 'C:\Data\SharedData\BingConfiguration'
if ($Case -ne 'app') {
    $own = if ($Case -eq 'old') { "$base\Suchtaste" } else { "$base\Suchtaste\$update" }
    New-Item -ItemType Directory -Force $own | Out-Null
    foreach ($file in Get-ChildItem "$system\SearchMaps\BingConfiguration\*.xml") {
        $text = [IO.File]::ReadAllText($file.FullName) -replace '(<SearchEnabled\b[^>]*\bvalue\s*=\s*")true"', '${1}false"'
        [IO.File]::WriteAllText("$own\$($file.Name)", $text, (New-Object Text.UTF8Encoding $true))
    }
    $folder += '\Suchtaste'
}

function Invoke-Reg { & reg.exe $args | Out-Null; if ($LASTEXITCODE -ne 0) { throw "reg $args failed" } }
function Open-ToApps([string]$Key) {
    $acl = Get-Acl "Registry::$Key"
    foreach ($sid in 'S-1-1-0', 'S-1-15-2-1') {
        $acl.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule (New-Object Security.Principal.SecurityIdentifier $sid), 'FullControl', 'ContainerInherit', 'None', 'Allow'))
    }
    Set-Acl "Registry::$Key" $acl
}
Invoke-Reg load HKLM\WpSystem "$system\config\SYSTEM"
$key = 'HKLM\WpSystem\SearchMaps\Configuration'
Invoke-Reg add $key /f /v DefaultConfigurationVersion /t REG_DWORD /d 35 # the number built into 8.1 RTM
Invoke-Reg add $key /f /v UpdateVersion /t REG_SZ /d $update
Invoke-Reg add $key /f /v IfConfigurationStorageBaseBuilt /t REG_DWORD /d 1
Invoke-Reg add $key /f /v BingConfigurationStorageFolder /t REG_SZ /d $folder
if ($Case -eq 'app') { Open-ToApps 'HKEY_LOCAL_MACHINE\WpSystem\SearchMaps\Configuration' }
foreach ($hive in 'C:\image\main\Users\Default\NTUSER.DAT', "$system\config\DEFAULT") {
    Invoke-Reg load HKLM\WpUser $hive
    $key = 'HKLM\WpUser\Software\Microsoft\Internet Explorer\SearchProviders'
    if ($Case -eq 'app') { Open-ToApps 'HKEY_LOCAL_MACHINE\WpUser\Software\Microsoft\Internet Explorer\SearchProviders' }
    else {
        $page = if ($Case -eq 'default') { '_default' } else { 'App' }
        Invoke-Reg add $key /f /v DefaultProvider /t REG_SZ /d Lotse
        Invoke-Reg add "$key\Lotse" /f /v DisplayName /t REG_SZ /d Lotse
        Invoke-Reg add "$key\Lotse" /f /v AppUri /t REG_SZ /d "app://5e1d0f0a-6c0b-4b57-9f0e-1c7f6a0c2b11/${page}?aktion=suche&q={searchTerms}"
        Invoke-Reg add "$key\Lotse" /f /v Url /t REG_SZ /d 'https://www.google.com/search?q={searchTerms}'
    }
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    Invoke-Reg unload HKLM\WpUser
}
[GC]::Collect(); [GC]::WaitForPendingFinalizers()
Invoke-Reg unload HKLM\WpSystem
if ($Case -eq 'app') {
    foreach ($sid in '*S-1-1-0', '*S-1-15-2-1') { icacls $base /grant "${sid}:(OI)(CI)F" /T /Q | Write-Host }
}
Dismount-VHD $image
Write-Host "Prepared: $Case"
