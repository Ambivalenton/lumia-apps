# lumia-apps

Apps für das Lumia 1020 mit Windows Phone 8.1. Jeder Push auf `main` baut alle Apps unter `apps/` und legt die `.xap`-Dateien als Release ab.

## Aufs Handy bringen

Das Handy muss entsperrt sein und Sideloading erlauben (WPinternals Root Access oder Interop Unlock).

Vom PC: `WindowsPhoneSdk-Desktop.msi` installieren (liegt in Microsofts Visual-Studio-2015-ISO unter `packages\WindowsPhone81SDK`), Handy per USB anschließen und den Bildschirm entsperrt lassen:

    "C:\Program Files (x86)\Microsoft SDKs\Windows Phone\v8.1\Tools\AppDeploy\AppDeployCmd.exe" /installlaunch HalloLumia.xap /targetdevice:de

Direkt am Handy: [CMD Injector (WP8)](https://github.com/fadilfadz01/CMD.Injector_WP8) einmal vom PC aus installieren. Dessen Seite „PacMan“ installiert danach `.xap`-Dateien, die auf dem Handy liegen.

## Aufbau

- `ci/Get-WpSdk.ps1` lädt das SDK bei Microsoft, danach kommt es aus dem Cache.
- `ci/Install-WpSdk.ps1` installiert daraus MSBuild 14 und das Windows-Phone-8.1-SDK.
- `ci/Build-Apps.ps1` setzt die Versionsnummer und baut die Pakete.
