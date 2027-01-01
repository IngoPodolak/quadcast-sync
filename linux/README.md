# QuadCastSync für Linux

Linux-Version von QuadCastSync für das **HyperX QuadCast 2 S** – getestet für Zorin OS / Ubuntu 24.04 (GNOME),
läuft auf jedem Linux-Desktop mit PipeWire oder PulseAudio.

## Installation

1. `quadcast-sync_<version>_all.deb` aus dem neuesten Release herunterladen.
2. Doppelklick → „Installieren“ (oder `sudo apt install ./quadcast-sync_<version>_all.deb`).
3. Mikrofon einmal ab- und wieder anstecken (damit die Zugriffsregel greift).
4. „QuadCastSync“ aus dem Anwendungsmenü starten. Ab dann startet es bei jeder Anmeldung von selbst.

Unter GNOME braucht das Tray-Symbol die Erweiterung „AppIndicator“ (bei Zorin und Ubuntu vorinstalliert).

Unter RAIDPool OS sitzt QuadCastSync als eigenes Mikrofon-Symbol im Statusfeld neben der Uhr: Klick öffnet die Einstellungen,
Rechtsklick das Menü.

## Bedienung

- **Klick auf das Mikrofon-Symbol** in der Leiste: Menü mit **Schnellmenü** und **Einstellungen**
  (Mittelklick öffnet direkt das Schnellmenü).
- Einstellungen und Effekte wie unter Windows: Farben, Helligkeit, Effekte & Ereignisse, Lautstärke-Anzeige,
  Anrufe & Stummschaltung, Energie & Start, Gerät & Protokoll.
- Einstellungen: `~/.config/quadcast-sync/QuadCastSync.ini` (gleiches Format wie unter Windows),
  Protokoll: `~/.local/state/quadcast-sync/QuadCastSync.log`.

## Befehle von außen

```
quadcast-sync settings          Einstellungen öffnen
quadcast-sync menu              Schnellmenü öffnen
quadcast-sync event claude      Ereignis-Regel auslösen
quadcast-sync effect breathe FF8800 000000 5 10
quadcast-sync avatar on | off   Gespräch mit dem Avatar
quadcast-sync stop              laufenden Effekt beenden
```

## Unterschiede zu Windows

- Teams-Mikrofon mitschalten gibt es unter Linux nicht (Teams läuft dort im Browser bzw. als Web-App);
  „Im Teams-Meeting“ wird daran erkannt, dass Teams gerade aufnimmt.
- Benachrichtigungen werden direkt über das System erkannt (zuverlässiger als unter Windows).
- Das aktive Fenster (für „einfarbig, solange geöffnet“) wird unter X11 erkannt; unter Wayland nur bei
  Programmen, die über XWayland laufen.
