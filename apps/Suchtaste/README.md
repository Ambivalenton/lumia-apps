# Suchtaste

Legt die Suchtaste des Lumia auf [Lotse](../Lotse/README.md) und stellt auf Wunsch den alten Zustand wieder her.

## Benutzen

1. Lotse installieren und einmal starten.
2. Suchtaste installieren (`-App Suchtaste`) und öffnen. Beim Öffnen prüft die App nur, ob sie die nötigen Rechte hat. Sie ändert dabei nichts. Dafür braucht das Handy Root Access aus WPinternals oder einen Interop Unlock.
3. „Auf Lotse umstellen“ tippen und das Handy neu starten.
4. „Zurücksetzen“ stellt die gesicherten Werte wieder her. Vor dem Deinstallieren der App zurücksetzen. Die Sicherung liegt in der Registry, eine neu installierte App findet sie also wieder.

## Wie es funktioniert

Die Taste startet fest Microsofts Bing-App. In Regionen ohne Bing reicht diese an einen anderen Suchanbieter weiter, und dessen Adresse steht in der Registry. Die Suchtaste-App nutzt das so:

- Sie schaltet `SearchEnabled` in den Länderdateien der eigenen Region aus, die Windows unter `C:\Data\SharedData\BingConfiguration` ablegt. Die Originale liegen im Unterordner `Suchtaste-Original`. Die Dateien unter `C:\Windows` bleiben unverändert.
- `HKLM\SYSTEM\SearchMaps\Configuration`: `BingConfigurationStorageFolder` zeigt auf diesen Ordner, `IfConfigurationStorageBaseBuilt` ist 1. Windows beachtet den Ordner nur, wenn `DefaultConfigurationVersion` zu seiner eigenen Version passt, und liest nach einem Update von Bing zuerst den Unterordner mit dem Namen aus `UpdateVersion`. Beide Werte liest die App nur.
- Bis Version 1.0.55 lagen geänderte Kopien im Unterordner `Suchtaste`. Auf einem Lumia 1020 (8.10.12393.890) öffnete die Taste damit trotzdem Bing. Der Emulator zeigt dasselbe, wenn die Suche diese Dateien nicht lesen darf. Beim Überschreiben behalten Windows' eigene Dateien ihre Rechte.
- `HKCU\Software\Microsoft\Internet Explorer\SearchProviders`: `DefaultProvider` ist `Lotse`, und der Unterschlüssel `Lotse` enthält die Startadresse und die Sicherung.

Die Taste öffnet damit im Internet Explorer die Seite [`Web/suche.svg`](Web/suche.svg), und die startet Lotse über `lotse:suche`. Der Umweg ist nötig: Als Anbieter ließe sich zwar auch eine App eintragen (`AppUri`), aber der Start scheitert im Emulator selbst bei Microsofts Weckern, und Windows zeigt dann www.bing.com. Die Seite ist ein SVG und kommt über jsDelivr, weil GitHub selbst nur Text ausliefert und jsDelivr HTML nicht als Webseite sendet. Ohne Internet öffnet die Taste nur den Internet Explorer.

In Regionen mit Cortana (im Emulator die USA) gehört die Taste Cortana, dort wirkt die Umstellung nicht.

`Test/Test.cs` läuft bei jedem Build auf dem Windows-Rechner von GitHub gegen echte Registry und Dateien: umstellen, zurücksetzen, abgebrochenes Umstellen und fehlende Rechte.

`.github/workflows/search-key.yml` drückt die Taste im Emulator mit Windows Phone 8.1, vor und nach einem Neustart. Die Werte trägt dort `ci/emulator/Set-Switch.ps1` ein, nicht die App selbst.
