# Changes the settings of the phone's users between two starts, when their hives exist. Only then can users differ, as on a real phone.
param([Parameter(Mandatory)][string]$Case)
$ErrorActionPreference = 'Stop'
function Open-ToApps([string]$Key) {
    $acl = Get-Acl "Registry::$Key"
    foreach ($sid in 'S-1-1-0', 'S-1-15-2-1') {
        $acl.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule (New-Object Security.Principal.SecurityIdentifier $sid), 'FullControl', 'ContainerInherit', 'None', 'Allow'))
    }
    Set-Acl "Registry::$Key" $acl
}
$phones = @(Get-VM)
$running = $phones | Where-Object { $_.State -eq "Running" }
Get-VM | ForEach-Object { Write-Host "$($_.Name) $($_.State) $(($_ | Get-VMHardDiskDrive).Path)" }
$image = $phones | ForEach-Object { ($_ | Get-VMHardDiskDrive).Path } | Select-Object -First 1
$phones | Stop-VM -TurnOff -Force
Start-Sleep 5
. "$PSScriptRoot\Mount-Phone.ps1" -Image $image
$users = Join-Path (Split-Path $data) 'Users'
foreach ($hive in Get-ChildItem "$users\*\NTUSER.DAT" -Force) {
    $name = $hive.Directory.Name
    try { Invoke-Reg load HKLM\WpUser $hive.FullName } catch { Write-Host "${name}: $_"; continue }
    $key = 'HKLM\WpUser\Software\Microsoft\Internet Explorer\SearchProviders'
    Write-Host "User $name"
    if ($Case -eq 'apps' -and $name -eq 'DefApps') {
        $url = [regex]::Match([IO.File]::ReadAllText("$PSScriptRoot\..\..\apps\Suchtaste\Core\Switcher.cs"), 'Page = "([^"]+)"').Groups[1].Value
        Invoke-Reg add $key /f /v DefaultProvider /t REG_SZ /d Lotse
        Invoke-Reg add "$key\Lotse" /f /v DisplayName /t REG_SZ /d Lotse
        Invoke-Reg add "$key\Lotse" /f /v Url /t REG_SZ /d $url
        Write-Host '  provider set'
    }
    if ($Case -eq 'real') { Invoke-Reg add $key /f; Open-ToApps 'HKEY_LOCAL_MACHINE\WpUser\Software\Microsoft\Internet Explorer\SearchProviders' }
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    Invoke-Reg unload HKLM\WpUser
}
if ($Case -eq 'real') {
    Invoke-Reg load HKLM\WpSystem "$system\config\SYSTEM"
    Open-ToApps 'HKEY_LOCAL_MACHINE\WpSystem\SearchMaps\Configuration'
    [GC]::Collect(); [GC]::WaitForPendingFinalizers()
    Invoke-Reg unload HKLM\WpSystem
    # Only the folder itself, so that new files get the rights that Windows passes on there, plus ours for the app.
    foreach ($sid in '*S-1-1-0', '*S-1-15-2-1') { icacls "$data\BingConfiguration" /grant "${sid}:(RX,W,DC)" /Q | Write-Host }
}
Dismount-VHD $image
$running | Start-VM
Start-Sleep 150
