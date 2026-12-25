# Changes the emulator's image before its first start, the way the app Suchtaste changes a phone.
# The region becomes Germany, because Cortana takes the key in the USA.
# control: nothing else. old: as in build 36. fixed, default: as now, with both forms of the address.
# plain, plaindefault: the same without anything after the page. alarms: a built-in app in place of Lotse.
# web: no app, but a web page that opens Lotse through its protocol; Test-Key.ps1 serves it. app: the page that the app Suchtaste uses.
# natural: Ukraine, where Windows itself does without Bing, with Lotse as the search provider.
# untouched: only the region, to see what Windows builds by itself.
# Without an update from Bing, like the Lumia 1020 here:
# noprovider: Bing is off, but no other provider is set. unreadable: Windows' search may not read the files that switch Bing off.
# inplace: the files changed where Windows keeps them, which is what the app Suchtaste does.
# direct: Lotse's own protocol as the address, without a web page. http: the page without encryption.
# bing: Windows' own search app stays, but asks bing-server.py on this machine instead of www.bing.com.
# Version is the number built into BingConfigurationClient.dll: 35 in 8.1, 1011 in Update 1.
param([Parameter(Mandatory)][ValidateSet('control', 'old', 'fixed', 'default', 'natural', 'alarms', 'plain', 'plaindefault', 'web', 'app', 'untouched', 'noprovider', 'unreadable', 'inplace', 'direct', 'http', 'bing')][string]$Case, [int]$Version = 35)
$ErrorActionPreference = 'Stop'
$switched = $Case -notin 'control', 'natural', 'untouched', 'inplace', 'direct', 'http', 'bing'
$image = "${env:ProgramFiles(x86)}\Microsoft SDKs\Windows Phone\v8.1\Emulation\Images\flash.vhd"
Set-ItemProperty $image IsReadOnly $false
. "$PSScriptRoot\Mount-Phone.ps1" -Image $image
$base = "$data\BingConfiguration"
$update = if ($Case -in 'noprovider', 'unreadable', 'inplace', 'direct', 'http', 'bing') { '' } else { '7.2' }

# What Windows itself has built on a phone in use.
if ($Case -ne 'untouched') {
    New-Item -ItemType Directory -Force "$base\$update" | Out-Null
    Copy-Item "$system\SearchMaps\BingConfiguration\*.xml" $base
    Copy-Item "$system\SearchMaps\BingConfiguration\*.xml" "$base\$update"
}
$folder = 'C:\Data\SharedData\BingConfiguration'
function Set-BingOff([string]$To) {
    foreach ($file in Get-ChildItem "$system\SearchMaps\BingConfiguration\*.xml") {
        $text = [IO.File]::ReadAllText($file.FullName) -replace '(<SearchEnabled\b[^>]*\bvalue\s*=\s*")true"', '${1}false"'
        [IO.File]::WriteAllText("$To\$($file.Name)", $text, (New-Object Text.UTF8Encoding $true))
    }
}
if ($Case -in 'inplace', 'direct', 'http') { Set-BingOff $base }
if ($Case -eq 'bing') {
    $address = Get-NetIPConfiguration | Where-Object IPv4DefaultGateway | Select-Object -First 1
    $server = "http://$($address.IPv4Address.IPAddress):8099/"
    $end = "<NonOSSEndPoints><NonOSSEndPoint name=`"HOSEEndPoint`"><Server value=`"$server`" type=`"URL`" /><PPEServer value=`"$server`" type=`"URL`" /><INTServer value=`"$server`" type=`"URL`" /><CookieDomain value=`"$server`" type=`"string`" /></NonOSSEndPoint></NonOSSEndPoints>"
    foreach ($file in Get-ChildItem "$base\BingConfiguration_*-*.xml") {
        $text = [IO.File]::ReadAllText($file.FullName) -replace '<NonOSSEndPoints\s*/>', $end
        if ($file.Name -eq 'BingConfiguration_de-DE.xml' -and -not $text.Contains($server)) { throw 'No place for the address' }
        [IO.File]::WriteAllText($file.FullName, $text, (New-Object Text.UTF8Encoding $true))
    }
    # The search app opens other apps only for addresses on this list.
    $file = "$base\BingConfiguration_common.xml"
    [IO.File]::WriteAllText($file, ([IO.File]::ReadAllText($file) -replace '(<Prefix value="mailto:" type="string" />)', '$1<Prefix value="lotse:" type="string" />'), (New-Object Text.UTF8Encoding $true))
    Write-Host $server
}
if ($switched) {
    $own = if ($Case -eq 'old') { "$base\Suchtaste" } else { "$base\Suchtaste\$update" }
    New-Item -ItemType Directory -Force $own | Out-Null
    Set-BingOff $own
    if ($Case -eq 'unreadable') { icacls "$base\Suchtaste" /inheritance:r /grant '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' /T /Q | Write-Host }
    $folder += '\Suchtaste'
}

Invoke-Reg load HKLM\WpSystem "$system\config\SYSTEM"
$key = 'HKLM\WpSystem\SearchMaps\Configuration'
if ($Case -ne 'untouched') {
    Invoke-Reg add $key /f /v DefaultConfigurationVersion /t REG_DWORD /d $Version
    if ($update) { Invoke-Reg add $key /f /v UpdateVersion /t REG_SZ /d $update }
    Invoke-Reg add $key /f /v IfConfigurationStorageBaseBuilt /t REG_DWORD /d 1
    Invoke-Reg add $key /f /v BingConfigurationStorageFolder /t REG_SZ /d $folder
}
foreach ($hive in $user, "$system\config\DEFAULT") {
    Invoke-Reg load HKLM\WpUser $hive
    $region = 'HKLM\WpUser\Control Panel\International'
    Invoke-Reg add "$region\Geo" /f /v Nation /t REG_SZ /d $(if ($Case -eq 'natural') { 241 } else { 94 })
    $key = 'HKLM\WpUser\Software\Microsoft\Internet Explorer\SearchProviders'
    if ($Case -notin 'control', 'untouched', 'noprovider', 'bing') {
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
        } elseif ($Case -in 'app', 'unreadable', 'inplace', 'direct', 'http') {
            $url = [regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\..\..\apps\Suchtaste\Core\Switcher.cs"), 'Page = "([^"]+)"').Groups[1].Value
            if (-not $url) { throw 'No address in Switcher.cs' }
            if ($Case -eq 'http') { $url = $url -replace '^https', 'http' }
            if ($Case -eq 'direct') { $url = 'lotse:suche?q={searchTerms}' }
            Write-Host $url
            if ($Case -ne 'direct') { & curl.exe -sI $url | Write-Host }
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
