# Mounts the disk of the emulator and sets $system (System32), $data (SharedData) and $user (NTUSER.DAT of new users).
param([Parameter(Mandatory)][string]$Image, [switch]$ReadOnly)
$disk = Mount-VHD $Image -ReadOnly:$ReadOnly -Passthru | Get-Disk
if ($disk.IsOffline) { Set-Disk $disk.Number -IsOffline $false }
if (-not $ReadOnly -and (Get-Disk $disk.Number).IsReadOnly) { Set-Disk $disk.Number -IsReadOnly $false }
Start-Sleep 3
$system = $null; $data = $null
# The places differ between Windows Phone 8.1 and its Update 1, the contents tell the partitions apart.
foreach ($part in Get-Partition -DiskNumber $disk.Number | Where-Object { $_.Size -gt 1GB }) {
    # Windows remembers where a partition was mounted before, and then gives it no second place.
    $path = $part.AccessPaths | Where-Object { $_ -match '^[A-Z]:' } | Select-Object -First 1
    if (-not $path) {
        $path = "C:\image\$($disk.Number)-$($part.PartitionNumber)-$(Get-Random)"
        New-Item -ItemType Directory -Force $path | Out-Null
        try { $part | Add-PartitionAccessPath -AccessPath $path } catch { Write-Host "Partition $($part.PartitionNumber): $_"; continue }
    }
    $path = $path.TrimEnd('\')
    if (Test-Path "$path\Windows\System32\SearchMaps") { $system = "$path\Windows\System32"; $user = "$path\Users\Default\NTUSER.DAT" }
    elseif (Test-Path "$path\SharedData") { $data = "$path\SharedData" }
}
if (-not $system -or -not $data) { throw 'The partitions of the phone were not found' }
function Invoke-Reg { & reg.exe $args | Out-Null; if ($LASTEXITCODE -ne 0) { throw "reg $args failed" } }
