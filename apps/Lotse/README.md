# Lotse

Ein Browser für Windows Phone 8.1. Er zeigt Seiten mit der eingebauten Internet-Explorer-11-Engine an, übernimmt aber alles drumherum selbst, damit heutige Seiten darin laufen:

| Teil | Aufgabe |
| --- | --- |
| `Core/Tls.cs`, `Http.cs` | Eigenes TLS 1.2 mit aktuellen Mozilla-Zertifikaten, HTTP, Cookies, Zwischenspeicher |
| `Core/AdBlock.cs` | Filterlisten im EasyList-Format |
| `Core/Html.cs`, `Page.cs`, `Css.cs` | Schreiben Seiten um: CSS-Variablen, Grid, verschachtelte Regeln und mehr |
| `Core/Script*.cs` | Übersetzt heutiges JavaScript nach ES5, rund 40-mal schneller als TypeScript in der alten Engine |
| `Core/WebP.cs`, `Woff2.cs` | Wandeln heutige Bilder und Schriften in solche um, die die Engine kennt |
| `Web/language.js` | Ersatz für `Proxy`, neue reguläre Ausdrücke und Selektoren |
| `Web/shim.js` | Ergänzt fehlende Browserfunktionen wie `fetch`, Module und `history` |
| `Core/Engine.cs` | Beantwortet jede Anfrage der Seite. Die Engine geht nie selbst ins Netz, außer in der Darstellung „Original“ |
| `Core/Chat.cs`, `App/ChatView.cs` | KI-Chat mit Gemini über dessen API, dazu Aufträge an Claude Code |
| `App/SearchView.cs`, `Core/Suggest.cs`, `Core/Answer.cs` | Das Suchfeld der Suchtaste mit Vorschlägen und KI-Antworten |
| `App/` | Die eigentliche App: Tabs, Menü, Downloads, Dateien, Diagnose |
| `Core/Search.cs` | Suchmaschinen, Ausweg bei einer Bot-Prüfung von Google und Start über die Suchtaste (`lotse:suche?q=…`) |
| `Assets/lite.txt` | Seiten mit leichter Ausgabe. Eine Zeile ergänzt eine weitere Seite |

## KI-Chat

Die Webseiten der KI-Anbieter prüfen, ob der Browser aktuell ist. claude.ai lässt die alte Engine deshalb nicht hinein. Der eingebaute Chat nutzt stattdessen die API von Gemini. Den Schlüssel dafür gibt es kostenlos mit einer Tagesgrenze, Google darf die Texte dann zum Verbessern seiner Produkte nutzen. Der Schlüssel liegt im Tresor des Handys. Andere Anbieter sind nicht eingebaut, weil ihre API Geld kostet.

„Auftrag an Claude“ startet eine geplante Aufgabe von Claude Code über ihren [API-Auslöser](https://code.claude.com/docs/en/routines). Ihr gespeicherter Auftrag muss sagen, dass sie die Anweisung im Block `routine-fire-payload` ausführen soll. Die Funktion ist bei Anthropic noch eine Vorschau.

## Suche

Die Suchtaste (siehe [Suchtaste](../Suchtaste/README.md)) und die Startseite öffnen ein eigenes Suchfeld. Enter führt zur eingestellten Suchmaschine, ab Werk DuckDuckGo, weil Google auf dem Lumia keine Treffer zeigte. Vorschläge kommen beim Tippen von DuckDuckGo, ersatzweise von Google, der getippte Text geht also schon vorher dorthin.

„KI-Antwort“ fragt Gemini mit Google-Suche über dieselbe API wie der Chat und braucht dessen Schlüssel. Googles eigener KI-Modus setzt einen heutigen Browser voraus. Welche Modelle ohne Abrechnung suchen dürfen, ändert Google immer wieder. Lotse probiert deshalb mehrere und antwortet sonst ohne Websuche, mit einem Hinweis darunter. Quellen und Googles Suchlinks unter der Antwort verlangen Googles Bedingungen.

## Grenzen

- Wikipedia und DuckDuckGo bekommen den echten Namen „Lotse“ genannt. Wer sich dort als Chrome ausgibt, gilt als Bot.
- Seiten hinter einer Bot-Prüfung wie der von Cloudflare gehen oft nicht.
- `Proxy` ist nur nachgebildet: Neue Eigenschaften bemerkt er erst beim nächsten Zugriff.
- Shadow DOM fehlt, Seiten aus Webkomponenten bleiben deshalb teilweise ohne Gestaltung.
- AVIF-Bilder, WebAssembly und kopiergeschützte Videos gehen nicht.
- Das erste Öffnen großer Seiten dauert, weil ihre Skripte erst übersetzt werden. Danach liegen sie im Zwischenspeicher.
- Nicht fürs Online-Banking. Die Engine des Handys bekommt keine Sicherheitsupdates mehr.

## Testen

`.github/workflows/lotse-test.yml` prüft den Kern einzeln und zusammen mit der IE11-Engine von Windows, dazu echte Seiten aus `Tests/Trident/sites.txt` mit Bildschirmfotos. Die App selbst kann nur auf dem Handy laufen; dort hilft Menü > Diagnose.

## Fremde Bestandteile

BouncyCastle (MIT), WebP-Decoder nach golang.org/x/image (BSD), core-js (MIT), Readability (Apache 2.0), custom-elements (BSD), intersection-observer (W3C), resize-observer-polyfill (MIT), web-streams-polyfill (MIT), tslib (0BSD), Wörterliste von Brotli (MIT). Filterlisten: [EasyList, EasyList Germany, EasyPrivacy](https://easylist.to/) und Fanboy's Cookiemonster (GPLv3 oder CC BY-SA 3.0). Zertifikate: Mozilla über curl.se (MPL 2.0). Der Bau lädt alles von den Herstellern, im Repo liegen nur eigener Code und die Testschrift Inter (OFL).
