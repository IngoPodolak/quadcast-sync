# QuadCastSync

Kleines Windows-Tray-Programm für das **HyperX QuadCast 2 S**:

- **Mute-Sync:** Tap-to-Mute am Mikrofon schaltet Windows und das Teams-Mikrofon (inkl. Anruf-Symbol in der Taskleiste) mit – und umgekehrt.
- **Lichtsteuerung** (ersetzt NGENUITY):
  - rot = normal
  - aus = Mikrofon stumm
  - weiß = Lautsprecher stumm
  - Balken von unten nach oben bei Änderung der Lautsprecher-Lautstärke (Farbe im Tray wählbar)
  - bunt blinkend bei eingehendem Anruf (Teams, WhatsApp)
  - aus bei gesperrtem PC, Bildschirm aus, Energiesparen und Herunterfahren

## Installation

1. Unter **Releases** die neueste `QuadCastSync-Setup-x.y.z.exe` herunterladen und ausführen (keine Admin-Rechte nötig).
2. HyperX NGENUITY beenden und dessen Autostart abschalten – beide Programme würden sich beim Licht stören.

Windows SmartScreen fragt bei unsignierten Programmen nach: „Weitere Informationen“ → „Trotzdem ausführen“.

## Bedienung

- **Linksklick** auf das Mikrofon-Symbol neben der Uhr öffnet die **Einstellungen** (großes Fenster mit Live-Vorschau des Mikrofons): Farben, Helligkeit, Lautstärke-Anzeige, Teams & Anrufe, Energie & Autostart, Gerät & Protokoll. Änderungen wirken sofort und werden gespeichert.
- **Rechtsklick** öffnet das **Schnellmenü**: Mikrofon stumm/an, Teams-Sync, Anruf-Effekt, Aus bei Sperre, Autostart, Protokoll, Helligkeit, Farbe sowie Neu verbinden und Beenden.

## Effekte & Ereignisse

Jedem Zustand (Normal, Mikrofon stumm, Lautsprecher stumm, Anruf, Teams-Meeting, Mikrofon in Benutzung) und jedem Ereignis kann eine feste Farbe oder ein Effekt zugeordnet werden – mit zwei Farben und Geschwindigkeit:
Blinken, Atmen, Farbwechsel, Herzschlag, Blitz, Welle, Lauflicht, Füllen, Funkeln, Blaulicht, Feuer, Regenbogen, Regenbogen-Welle, Regenbogen blinkend.

**Ereignisse** werden erkannt, wenn ein Programm in der Taskleiste blinkt oder eine Windows-Benachrichtigung zeigt. Vorbelegt: Claude, Teams-Nachricht, WhatsApp, Outlook (aus) und zwei eigene Regeln. Der Effekt läuft eine einstellbare Zeit oder bis das Programm geöffnet wird.

**Gespräch mit dem Avatar:** Die Avatar-App meldet ein laufendes Gespräch mit `QuadCastSync.exe avatar on` bzw. `avatar off`; das Mikro leuchtet dann in der Farbe des Zustands „Gespräch mit Avatar“ (Standard blau).

**Von außen auslösen** (z. B. aus Skripten oder Hooks):

```
QuadCastSync.exe event claude
QuadCastSync.exe effect breathe FF8800 000000 5 10   (Effekt, Farbe 1, Farbe 2, Geschwindigkeit 1-10, Sekunden)
QuadCastSync.exe stop
```

Wichtige Ereignisse (Lücken beim Senden, Fehler, Neuverbindungen) werden immer in `QuadCastSync.log` im Programmordner protokolliert (mit `!` markiert). Für ein ausführliches Protokoll in den Einstellungen `Log=1` setzen.

Bekommt das Mikrofon zu lange keinen Lichtbefehl, zeigt es kurz seine bunte Standard-Animation. Die aktuelle Farbe wird deshalb alle `KeepAliveMs` (Standard 300 ms) erneut gesendet.

## Neue Version veröffentlichen

Versionsnummer in der Datei `VERSION` erhöhen und auf `main` pushen – GitHub Actions baut Programm und Installer und legt das Release `vX.Y.Z` an (bzw. aktualisiert es, wenn die Version gleich geblieben ist).

## Hinweise

- Das Lichtprotokoll des QuadCast 2 S stammt aus dem OpenRGB-Projekt (HyperXMicrophoneV2Controller).
- Teams wird über die Windows-Bedienungshilfen gesteuert (Mikrofon-Knopf im Meeting-Fenster), da Microsoft die Drittanbieter-API für Meeting-Steuerung 2026 abgeschaltet hat.

## Linux (Zorin OS, Ubuntu, …)

Für Linux gibt es eine eigene Version mit derselben Oberfläche und denselben Einstellungen: Im Release liegt neben dem Windows-Installer `quadcast-sync_<version>_all.deb`. Details siehe [linux/README.md](linux/README.md).

