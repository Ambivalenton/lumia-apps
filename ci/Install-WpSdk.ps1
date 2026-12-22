# Installs MSBuild 14 and the Windows Phone 8.1 SDK from the packages
# collected by Get-WpSdk.ps1, without the rest of Visual Studio 2015.
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'
$pf = ${env:ProgramFiles(x86)}

function Invoke-Msi([string]$Mode, [string]$Package, [string[]]$Properties) {
    $log = Join-Path $env:RUNNER_TEMP "msi-$([IO.Path]::GetFileNameWithoutExtension($Package)).log"
    $arguments = @($Mode, "`"$Package`"", '/qn', '/norestart', '/l*v', "`"$log`"") + $Properties
    $process = Start-Process msiexec.exe -ArgumentList $arguments -Wait -PassThru
    # 3010 means "done, restart recommended".
    if ($process.ExitCode -notin 0, 3010) { throw "$Package failed with $($process.ExitCode), see $log" }
    Write-Host "Done: $(Split-Path $Package -Leaf)"
}

$installers = @(
    'BuildTools_MSBuild_x86\BuildTools_MSBuild.msi'
    'BuildTools_MSBuildResMsi_x86\BuildTools_MSBuildResMsi.msi'
    'CoreCon\MobileTools_WPSDKCore_net.msi'
    'WindowsPhone81SDK\WindowsPhoneSdk-Desktop.msi'
    'WindowsPhone81SDK\WindowsPhoneSdk-ARM.msi'
    'WindowsPhone81SDK\WindowsPhoneSdk-x86.msi'
    'MobileTools\AddInCore\MobileTools_AddIncore.msi'
    'PhoneAddon\SharedCore\phoneaddon_sharedcore.msi'
)
foreach ($installer in $installers) {
    # Some packages refuse to run outside Visual Studio setup unless VSEXTUI is set.
    Invoke-Msi '/i' (Join-Path $Source $installer) 'VSEXTUI=1'
}

# Only the app packaging targets are needed from the Visual Studio core package.
$core = Join-Path $env:RUNNER_TEMP 'vs-core'
Invoke-Msi '/a' (Join-Path $Source 'communitycore\Setup\vs_communitycore.msi') "TARGETDIR=`"$core`""
$appx = Get-ChildItem $core -Recurse -Directory -Filter AppxPackage | Select-Object -First 1
if (-not $appx) { throw 'App packaging targets not found in the Visual Studio core package' }
$target = "$pf\MSBuild\Microsoft\VisualStudio\v14.0\AppxPackage"
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "$($appx.FullName)\*" $target -Recurse -Force

$required = @(
    "$pf\MSBuild\14.0\Bin\MSBuild.exe"
    "$pf\MSBuild\Microsoft\WindowsPhone\v8.1\Microsoft.WindowsPhone.CSharp.targets"
    "$pf\Reference Assemblies\Microsoft\Framework\WindowsPhone\v8.1"
    "$target\Microsoft.AppxPackage.Targets"
)
$missing = @($required | Where-Object { -not (Test-Path $_) })
if ($missing.Count -gt 0) { throw "Installation incomplete, missing:`n$($missing -join "`n")" }
