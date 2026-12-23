param([Parameter(Mandatory)][string]$Packages)
foreach ($msi in 'CoreCon\MobileTools_WPSDKCore_net.msi', 'CoreCon\MobileTools_WPImages.msi', 'WindowsPhone81SDK\WindowsPhoneSdk-Desktop.msi', 'WindowsPhone81SDK\WindowsPhoneSdk-Desktop-x64.msi',
    'MobileTools\wpsdkcore\wpsdk_en.msi', 'MobileTools\XdeHost\MobileTools_XDEHost.msi', 'WindowsPhone81VHD\WindowsPhoneSDK-VHD.msi', 'MobileTools\xdeconfigurator\mobiletools_xdeconfig81.msi', 'MobileTools\xdeconfigurator\Mobiletools_Finalizer81.msi') {
    $log = "$env:RUNNER_TEMP\$(Split-Path $msi -Leaf).log"
    $process = Start-Process msiexec.exe -Wait -PassThru -ArgumentList '/i', "`"$Packages\$msi`"", '/qn', '/norestart', '/l*v', "`"$log`"", 'VSEXTUI=1'
    Write-Host "$msi -> $($process.ExitCode)"
    if ($process.ExitCode -notin 0, 3010) { Select-String -Path $log -Pattern 'Return value 3' -Context 12, 0 | ForEach-Object { $_.Context.PreContext } | Select-Object -Last 12 }
}
