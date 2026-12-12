# Firmware-Seite in der GUI (Auto-Suche + Flashen) – Design

## Absicht
Ein Linux-Tool für alle 8BitDo-Geräte des Nutzers, ohne Windows-Software. Firmware-Updates sollen in der
Oberfläche gefunden und eingespielt werden können, für Pro 3 und Ultimate Bluetooth.

## Ziele
- Neue Seite „Firmware“ mit je einer Karte: Pro 3 (Pad), Pro-3-Receiver, Ultimate (Controller), Ultimate-Dock.
- Pro Karte: installierte Version (wenn lesbar), neueste Server-Version mit Datum und Neuerungen.
- Automatische Suche beim Start, höchstens einmal pro Tag (Zeitstempel in den App-Einstellungen), plus „Jetzt suchen“.
- Hinweis-Punkt in der Seitenleiste, wenn für ein erkanntes/bekanntes Gerät eine neuere Version vorliegt.
- „Aktualisieren“ mit Schritt-Anleitung, Sicherheitsabfrage, Fortschritt, Ergebnis.
  - Pro 3: App-Modus-Flash wie `fw flash` (Pad per Kabel, Receiver angesteckt, Backup der Config vorher).
  - Ultimate: Bootloader-Flash wie `fw ultimate` (Anleitung L1+R1+Start, Tool wartet bis 2 min auf 2dc8:3208,
    prüft Boot-PID 0x6007).

## Nicht-Ziele
- Pro-3-Receiver- und Ultimate-Dock-Flash (nur Anzeige; Protokoll nicht am Gerät erprobt).
- Beta-Firmware, Downgrades über die GUI (CLI kann das weiter).
- Ultimate-Konfiguration (eigene Vorprüfung danach).

## Anti-Ziele
- Kein Flash ohne ausdrückliche Bestätigung; kein automatisches Flashen.
- Kein gleichzeitiger Gerätezugriff: Live-Test/Polling pausieren während des Flashens.
- Nichts aus 8BitDo-Software/Firmware ins Repo; Downloads nur in `~/.local/share/8bitdo-linux/firmware/`.

## Randbedingungen
- Versionen: Pro 3 Pad über `ReadVersion` (Config-Kanal); Receiver/Dock über Versionsabfrage; Ultimate-Controller
  im Normalbetrieb nicht lesbar → „unbekannt (im Bootloader lesbar)“.
- Server-Abfrage `FirmwareServer.ListAsync`, Download prüft den Dateiaufbau.
- Flash-Logik bleibt in `EightBitDo.Firmware` (Pro3Flasher, UltimateBootFlasher); CLI und GUI nutzen sie gemeinsam.

## Ansätze
1. **Eigene Seite + gemeinsamer Firmware-Dienst (gewählt):** Logik aus der CLI in eine wiederverwendbare Klasse
   (`FirmwareService`) ziehen, GUI-Seite und CLI rufen sie. Sauber, testbar.
2. GUI ruft die CLI als Prozess auf: schnell, aber Fortschritt/Fehler nur über Textparsing.
3. Nur Hinweis in der GUI, Flashen weiter per CLI: zu wenig für den Wunsch „im Tool flashen“.

## Dem Bauenden überlassen
Kartenlayout im Stil der bestehenden Seiten, Texte, genaue Fehlermeldungen.
