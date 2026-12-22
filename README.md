# lumia-apps

Apps für das Lumia 1020 mit Windows Phone 8.1. Jeder Push mit Änderungen an den Apps oder am Build baut alle Apps unter `apps/`. Auf `main` landen die `.xap`-Dateien danach als Release.

## Aufs Handy bringen

Das Handy muss entsperrt sein und Sideloading erlauben (WPinternals Root Access oder Interop Unlock).

Vom Windows-PC: PowerShell als Administrator öffnen und das hier einfügen. Beim ersten Mal lädt das Skript 3,9 GB von Microsoft und richtet das Übertragungsprogramm ein.

    curl.exe -L -o "$env:TEMP\Install-App.ps1" https://raw.githubusercontent.com/Ambivalenton/lumia-apps/main/pc/Install-App.ps1
    powershell -ExecutionPolicy Bypass -File "$env:TEMP\Install-App.ps1"

Direkt am Handy: [CMD Injector (WP8)](https://github.com/fadilfadz01/CMD.Injector_WP8) einmal vom PC aus installieren. Dessen Seite „PacMan“ installiert danach `.xap`-Dateien, die auf dem Handy liegen.

## Aufbau

- `ci/Get-WpSdk.ps1` lädt das SDK bei Microsoft, danach kommt es aus dem Cache.
- `ci/Install-WpSdk.ps1` installiert daraus MSBuild 14 und das Windows-Phone-8.1-SDK.
- `pc/Install-App.ps1` überträgt eine App vom PC aufs Handy.
- `ci/Build-Apps.ps1` setzt die Versionsnummer und baut die Pakete.
