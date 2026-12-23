# Changes the emulator's image before its first start, the way the app Suchtaste changes a phone.
# The region becomes Germany, because Cortana takes the key in the USA.
# control: nothing else. old: as in build 36. fixed, default: as now, with both forms of the address.
# plain, plaindefault: the same without anything after the page. alarms: a built-in app in place of Lotse.
# web: no app, but a web page that opens Lotse through its protocol; Test-Key.ps1 serves it. app: the page that the app Suchtaste uses.
# natural: Ukraine, where Windows itself does without Bing, with Lotse as the search provider.
param([Parameter(Mandatory)][ValidateSet('control', 'old', 'fixed', 'default', 'natural', 'alarms', 'plain', 'plaindefault', 'web', 'app')][string]$Case)
$ErrorActionPreference = 'Stop'
$switched = $Case -notin 'control', 'natural'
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
if ($switched) {
    $own = if ($Case -eq 'old') { "$base\Suchtaste" } else { "$base\Suchtaste\$update" }
    New-Item -ItemType Directory -Force $own | Out-Null
    foreach ($file in Get-ChildItem "$system\SearchMaps\BingConfiguration\*.xml") {
        $text = [IO.File]::ReadAllText($file.FullName) -replace '(<SearchEnabled\b[^>]*\bvalue\s*=\s*")true"', '${1}false"'
        [IO.File]::WriteAllText("$own\$($file.Name)", $text, (New-Object Text.UTF8Encoding $true))
    }
    $folder += '\Suchtaste'
}

function Invoke-Reg { & reg.exe $args | Out-Null; if ($LASTEXITCODE -ne 0) { throw "reg $args failed" } }
Invoke-Reg load HKLM\WpSystem "$system\config\SYSTEM"
$key = 'HKLM\WpSystem\SearchMaps\Configuration'
Invoke-Reg add $key /f /v DefaultConfigurationVersion /t REG_DWORD /d 35 # the number built into 8.1 RTM
Invoke-Reg add $key /f /v UpdateVersion /t REG_SZ /d $update
Invoke-Reg add $key /f /v IfConfigurationStorageBaseBuilt /t REG_DWORD /d 1
Invoke-Reg add $key /f /v BingConfigurationStorageFolder /t REG_SZ /d $folder
foreach ($hive in 'C:\image\main\Users\Default\NTUSER.DAT', "$system\config\DEFAULT") {
    Invoke-Reg load HKLM\WpUser $hive
    $region = 'HKLM\WpUser\Control Panel\International'
    Invoke-Reg add "$region\Geo" /f /v Nation /t REG_SZ /d $(if ($Case -eq 'natural') { 241 } else { 94 })
    $key = 'HKLM\WpUser\Software\Microsoft\Internet Explorer\SearchProviders'
    if ($Case -ne 'control') {
        $app = switch ($Case) {
            'default' { '5e1d0f0a-6c0b-4b57-9f0e-1c7f6a0c2b11/_default?aktion=suche&q={searchTerms}' }
            'plaindefault' { '5e1d0f0a-6c0b-4b57-9f0e-1c7f6a0c2b11/_default' }
            'plain' { '5e1d0f0a-6c0b-4b57-9f0e-1c7f6a0c2b11/App' }
            'alarms' { '5B04B775-356B-4AA0-AAF8-6491FFEA560A/_default' }
            default { '5e1d0f0a-6c0b-4b57-9f0e-1c7f6a0c2b11/App?aktion=suche&q={searchTerms}' }
        }
        Invoke-Reg add $key /f /v DefaultProvider /t REG_SZ /d Lotse
        Invoke-Reg add "$key\Lotse" /f /v DisplayName /t REG_SZ /d Lotse
        $url = 'https://www.google.com/search?q={searchTerms}'
        if ($Case -eq 'web') {
            $address = Get-NetIPConfiguration | Where-Object IPv4DefaultGateway | Select-Object -First 1
            $url = "http://$($address.IPv4Address.IPAddress):8099/?q={searchTerms}"
            Write-Host $url
        } elseif ($Case -eq 'app') {
            $url = [regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\..\..\apps\Suchtaste\Core\Switcher.cs"), 'Page = "([^"]+)"').Groups[1].Value
            if (-not $url) { throw 'No address in Switcher.cs' }
            Write-Host $url
            & curl.exe -sI $url | Write-Host
        } else { Invoke-Reg add "$key\Lotse" /f /v AppUri /t REG_SZ /d "app://$app" }
        Invoke-Reg add "$key\Lotse" /f /v Url /t REG_SZ /d $url
    }
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    Invoke-Reg unload HKLM\WpUser
}
[GC]::Collect(); [GC]::WaitForPendingFinalizers()
Invoke-Reg unload HKLM\WpSystem
Dismount-VHD $image
Write-Host "Prepared: $Case"
