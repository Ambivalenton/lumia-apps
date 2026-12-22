# Loads the filter lists and trusted certificates that ship with the Lotse browser.
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Destination | Out-Null
$files = @{
    'filter-easylist.txt'    = 'https://easylist.to/easylist/easylist.txt'
    'filter-german.txt'      = 'https://easylist.to/easylistgermany/easylistgermany.txt'
    'filter-privacy.txt'     = 'https://easylist.to/easylist/easyprivacy.txt'
    'filter-cookies.txt'     = 'https://secure.fanboy.co.nz/fanboy-cookiemonster.txt'
    'roots.pem'              = 'https://curl.se/ca/cacert.pem'
}
foreach ($name in $files.Keys) {
    curl.exe --fail --location --silent --show-error --retry 4 --output (Join-Path $Destination $name) $files[$name]
    if ($LASTEXITCODE -ne 0) { throw "Download failed: $($files[$name])" }
}
Get-ChildItem $Destination | ForEach-Object { Write-Host "$($_.Name) $($_.Length)" }
