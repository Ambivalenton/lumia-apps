# Suchtaste

Legt die Suchtaste des Lumia auf [Lotse](../Lotse/README.md) und stellt auf Wunsch den alten Zustand wieder her. Der erste Versuch auf einem Lumia 1020 blieb ohne Wirkung, und das Handy hing danach einmal beim Start. Ob das zusammenhängt, ist offen. Bitte nicht benutzen, bis die Umstellung im Emulator geprüft ist.

## Benutzen

1. Lotse installieren und einmal starten.
2. Suchtaste installieren (`-App Suchtaste`) und öffnen. Beim Öffnen prüft die App nur, ob sie die nötigen Rechte hat. Sie ändert dabei nichts. Dafür braucht das Handy Root Access aus WPinternals oder einen Interop Unlock.
3. „Auf Lotse umstellen“ tippen und das Handy neu starten.
4. „Zurücksetzen“ stellt die gesicherten Werte wieder her. Vor dem Deinstallieren der App zurücksetzen. Die Sicherung liegt in der Registry, eine neu installierte App findet sie also wieder.

## Wie es funktioniert

Die Taste startet fest Microsofts Bing-App. In Regionen ohne Bing reicht diese an einen anderen Suchanbieter weiter, und der darf eine App sein. Die Suchtaste-App nutzt das so:

- Sie kopiert die Länderdateien der eigenen Region in den Unterordner `Suchtaste` des Ordners, in dem Windows sie ohnehin ablegt, und schaltet darin `SearchEnabled` aus. Systemdateien bleiben unverändert.
- `HKLM\SYSTEM\SearchMaps\Configuration`: `BingConfigurationStorageFolder` zeigt auf diesen Ordner, `IfConfigurationStorageBaseBuilt` ist 1. Windows beachtet den Ordner nur, wenn `DefaultConfigurationVersion` zu seiner eigenen Version passt, und liest nach einem Update von Bing den Unterordner mit dem Namen aus `UpdateVersion`. Beide Werte liest die App nur.
- `HKCU\Software\Microsoft\Internet Explorer\SearchProviders`: `DefaultProvider` ist `Lotse`, und der Unterschlüssel `Lotse` enthält die Startadresse und die Sicherung.

Lotse öffnet dann sein Suchfeld. Der Start läuft über `app://<Produkt-ID>/App?aktion=suche&q=...`. Ob das Handy den Seitennamen `App` oder `_default` erwartet, zeigt erst der Test am Gerät. Deshalb gibt es den Knopf „Andere Startform“.

`Test/Test.cs` läuft bei jedem Build auf dem Windows-Rechner von GitHub gegen echte Registry und Dateien: umstellen, zurücksetzen, abgebrochenes Umstellen und fehlende Rechte.
