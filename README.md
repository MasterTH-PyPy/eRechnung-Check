# eRechnung-Checker

Ein einfaches Windows-Werkzeug zum Prüfen elektronischer Rechnungen gegen den
offiziellen **KoSIT-Validator** (XRechnung / EN 16931).

- **Drag & Drop**: PDF (ZUGFeRD / Factur-X) oder XRechnung-XML ins Fenster ziehen.
- **Große Vorschau**: Das PDF bzw. die XML wird direkt daneben angezeigt (Zoom, Blättern,
  Drucken über den eingebetteten Edge-Viewer).
- **KoSIT-Prüfung**: Das Ergebnis (angenommen / abgelehnt) erscheint mit allen
  Fehler- und Hinweismeldungen.
- **Selbsteinrichtung**: Beim ersten Start richtet sich das Tool selbst ein – es lädt den
  Validator, die XRechnung-Konfiguration und (falls kein Java 11+ vorhanden ist) eine
  portable OpenJDK-Laufzeit automatisch herunter. Manuell über **„KoSIT herunterladen“**.
- **Lokale Quelle (für Umgebungen ohne Internet)**: Über den kleinen Button **„Lokale
  Quelle…“** unten rechts kann ein Admin eine ZIP-Datei oder einen Ordner angeben, der
  Validator, Konfiguration (und optional Java) enthält.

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

## Kundenanpassung (Branch `kunde/stadt-pfungstadt`)

Dieser Branch enthält ausschließlich kundenspezifische Erweiterungen gegenüber `main`:

- **Eigenes Fenster-/App-Icon** (Stadt-Pfungstadt-Wappen).
- **Button „Ablegen ▾“** (oben rechts): legt die aktuell geladene Datei in einen
  Unterordner eines Netzlaufwerk-Ordners ab.
  - Ohne hinterlegten Pfad zeigt der Button nur **„Pfad einstellen…“**.
  - Ist ein Pfad hinterlegt, listet der Button alle Unterordner (als aufklappbaren
    Baum) auf; ein Klick legt die Datei dort ab. Ganz unten erneut **„Pfad einstellen…“**.
  - Beim Ablegen wird ein Dateiname vorgeschlagen – die **Rechnungsnummer** aus der
    E-Rechnung (falls erkennbar), sonst der **Original-Dateiname**; er ist im Dialog
    anpassbar, die Endung bleibt erhalten.
  - Der Pfad wird in `%AppData%\ERechnungCheck\filing.json` gespeichert.

- **Button „Postfach…“** (oben rechts): automatische Postfach-Verarbeitung (siehe unten).

Technisch sind nur additive Dateien betroffen (`MainForm.Filing.cs`, `MainForm.Postfach.cs`,
`Filing/`, `Postfach/`, `app.ico`) plus Icon-/Paket-Einträge in der `.csproj` – die gemeinsamen
Dateien bleiben unverändert, damit Änderungen aus `main` konfliktarm übernommen werden können.

### Postfach-Verarbeitung (`Postfach/`)

Postfach anbinden und Rechnungen automatisch verarbeiten.

- **Protokolle:** IMAP, POP3, **Exchange (EWS, On-Prem)** und **Microsoft 365 (Graph)**.
  Jedes Backend wird auf MIME normalisiert, sodass die vorhandene Rechnungserkennung und
  KoSIT-Prüfung greifen. Zugangsdaten liegen **DPAPI-verschlüsselt** im Benutzerprofil.
- **Zwei Schritte:** **„Abrufen"** holt die neuen Mails und listet nur die mit PDF/XML-Anhang.
  KoSIT-prüfbare (ZUGFeRD/XRechnung erkannt) sind **markiert/aktiv**, alle anderen **inaktiv**
  (Haken gesperrt). **„Verarbeiten"** prüft nur die **markierten** Mails per KoSIT, legt **valide ab**
  (Dateiname = Rechnungsnummer), markiert **nicht valide rot** (Server-Flag + rote Zeile) für die
  manuelle Sachbearbeitung.
- **Verarbeitet-Markierung:** eine lokale **SQLite-DB** (`tracking.db`) ist die protokoll­übergreifende
  Wahrheitsquelle (Schlüssel = Message-ID), zusätzlich serverseitige Kategorie/Keyword bei
  IMAP/EWS/Graph. **POP3 kennt keine Server-Flags** – dort nur DB.
- **Verschieben:** erledigte Mails (KoSIT ok **und** abgelegt) werden – sofern gewählt – in einen
  Postfach-Ordner verschoben. Der Zielordner ist ein **Dropdown im Batch-Bereich** (beim Abruf aus
  dem Postfach befüllt, wird bei Bedarf angelegt). Fehlerhafte bleiben rot im Posteingang.
  **POP3** kann nicht verschieben.
- **Kein ZUGFeRD/XRechnung:** Vorlagen-Mail an den **Lieferanten** (editierbar, Platzhalter) mit der
  Bitte um den Nachweis. Die DB (Reiter **Lieferanten**) merkt sich je Lieferant: **informiert**,
  **Rückmeldung erhalten** und ob der **Empfang einfacher Rechnungen akzeptiert** wird
  (Standardfrist **01.01.2028**).

**Ablageorte (netzlaufwerktauglich):** Die Branch-Daten liegen in `Data\` **neben der EXE**
(Fallback `%AppData%\ERechnungCheck\`, wenn das Programmverzeichnis nicht schreibbar ist):
`mailaccount.json` (Secrets DPAPI-verschlüsselt), `tracking.db`, `notification-template.json`,
`filing.json`, `postfach-settings.json` (Fenstergröße, Frist). **KoSIT-Validator, Java-Laufzeit
und WebView2-Cache bleiben bewusst lokal** unter `%AppData%\ERechnungCheck\`, damit Java nicht
viele kleine Dateien übers Netz lädt.

Die **Standard-Frist** (Empfang einfacher Rechnungen akzeptiert bis, Default 01.01.2028) ist im
Reiter **Lieferanten** einstellbar.

Hinweis: Die Account-Secrets sind mit **DPAPI (Benutzerkontext)** verschlüsselt – auf einem
geteilten Netzlaufwerk kann sie nur der Windows-Benutzer entschlüsseln, der sie gespeichert hat.

**Pakete (nur dieser Branch):** MailKit, Microsoft.Data.Sqlite, Azure.Identity,
Microsoft.Exchange.WebServices.NETStandard (DPAPI/CodePages kommen aus dem Framework).

## Lizenz / Autor

© Rudolf Kasper
