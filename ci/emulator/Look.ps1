$pf = ${env:ProgramFiles(x86)}
Get-ChildItem $pf -Recurse -Include *.vhd, *.vhdx, XDE*.exe, AppDeployCmd.exe, ISETool.exe -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Length) $($_.FullName)" }
"Session: $((Get-Process -Id $PID).SessionId), interactive: $([Environment]::UserInteractive)"
Get-ChildItem "$pf\Microsoft XDE" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 60 | ForEach-Object FullName
$deploy = "$pf\Microsoft SDKs\Windows Phone\v8.1\Tools\AppDeploy\AppDeployCmd.exe"
& $deploy /EnumerateDevices
Get-ChildItem "$pf\Microsoft SDKs\Windows Phone\v8.1" -Recurse -Depth 3 -Directory | ForEach-Object FullName
