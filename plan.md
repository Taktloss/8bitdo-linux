# Plan: 8BitDo Ultimate Software V2 für Linux

Ziel: eine native Linux-Version von **8BitDo Ultimate Software V2 (Windows v1.38)** mit allen Funktionen:
Tastenbelegung, Profile, Makros, Sticks, Trigger, Vibration, LEDs, Kalibrierung, Pairing, Firmware-Update usw.

Angeschlossene Testhardware: **8BitDo Pro 3 Receiver** (`2dc8:3109`, erscheint als `/dev/hidraw12`).

---

## 1. Ergebnis der Analyse

### 1.1 Aufbau der Windows-Software

| Datei | Typ | Inhalt / Rolle |
|---|---|---|
| `8BitDo Ultimate Software V2.exe` (233 MB) | .NET 6 **Single-File-Bundle** (x86, WPF) | GUI und Geschäftslogik (Namespace `AdvanceSuper`). Enthält 454 Dateien, extrahiert mit `re/tools/unbundle.py`. |
| ↳ `8BitDo Ultimate Software V2.dll` (104 MB) | Managed (C#) | Die App selbst. Groß wegen eingebetteter Bilder und Animationen. Dekompiliert nach `re/decompiled/`. |
| ↳ `DriverLibrary.dll` | Managed, **obfuskiert** | HID-Bibliothek (`XVIHIDLib`) für **Mäuse** (DPI, LOD, Polling-Rate). Für Gamepads nicht relevant. |
| ↳ `GenericHid.dll` | Managed | Wrapper um Win32 `hid.dll`/`setupapi.dll`. Wird auf Linux durch hidraw ersetzt. |
| `8BitDoAdvance.dll` (9,5 MB) | **Native C++/MFC, x86, Debug-Build** | **Das eigentliche Geräteprotokoll.** Hat 402 Exports (`readPro3`, `writePro3`, `StartConfig`, `WriteMacro`, `SendHidFeatureReport` …), die C# über 498 `DllImport`s aufruft. |
| `RTKHIDKit.dll` | Native | Realtek-SDK: BT-Pairing (`RTKBTCtrl*`) und Firmware-Update per CFU (`RTKCFU*`). |
| `dfu4.exe` | Native, Konsolenprogramm | HID-DFU-Flasher (`dfu -f fw.bin -dv VID -dp PID -bv … -bp …`). |
| `firmwareUpgradeTools.dll` (per `JLDll.cs`) | Native | JieLi-Firmware-Updater (`JL_loadUfwDataDLL`, `JL_upgradeDevice`). Der Pro 3 Receiver verwendet einen JieLi-Chip (`PID 0x3109 = IDLEJL`). |
| `data/Autoupdate.exe` | .NET | Selbst-Updater. Für Linux nicht nötig. |
| `n64nulldata.ini` | Daten | Standarddaten für N64-Geräte. |

### 1.2 Was wir dadurch wissen

- **Die Logikschicht (C#) liegt fast vollständig im Klartext vor**, mit PDB-Symbolnamen:
  - Geräteklassen je Modell unter `AdvanceSuper.Advances/*Advance.cs`. Beispiele: `Pro3Advance`, `Ultimate2_4Advance2`, `UltimateBTAdvance2`, `HitBox2Advance`, `JPAdvance`, `MouseAdvance`.
  - **Binäre Strukturdefinitionen** mit `StructLayout`, z. B. `custom_config_record_t` (2348 Byte beim Pro 3), `map_key_t_Pro3`, `trigger_params_record_t`, `rumble_params_record_t`, `sixaxis_params_record_t`, `macro_*_record_t` und die LED-Themes.
  - Gerätetabelle mit über 80 PIDs in `AdvanceSuper.Hid/VIDPID.cs` (VID `0x2DC8`).
  - Die UI-Bereiche (= Feature-Liste): `View_Mapping`, `View_Macro`, `View_Stick`, `View_Trigger`, `View_Vibration`, `View_Led`, `View_Calibration`, `View_SOCD`, `View_Pair`, `View_PlatForm`, `View_Performance`, `View_Voice`, `View_Axis`, `View_Dpi`, `View_Setting`, `View_App`.
- **Das Protokoll selbst steckt in `8BitDoAdvance.dll`.** Weil das ein **Debug-Build** ist (`0xCCCCCCCC`-Stackfill, `/RTC`-Checks, keine Optimierung), lässt er sich mit Ghidra sehr gut dekompilieren.
  - Beispiel `getPro3CurrentSlot()`: baut einen Befehl `cmd=0x14` und sendet ihn bis zu 5-mal über eine Send/Receive-Routine (Report-Größe 4, Länge 2). Der Slot steht dann in den Antwortbytes `[0x12..0x13]`, als Fallback gilt `0x0A`.
  - Es gibt also ein **zentrales Paar Hilfsfunktionen** (Paket bauen bzw. Report senden und empfangen). Wer diese beiden versteht, kann alle 402 Exports Schritt für Schritt portieren.
- **Firmware-Updates** laufen über die 8BitDo-REST-API (`https://support.8bitdo.com/restapi/link/v1/client`, z. B. `/firmware/download?firmware_key=…&platform=1&soft_type=4`). Geflasht wird je nach Chip über JieLi (UFW), Realtek (CFU) oder HID-DFU (`dfu4.exe`).
- Die Software **sendet Telemetrie** (`/soft/error` mit IP und Region, `firmware/Activity`). Die Linux-Version lässt das weg.

---

## 2. Architekturentscheidung

**Empfehlung: C# / .NET 8 + Avalonia UI + direkter hidraw-Zugriff.**

Begründung:
- Die dekompilierte C#-Logik (Structs, Makro-Engine, Mapping-Tabellen, Keyboard-Tabellen) lässt sich **fast 1:1 übernehmen**. Mit Python oder Rust müssten über 75.000 Zeilen neu geschrieben werden.
- `StructLayout`/`Marshal` funktionieren unter Linux genauso. Die Byte-Layouts bleiben dadurch identisch zum Original.
- Avalonia ähnelt WPF/XAML stark, daher lassen sich Layouts und Bilder aus den Original-Ressourcen grob übertragen.
- .NET 8 SDK ist auf dem System installiert.

```
eightbitdo-linux/
├── src/
│   ├── EightBitDo.Hid/          # hidraw-Transport (open, read/write, Feature-Reports, udev-Hotplug)
│   ├── EightBitDo.Protocol/     # C#-Port von 8BitDoAdvance.dll (Kommandos, CRC, Paketierung)
│   ├── EightBitDo.Devices/      # Port der *Advance-Klassen + Structs (aus re/decompiled)
│   ├── EightBitDo.Firmware/     # REST-Client, JieLi/RTK/DFU-Flasher
│   ├── EightBitDo.Cli/          # Kommandozeile: dump, backup, restore, set, flash
│   └── EightBitDo.Gui/          # Avalonia-Oberfläche
├── packaging/  (udev-Regel, .desktop, Flatpak/AppImage, RPM)
└── re/         (Reverse-Engineering-Artefakte, Notizen, Protokoll-Doku)
```

**Hinweis zur Lizenz:** Die dekompilierten Quellen dienen nur als **Referenz für die Interoperabilität**. Code, Bilder und Texte von 8BitDo kommen nicht in ein öffentliches Repo. Strukturen und Protokoll werden neu implementiert und dokumentiert.

---

## 3. Phasen

### Phase 0: Reverse-Engineering-Grundlage (teilweise erledigt)
- [x] Single-File-Bundle entpackt (`re/tools/unbundle.py`)
- [x] Managed-Assemblies mit ILSpy dekompiliert (`re/decompiled/`)
- [x] Native Exports gelistet, Debug-Build bestätigt
- [x] `8BitDoAdvance.dll` mit Ghidra headless dekompiliert (`re/tools/ghidra_export.py`): 363 benannte Exports plus Callees, insgesamt 623 Funktionen unter `re/native/`
- [x] Zentrale Hilfsfunktionen identifiziert: `FUN_10408bd0` baut den Header, `FUN_1040d290` sendet über Report `0x81`, `FUN_1040bcd0` empfängt über Report `0x02`, `FUN_1040efc0` berechnet CRC-16/MODBUS
- [x] HID-Weg geklärt: Output- und Input-Reports (`WriteFile`/`ReadFile`), keine Feature-Reports, 64 Byte
- [x] `re/PROTOCOL.md` angelegt: Frame-Format, CRC, Kommandos, Layout der Pro-3-Config

### Phase 1: Protokoll am echten Gerät verifizieren
- [x] Report-Deskriptor gelesen: Vendor-Page `0x8C`, Report `0x81` OUT und `0x02` IN, je 63 Byte
- [x] Zugriff ohne root klappt bereits (ACL über `uaccess`); die Regel für die Paketierung liegt unter `packaging/udev/70-8bitdo.rules`
- [x] Read-only-Prototyp `proto/bitdo_proto.py`: Version (`0x0100`) ✅, Config lesen (`0x0002`, 2348 Byte in 45-Byte-Chunks) ✅
- [x] Config bei verbundenem Pro 3 gelesen: Der Receiver wechselt auf PID `0x310B`, das Config-Interface ist dann IF2 (`hidraw13`). Der Inhalt ist identisch, also ab Werk unkonfiguriert.
- [ ] Defaults für „unkonfiguriert“ aus `Pro3Advance.initmacro`/`temp_new` übernehmen, damit ein erster Schreibvorgang einen vollständigen, gültigen Block schreibt
- [x] Schreibpfad dekompiliert und dokumentiert: `cmd 0x01` schreibt einen Bereich (45-Byte-Chunks mit Ack), `cmd 0x06/0x123` übernimmt die Änderung; dazu Offsets aller Teilfunktionen, Flag-Magic `0x20200911`, Config-CRC und Profil-Defaults
- [x] Schreib-Prototyp `proto/bitdo_write.py`: läuft standardmäßig als Trockenlauf, sendet nur mit `--apply`, legt immer ein Backup an und stellt danach wieder her
- [x] Erster echter Schreibtest (`name-test --apply`) ✅ erfolgreich: Profilname in Slot 0 schreiben, zurücklesen, Original wiederherstellen und mit dem Backup vergleichen
- [ ] `WriteMacro`/`EraseMacro`/`ReadMacro` (Makro-Aufnahmen in einem eigenen Speicherbereich) analysieren
- [x] Windows-Tool mitgeschnitten, und zwar **unter Wine** mit dem hidraw-Logger `proto/hidlog/` statt in einer VM. `vm/` bleibt als Plan B.
- [ ] Weitere Features mit Wine mitschneiden (Sticks, Trigger, Vibration, Makros, Spezialtasten, Kalibrierung, Pairing, Firmware) und jeweils byte-genau nachbauen

### Phase 2: Kernbibliothek (`Hid` + `Protocol`)
- [ ] hidraw-Transport: Geräteerkennung über sysfs bzw. libudev, Hotplug, Feature- und Output-Reports per `ioctl(HIDIOCSFEATURE/HIDIOCGFEATURE)` oder `write`/`read`
- [ ] Erkennung von Receiver und Controller: Receiver-PID → PID des verbundenen Pads (vgl. `getUSBPID` in `UpdateErrorDialog`)
- [ ] Port der generischen Funktionen: `StartConfig`, Slot und Profil lesen/wählen, `EraseMacro`/`WriteMacro`/`ReadMacro` (blockweise mit Offset), CRC-16, `SendHidFeatureReport`
- [ ] Unit-Tests: Byte-Layout jeder Struct gegen `Marshal.SizeOf` und gegen echte Dumps

### Phase 3: Gerätefunktionen (zuerst Pro 3, dann weitere Modelle)
Je Feature: C#-Logik aus `re/decompiled` übernehmen und den nativen Aufruf durch den eigenen Port ersetzen.

| Feature | Quelle (dekompiliert) | Native Funktion(en) |
|---|---|---|
| Profile / Slots, Profilname | `Pro3Advance`, `View_Setting` | `readPro3`, `writePro3`, `WritePro3Name`, `getPro3CurrentSlot` |
| Tastenbelegung | `View_Mapping`, `map_key_t_Pro3` | `writePro3MapKey` |
| Sticks (Deadzone, Kurven, Invertieren, Tausch) | `View_Stick`, `View_Axis` | `writeSticks` |
| Trigger (Range, Hair-Trigger, Switch-Trigger) | `View_Trigger`, `trigger_params_record_t` | `writeTrigger` |
| Vibration | `View_Vibration`, `rumble_params_record_t` | `writeVibration`, `setRUMBLEDll` |
| Makros (Aufnahme, Timing, Namen) | `View_Macro`, `MacroStep`, `record_content_t` | `writeMacro1`, `WriteMacro`, `writePro3MacroName` |
| Spezialtasten / Turbo / SOCD | `View_SOCD`, `JP_special` | `writeSpecial` |
| LEDs / RGB-Themes | `View_Led`, `LED_*_THEME` | `writeCurrentColor`, `writeDynamic` … |
| Gyro / Motion | `sixaxis_params_record_t` | in `writePro3` enthalten |
| Plattformmodus (X-Input / Switch / D-Input) | `View_PlatForm` | `setUltimate3Platform`, `changePro2WiredPlatform` |
| Kalibrierung | `View_Calibration` | noch zu identifizieren |
| Pairing (Receiver ↔ Pad) | `View_Pair` | `RTKBTCtrl*` bzw. JieLi-Kommandos |
| Akku, Version | `MainWindow` | `GetBattery`, `ReadBAT`, `getBootVersionBeta` |
| Sprachausgabe / Audio (Ultimate 3) | `View_Voice` | `GetVoice`, `setVoice` |
| Performance / Polling (Mäuse und Keyboards) | `View_Performance`, `View_Dpi` | `ReadRate`, `WriteDpi` … (sowie `DriverLibrary`) |

Reihenfolge der Modelle: **Pro 3 (Testgerät)** → Ultimate 2 / Ultimate 2C / Ultimate BT2 → Ultimate 3 → Pro 2 → Arcade Stick und Hitbox → N64 und Retro-Receiver → Keyboards und Mäuse.
Modelle ohne eigenes Testgerät werden als **„experimentell“** markiert und nur nach Backup beschrieben.

### Phase 4: CLI (`8bitdo-cli`)
- `list`: erkannte Geräte, Firmware, Akku, aktives Profil
- `dump --slot N > profil.json` und `restore profil.json`
- `set mapping A=B`, `set stick.left.deadzone 5`, …
- `macro import/export`
- `fw check | fw download | fw flash`

Die CLI ist die Testbasis für alle Features, bevor die GUI fertig ist.

### Phase 5: GUI (Avalonia)
- Hauptfenster mit Geräteliste und Hotplug
- Ansichten analog zu den `View_*`-Bereichen des Originals, mit interaktivem Controller-Bild für die Belegung
- Profilverwaltung mit Import/Export (eigenes JSON-Format, optional kompatibel zum Windows-Export)
- Tray-Icon (statt Hardcodet.NotifyIcon) und Mehrsprachigkeit (DE/EN; Ressourcen des Originals als Vorlage für Schlüssel)
- Telemetrie und Selbst-Updater entfallen

### Phase 6: Firmware-Update (höchstes Risiko, zuletzt)
- [ ] REST-Client für die Firmware-Liste und den Download (MD5-Prüfung wie in `HttpTool.HttpDownload`)
- [ ] **JieLi-UFW-Flasher**: `firmwareUpgradeTools.dll` reverse-engineeren (wichtig für den Pro 3 Receiver). Alternativ prüfen, ob es Open-Source-JieLi-Tools gibt.
- [ ] **Realtek CFU**: `RTKHIDKit.dll` (`RTKCFU*`). Das Microsoft-CFU-Protokoll ist öffentlich dokumentiert, was den Port erleichtert.
- [ ] **HID-DFU**: Protokoll aus `dfu4.exe` nachbauen
- [ ] Zwischenlösung: `dfu4.exe` unter Wine mit hidraw-Durchreichung testen
- [ ] Recovery-Pfad dokumentieren (Bootloader-PIDs, z. B. `USB2_IDLE`, `PID_IDLE`)

### Phase 7: Packaging
- RPM (Nobara/Fedora), AppImage, Flatpak (mit `--device=all` bzw. hidraw)
- udev-Regel und `.desktop`-Datei
- Kein Konflikt mit `xpad`/`hid-generic`: Konfiguriert wird über das Vendor-Interface, das normale Gamepad-Interface bleibt unangetastet

---

## 4. Risiken und Gegenmaßnahmen

| Risiko | Gegenmaßnahme |
|---|---|
| Falsche Schreibkommandos machen eine Config unbrauchbar | Immer vorher dumpen; zuerst lesende Kommandos; CRC prüfen; Factory-Reset-Kommando identifizieren |
| Firmware-Flash bricht ab (Brick) | Erst ganz am Ende; Akkustand prüfen; Bootloader-Recovery verifizieren; anfangs nur per Kabel |
| Über 80 Modelle, aber nur 1 Testgerät | Gemeinsamen Protokollkern nutzen; ungetestete Modelle als experimentell kennzeichnen; Community-Tests |
| Kernel-Treiber blockieren das Interface | Über das hidraw-Vendor-Interface arbeiten, nicht unbind; udev-`uaccess` |
| `DriverLibrary.dll` ist obfuskiert (nur Mäuse) | `de4dot` oder manuell; geringe Priorität |
| Lizenz und Copyright | Clean-Room-Doku (`PROTOCOL.md`), keine Originalassets im öffentlichen Repo |

---

## 5. Nächste konkrete Schritte

1. ~~Config bei verbundenem Pad lesen~~ ✅ (Werkszustand, alles `0xFF`)
2. ~~Schreibpfad analysieren~~ ✅ (`re/PROTOCOL.md`, Abschnitt „Schreibpfad“)
3. ~~Erster Schreibtest~~ ✅
4. ~~Profiltest~~ ✅ gelöst: Windows-Software unter **Wine** mitgeschnitten. Die Ursache war `gamepad_mode = 3` (X-Input) plus die Pro-3-Tastentabelle. `build_profile()` ist jetzt byte-genau identisch mit Windows (`re/PROTOCOL.md` → Referenz-Mitschnitt)
5. ✅ **Erstes Profil aus Linux wirkt am Controller** (A↔B, gemessen per evdev)
6. ✅ Sticks, Trigger, Vibration, Spezialfunktionen, Rückseitentasten P1–P4 und Makros dekodiert, Builder byte-genau (`re/PROTOCOL.md` → Feature-Mitschnitt). Alles aus Linux live am Controller bestätigt, inklusive Makro. Offen: Firmware-Update analysieren
7. ✅ .NET-Grundgerüst steht (`EightBitDo.sln`, .NET 8):
   - `src/EightBitDo.Hid`: hidraw über libc (open/poll/read/write) und Geräteerkennung über sysfs
   - `src/EightBitDo.Protocol`: CRC-16/MODBUS, Frames, `AdvanceClient` (Config lesen/schreiben, Commit, Reportstate, Makros erase/write/read)
   - `src/EightBitDo.Devices`: `Pro3Config` (Profil-Builder **byte-genau wie Windows**), `Pro3Device` (Schreiben mit Rücklese-Prüfung)
   - `src/EightBitDo.Cli` (`8bitdo-cli list|info|show|backup|restore`): am Gerät lesend getestet
   - `src/EightBitDo.Gui` (Avalonia): Geräteliste und Profilübersicht (nur lesend)
   - `tests/EightBitDo.Tests`: 13 Tests, darunter Byte-Vergleiche mit den Wine-Mitschnitten. Sie werden übersprungen, wenn die lokalen Dumps fehlen
8. ✅ Profile bearbeiten:
   - GUI-Editor für Belegung, Sticks, Trigger, Vibration, Spezialfunktionen und Makros (Textformat `A 120`, `- 500`)
   - JSON-Import/-Export, CLI `export`/`apply`, automatische Backups in `~/.local/share/8bitdo-linux/backups`
   - Live aus C# geschrieben, zurückgelesen (Config und Makro) und wiederhergestellt
9. ✅ Live-Tastentest eines GUI-Profils, ✅ Profil löschen (Windows-Mitschnitt, byte-genau bis auf crc), ✅ GUI im Stil des Originals (Controller-Bild zum Anklicken, Seiten-Navigation, Profilkarten), ✅ `install.sh` mit Startmenü-Eintrag und udev-Regel
10. Als Nächstes: Tray-Icon/Profilwechsel-Anzeige, Mehrsprachigkeit (EN), RPM/AppImage, weitere Modelle, Firmware
