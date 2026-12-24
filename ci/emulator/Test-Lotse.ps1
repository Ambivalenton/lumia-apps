# Starts Lotse in the Windows Phone 8.1 emulator and writes screenshots into the log.
param([Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Apps) # name=package
$pf = ${env:ProgramFiles(x86)}
$tools = "$pf\Microsoft SDKs\Windows Phone\v8.1\Tools"
$deploy = "$tools\AppDeploy\AppDeployCmd.exe"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms

function Invoke-Limited([string]$File, [string]$Arguments, [int]$Seconds) {
    Write-Host "> $(Split-Path $File -Leaf) $Arguments"
    $out = "$env:RUNNER_TEMP\out.txt"
    $process = Start-Process $File -ArgumentList $Arguments -PassThru -NoNewWindow -RedirectStandardOutput $out -RedirectStandardError "$out.err"
    if (-not $process.WaitForExit($Seconds * 1000)) { Write-Host "still running after $Seconds s"; Stop-Process -Id $process.Id -Force }
    Get-Content $out, "$out.err" -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  $_" }
}

function Write-Picture([Drawing.Bitmap]$Picture, [string]$Name) {
    $memory = New-Object IO.MemoryStream
    $Picture.Save($memory, [Drawing.Imaging.ImageFormat]::Png)
    Write-Host "@shot $Name $([Convert]::ToBase64String($memory.ToArray()))"
}

function Save-Desktop([string]$Name) {
    try {
        $size = [Windows.Forms.Screen]::PrimaryScreen.Bounds
        $picture = New-Object Drawing.Bitmap $size.Width, $size.Height
        [Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
        Write-Picture $picture $Name
    } catch { Write-Host "No picture of the desktop: $_" }
}

function Save-Phone([string]$Name) {
    try {
        $service = Get-WmiObject -Namespace root\virtualization\v2 Msvm_VirtualSystemManagementService
        foreach ($vm in Get-VM) {
            $system = Get-WmiObject -Namespace root\virtualization\v2 Msvm_ComputerSystem -Filter "Name='$($vm.Id)'"
            $settings = $system.GetRelated('Msvm_VirtualSystemSettingData') | Select-Object -First 1
            $data = $service.GetVirtualSystemThumbnailImage($settings.__PATH, 480, 800).ImageData
            if (-not $data) { Write-Host "$($vm.Name) $($vm.State): no picture"; continue }
            $picture = New-Object Drawing.Bitmap 480, 800, ([Drawing.Imaging.PixelFormat]::Format16bppRgb565)
            $bits = $picture.LockBits((New-Object Drawing.Rectangle 0, 0, 480, 800), 'WriteOnly', $picture.PixelFormat)
            [Runtime.InteropServices.Marshal]::Copy([byte[]]$data, 0, $bits.Scan0, $data.Length)
            $picture.UnlockBits($bits)
            Write-Picture $picture $Name
        }
    } catch { Write-Host "No picture of the phone: $_" }
}

Write-Host "Session $((Get-Process -Id $PID).SessionId)"
Get-ChildItem "$pf\Microsoft XDE" -Recurse -Filter *.exe | ForEach-Object { Write-Host $_.FullName }
Get-ChildItem "$pf\Microsoft SDKs\Windows Phone\v8.1\Emulation" -Recurse -File | ForEach-Object { Write-Host "$($_.Length) $($_.FullName)" }
Get-ChildItem $tools -Recurse -Filter *.exe | ForEach-Object { Write-Host $_.FullName }
Get-Service vmms | ForEach-Object { Write-Host "vmms $($_.Status)" }
Invoke-Limited $deploy '/EnumerateDevices' 60
Add-Type -Namespace Native -Name Mouse -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
'@
# Positions on the desktop of the build machine, where the emulator window always opens at the same place.
function Touch-Phone([int]$X, [int]$Y) {
    [Native.Mouse]::SetCursorPos($X, $Y) | Out-Null
    Start-Sleep -Milliseconds 300
    [Native.Mouse]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 120
    [Native.Mouse]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
}

foreach ($app in $Apps) {
    $name = $app.Split('=')[0]
    Invoke-Limited $deploy "/installlaunch `"$($app.Split('=')[1])`" /targetdevice:1" 300
    Start-Sleep 50
    Save-Desktop "$name-start"
    Touch-Phone 412 290 # Gemini
    Start-Sleep 5
    Save-Desktop "$name-gemini"
    Touch-Phone 391 637 # Back key
    Start-Sleep 3
    Touch-Phone 500 212 # search field
    Start-Sleep 6
    Save-Desktop "$name-search"
    foreach ($key in 520, 460, 520, 460) { Touch-Phone $key 480; Start-Sleep 1 } # letters of the upper row
    Start-Sleep 6
    Save-Desktop "$name-typed"
    Touch-Phone 640 592 # Enter
    Start-Sleep 30
    Save-Desktop "$name-results"
    Touch-Phone 500 124 # address bar
    Start-Sleep 4
    foreach ($key in 520, 460, 520, 460) { Touch-Phone $key 480; Start-Sleep 1 }
    Touch-Phone 640 592
    Start-Sleep 30
    Save-Desktop "$name-address"
    Touch-Phone 373 124 # home
    Start-Sleep 3
    Touch-Phone 600 386 # Wikipedia
    Start-Sleep 40
    Save-Desktop "$name-wikipedia"
    Touch-Phone 373 124 # home
    Start-Sleep 3
    Touch-Phone 412 445 # Tagesschau
    Start-Sleep 40
    Save-Desktop "$name-tagesschau"
    Touch-Phone 638 124 # menu
    Start-Sleep 4
    Save-Desktop "$name-menu"
}
