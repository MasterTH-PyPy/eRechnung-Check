# eRechnung-Checker

Ein einfaches Windows-Werkzeug zum Prüfen elektronischer Rechnungen gegen den
offiziellen **KoSIT-Validator** (XRechnung / EN 16931).

- **Drag & Drop**: PDF (ZUGFeRD / Factur-X) oder XRechnung-XML ins Fenster ziehen.
- **Große Vorschau**: Das PDF bzw. die XML wird direkt daneben angezeigt (Zoom, Blättern,
  Drucken über den eingebetteten Edge-Viewer).
- **KoSIT-Prüfung**: Das Ergebnis (angenommen / abgelehnt) erscheint mit allen
  Fehler- und Hinweismeldungen.
- **„KoSIT herunterladen“**: Lädt den Validator und – falls nötig – eine portable
  Java-Laufzeit sowie die XRechnung-Konfiguration automatisch herunter. Einmalig nötig.

Bei einer PDF wird stets das **tatsächlich eingebettete Original-XML** geprüft (es wird
nichts neu erzeugt), damit das Ergebnis dem entspricht, was der Empfänger erhält.

## Aufbau

| Projekt                 | Zweck                                                                 |
|-------------------------|-----------------------------------------------------------------------|
| `ERechnungCheck.Core`   | Prüf-Kern: KoSIT-Aufruf, Download/Einrichtung, XML-Extraktion aus PDF |
| `ERechnungCheck.Gui`    | WinForms-Oberfläche: Drag & Drop, Vorschau, Ergebnisanzeige           |

Der Core ist bewusst **ohne NuGet-Abhängigkeiten**: Die Validierung läuft über den
KoSIT-Validator (Java, externer Prozess), die XML-Extraktion aus dem PDF direkt über
die .NET-Standardbibliothek.

## Voraussetzungen

- Windows, .NET 10 SDK (Build) bzw. Runtime (Ausführung)
- **WebView2 Runtime** (meist über Microsoft Edge bereits vorhanden) – für die Vorschau
- Java wird bei Bedarf vom Button „KoSIT herunterladen“ als portable OpenJDK-JRE mitgeladen

## Bauen & Starten

```
dotnet build ERechnungCheck.sln -c Release
dotnet run --project src/ERechnungCheck.Gui
```

Oder die Solution in Visual Studio öffnen und `ERechnungCheck.Gui` starten.

## Bedienung

1. Einmalig **„KoSIT herunterladen“** klicken und den Download abwarten.
2. Eine PDF oder XML ins Fenster ziehen (oder **„Datei öffnen…“**).
3. Das Ergebnis erscheint links, die Vorschau rechts. Mit **„Prüfen“** erneut prüfen.

Konfiguration und heruntergeladene Werkzeuge liegen unter
`%AppData%\ERechnungCheck\`.

## Lizenz / Autor

© Rudolf Kasper
