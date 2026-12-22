# Builds every app under apps/ and collects the .xap files in dist/.
param([int]$BuildNumber = 0)
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
# The phone targets reject 64-bit MSBuild; this is the 32-bit one.
$msbuild = "${env:ProgramFiles(x86)}\MSBuild\14.0\Bin\MSBuild.exe"

# The phone SDK does not ship the packaging tools, so use those of the Windows 10 SDK.
$tools = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x86\makepri.exe" |
    Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty DirectoryName
if (-not $tools) { throw 'Windows 10 SDK not found' }

foreach ($project in Get-ChildItem "$root\apps\*\*.csproj") {
    $dir = $project.DirectoryName
    $name = $project.BaseName

    # Both manifests carry the version; the phone only updates to a higher one.
    foreach ($file in "$dir\Properties\WMAppManifest.xml", "$dir\Package.appxmanifest") {
        [xml]$xml = Get-Content $file -Encoding UTF8
        $node = if ($xml.Package) { $xml.Package.Identity } else { $xml.Deployment.App }
        $parts = $node.Version.Split('.')
        $node.SetAttribute('Version', "$($parts[0]).$($parts[1]).$BuildNumber.0")
        $xml.Save($file)
    }

    & $msbuild $project.FullName /t:Rebuild /p:Configuration=Release /p:Platform=ARM `
        "/p:MakePriExeFullPath=$tools\makepri.exe" "/p:MakeAppxExeFullPath=$tools\makeappx.exe" `
        "/p:SignAppxPackageExeFullPath=$tools\signtool.exe" /v:minimal /nologo
    if ($LASTEXITCODE -ne 0) { throw "Build of $name failed" }

    $xap = @(Get-ChildItem "$dir\Bin\ARM\Release\*.xap")
    if ($xap.Count -ne 1) { throw "Expected one .xap for $name, found $($xap.Count)" }
    Copy-Item $xap[0].FullName "$dist\$name.xap"
    Write-Host "Built $name.xap ($($xap[0].Length) bytes)"
}
