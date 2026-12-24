# 8BitDo "Advance" HID protocol (Pro 3 family)

Rekonstruiert aus `8BitDoAdvance.dll` (Debug-Build, Quelle `Advance.cpp`) und am echten
**Pro 3 Receiver** (`2dc8:3109`, Firmware 1.01) verifiziert. Der Pseudocode liegt in
`re/native/` (siehe `index.tsv` sowie die Unterordner `exports/` und `callees/`).

Status: ✅ = am Gerät verifiziert, 🔍 = nur statisch gelesen

## Transport

Der Pro 3 Receiver meldet sich je nach Zustand mit unterschiedlicher PID und Interface-Anordnung:

| Zustand | PID | Interfaces | Config-Interface |
|---|---|---|---|
| Pad aus / nicht verbunden | `0x3109` | IF0: HID, Vendor-Page `0x8C` | IF0 |
| Pad verbunden (X-Input) | `0x310B` (`PID_Xinput`) | IF0: X-Input (Klasse `0xFF`, `xpad`), IF1: HID Tastatur/Maus/Consumer, IF2: HID Vendor-Page `0xFF7A` | **IF2** |

- In beiden Fällen gibt es **Output-Report-ID `0x81`** (63 Byte, Host → Gerät) und **Input-Report-ID `0x02`** (63 Byte, Gerät → Host).
- Erkennen lässt sich das Config-Interface sicher an `85 81` im Report-Deskriptor. Wer stattdessen an IF1 schreibt, bekommt `EPIPE`.
- Deskriptor `0x3109`: `05 8c 09 01 a1 01 85 02 … 95 3f 81 02 85 81 … 95 3f 91 02 c0`
- Deskriptor `0x310B`/IF2: `06 7a ff 09 01 a1 01 85 02 09 02 a1 00 … 95 3f 81 02 85 81 09 05 91 02 c0 c0`
- Unter Linux: `/dev/hidrawN` mit `write()` und `read()` von 64 Byte (inkl. Report-ID). Feature-Reports werden dafür nicht gebraucht.
- Rechte: über systemd-`uaccess` meist schon vorhanden, sonst `packaging/udev/70-8bitdo.rules`.

## Request-Frame ✅

Für die Familie `0x6009` (Pro 3), `0x2028`, `0x6012`, `0x600F`, `0x600B` und `0x2062`
(Funktion `FUN_1040d290`, Zweig „ohne Längenbyte“):

| Offset | Größe | Feld |
|---|---|---|
| 0 | 1 | Report-ID `0x81` |
| 1 | 1 | `0x04` (Kanal / Pakettyp) |
| 2 | 2 | `cmd` (LE) |
| 4 | 2 | `sub` (LE, meist 0) |
| 6 | 2 | `len`: Nutzdatenlänge dieses Frames, maximal `0x2D` = 45 |
| 8 | 2 | `crc`: CRC-16/MODBUS über die Nutzdaten (bei 0 Byte = `0xFFFF`) |
| 10 | 4 | `total`: Gesamtgröße der Transaktion |
| 14 | 4 | `offset`: Byte-Offset dieses Chunks |
| 18 | ≤45 | Nutzdaten |

Bei anderen PIDs (z. B. Ultimate 2.4G `0x3010/0x3011`) wird nach `0x81` zusätzlich ein Längenbyte
(`n+1`) eingefügt: `81 | n+1 | 04 | header | payload`. 🔍

Bei den PIDs `0x6006`, `0x3010`, `0x3011`, `0x6007`, `0x3109`, `0x6009`, `0x6012`, `0x600F`, `0x600B` und `0x2062`
stehen `len` und `crc` als zwei u16-Werte in einem u32. Bei allen anderen ist `len` ein u32 und hat kein CRC-Feld. 🔍

Welcher Rahmen gilt, entscheidet in der DLL eine globale Variable mit der „aktuellen Gamepad-PID“.
C# setzt sie über `setGaempadType()`, für den Pro 3 auf `0x6009`, auch wenn er über den Receiver `0x3109` läuft.

### CRC ✅
CRC-16/MODBUS: reflektiert, Polynom `0xA001`, Startwert `0xFFFF`, ohne XOR am Ende.
Die Tabelle `DAT_10c4c0ac` = `{0x0000, 0xA001}`.

## Response-Frame ✅

(`FUN_1040bcd0`, bis zu 10 Leseversuche, Aufrufer wiederholen bis zu 30-mal)

| Offset | Größe | Feld |
|---|---|---|
| 0 | 1 | Report-ID `0x02` |
| 1 | 1 | `0x04` |
| 2 | 2 | `kind` = `0x0004` (Antwort) |
| 4 | 2 | Echo von `cmd` |
| 6 | 4 | Länge der Nutzdaten (bei der Pro-3-Familie nur die unteren 16 Bit) |
| 10 | 8 | `total` (u32) und `offset` (u32), Echo der Anfrage ✅ (Lesen, Schreiben, `0x103`, `0x104`; `0x000B` schickt offset 0). Damit lassen sich verspätete Antworten erkennen |
| 18 | n | Nutzdaten |

## Kommandos

| cmd | Name (DLL / C#) | Richtung | Status | Beschreibung |
|---|---|---|---|---|
| `0x0100` | `IDLE_CMD` / `loadVersion3` | lesen | ✅ | Version: `data[0..1]`/100 = Firmware, `data[2]` = Beta, `data[4..5]` = PID des Pads (`0x600A` = Pro 3) |
| `0x0002` | `readPro3`, `getPro3CurrentSlot` | lesen | ✅ | Config-Block lesen. Per `offset`/`len` in 45-Byte-Chunks, `total` = `0x92C` |
| `0x0120` | `getUltimate2Connect` | lesen | ❓ | Verbindungsstatus. Der Pro 3 Receiver antwortet darauf nicht (vermutlich nur Ultimate 2). |
| `0x0001` | `writePro3` und alle `write*`-Teilfunktionen | schreiben | ✅ | Bereich `[offset, offset+len)` des Config-Images schreiben, siehe unten |
| `0x0006` | (Commit nach jedem Schreiben) | schreiben | ✅ | `sub = 0x0123`: Image übernehmen/speichern. Antwort `cmd 6` innerhalb von ca. 3 s |
| `0x0007` | `Reportstate` (`s_swichReport`) | steuern | ✅ | `sub = 0`: Eingabe-Reports pausieren, `sub = 1`: fortsetzen. Ohne Antwort. Vor jedem Schreiben 0, danach immer 1 |
| `0x0013` | `StartConfig` | steuern | 🔍 | `sub = 1`, Antwort `cmd 0x13`. Ist für den Pro 3 definiert, wird von C# aber nirgends aufgerufen |

## Schreibpfad (Pro 3) ✅

Am 2026-12-05 am Testgerät verifiziert (`proto/bitdo_write.py name-test --apply`): `file_name[0]` geschrieben, übernommen, zurückgelesen und dann wiederhergestellt. Die Config ist danach byte-identisch mit dem Backup, Receiver und Pad laufen normal weiter.

Quellen: `writePro3_10433ec0.c`, `writeSticks_10434bd0.c` und die übrigen `write*`-Funktionen, `FUN_1040c490` (Ack), `FUN_10409150` (Commit).

1. **`Reportstate(0)`**: Frame `cmd=0x07, sub=0`, alle anderen Header-Felder 0. Hier wird keine CRC berechnet, das CRC-Feld bleibt also 0. Danach **muss** am Ende `Reportstate(1)` (`sub=1`) folgen. ✅ Verifiziert: Ohne die 1 sendet das Pad keine Eingaben mehr an den PC. Die Windows-Software rahmt jeden `write*`-Aufruf mit 0 … 1 ein.
2. **Daten** in Chunks von höchstens 45 Byte: `cmd=0x01, sub=0, len=n, crc=CRC16(payload), total=0x92C, offset=o`, dahinter die Nutzdaten.
   - Ack (`FUN_1040c490`, ein `read()`): `02 04 | kind=4 | cmd=1 | u16 accepted | u16 ?` und danach `total`, `offset` (Echo). **Nur die unteren 16 Bit sind die Länge.** Die oberen 16 Bit enthalten eine Prüfsumme bzw. ein Echo (z. B. `0x01E0`). Wer den vollen u32 liest, überspringt Chunks (Fehler im ersten Prototyp). `offset += accepted`.
   - Bis zu 30 Versuche pro Chunk. `writePro3` wartet zwischen den Chunks 10 ms.
3. **Commit**: Frame `cmd=0x06, sub=0x0123`, Rest 0 (auch das CRC-Feld). Danach bis zu ca. 3 s auf das Ack `cmd=6` warten.

Die Teilfunktionen schreiben jeweils nur ihren Ausschnitt, gefolgt von einem Commit:

| Funktion | Offset | Länge |
|---|---|---|
| `WritePro3Name(i)` | `flag[i]` @ `0x00 + 4i` (4 Byte), danach `file_name[i]` @ `0x14 + 0x20·i` | 4 + 32 |
| `writeVibration(i)` | `0x74 + 0x0C·i` | 12 |
| `writeSticks(i)` | `0x98 + 8·i` | 8 |
| `writeTrigger(i)` | `0xB0 + 8·i` | 8 |
| `writeSpecial(i)` | `0xC8 + 8·i` | 8 |
| `writePro3MapKey(key k, slot s)` | `0xE4 + 0x5C·s + 4·k` | 4 |
| `writeMacro1` / `writePro3MacroName(r, s)` | `0x694 + 0xD8·s + 0x34·r` | 0x34 bzw. 0x20 |

### Flags und Prüfsumme (aus `Pro3AdvanceUI`)

- `enableFlag` = **`0x20200911`**: Profil bzw. Unterstruktur aktiv. `notenableFlag` = `0x20190000`. Beim Löschen wird `0` gesetzt.
- `enableFlagWithrecord(i)` setzt `flag[i]` und das `flag` jeder Unterstruktur von Profil `i` (map_key, joystick, trigger, rumble, macro_fun, special_feature, record_macro_fun, x_rumble).
- `crc_value = ANSI_CRC_16_Pro3(record)`: CRC-16/MODBUS über **alle `0x92C` Byte inklusive des aktuellen `crc_value`-Felds**, als u16 im u32-Feld gespeichert.

### Defaults für ein neues Profil (`Pro3Advance.temp_new`)

| Feld | Default |
|---|---|
| `rumble.zoom_out` | `{1.0f, 1.0f}` |
| `x_rumble.range` | `{1..100, 1..100}` |
| `joystick.range` | `{17..128, 17..128}` (Deadzone-Start 17) |
| `trigger.range` | `gamepad_mode == 0`: `{77..255, 77..255}`, sonst `{0..255, 0..255}` |
| `map_key.key[22]` | Identität. `gamepad_mode == 0`: A,B,X,Y,L1,R1,L2,R2,L3,R3,Select,Start,Screenshot,Home,↑,↓,←,→,0,0,0,0. Sonst B,A,Y,X,…,Menu statt Screenshot |
| `record_macro_fun.total_cnt` | 4 |

Bitmasken der Tasten (`BasicAdvanceUIData`): Start=`0x1`, L3=`0x2`, R3=`0x4`, Select=`0x8`, X=`0x10`, Y=`0x20`,
→=`0x40`, ←=`0x80`, ↓=`0x100`, ↑=`0x200`, L1=`0x400`, R1=`0x800`, B=`0x1000`, A=`0x2000`, L2=`0x4000`,
Home=`0x8000`, Menu=`0x10000`, R2=`0x20000`, Screenshot=`0x400000`, Turbo=`0x800000`, P1=`0x2000000`,
P2=`0x4000000`, P3=`0x200000`, P4=`0x40000000`, P5=`0x100000`.

## Pro 3 Config-Block `custom_config_record_t` (`0x92C` = 2348 Byte)

| Offset | Größe | Feld |
|---|---|---|
| 0x000 | 12 | `flag[3]` (u32 je Profil; `0xFFFFFFFF` = unbenutzt) |
| 0x00C | 4 | `crc_value` |
| 0x010 | 2 | `gamepad_mode` (0 = X-Input / Switch? → `isSupportSwitchTrigger`) |
| 0x012 | 2 | `cur_slot` |
| 0x014 | 3×32 | `file_name[3]`, Profilnamen |
| 0x074 | 3×12 | `rumble[3]`: `flag`, `float zoom_out[2]` |
| 0x098 | 3×8 | `joystick[3]`: `flag`, `action_range_t range[2]` |
| 0x0B0 | 3×8 | `trigger[3]`: `flag`, `action_range_t range[2]` |
| 0x0C8 | 3×8 | `special_feature[3]`: `flag`, `featrue` |
| 0x0E0 | 3×92 | `map_key[3]`: `flag`, `u32 key[22]` |
| 0x1F4 | … | `macro_fun[3]`, `record_macro_fun[3]`, `x_rumble[3]` (zusammen 1848 Byte) |

Struct-Definitionen: `re/decompiled/…/AdvanceSuper.Advances/*.cs`.
Der Debug-Log in `readPro3` nennt die Größen (`config_file_name_t` 0x20, `rumble` 0xC, `joy` 8,
`trigger` 8, `special` 8, `mode_map_key_record_t_Pro3` 0x5C).

Dumps des Testgeräts: `dumps/pro3_config_3109_off.bin` (Pad aus) und `dumps/pro3_config_310b.bin` (Pad verbunden).
Beide sind **byte-identisch**: bis auf `gamepad_mode = 0` und `cur_slot = 6` ist alles `0xFF`.
Das heißt: Der Block liegt im Receiver bzw. wird von ihm gespiegelt, und `flag = 0xFFFFFFFF` bedeutet „noch nie konfiguriert, Werkseinstellung“.
Die Windows-Software füllt in diesem Fall Defaults ein (`Pro3Advance.initmacro`/`temp_new`).
Die Antwort auf `0x0100` ist in beiden Zuständen gleich (FW 1.01, Pad `0x600A`), `0x0120` bleibt ohne Antwort.

## Werkzeuge

- `proto/bitdo_probe.py`: Geräte finden, Version lesen
- `proto/bitdo_proto.py`: Framing, CRC, `read_config()` (nur lesend)
- `re/tools/ghidra_export.py`: Ghidra-Headless-Export der DLL

## Testprotokoll: aktives Profil (2026-12-05)

- Profil 0 „Linux A/B“ (Windows-Defaults, `key[0]`/`key[1]` vertauscht, alle Flags `0x20200911`, CRC) per `proto/bitdo_profile.py ab-swap --apply` geschrieben.
- ✅ Mit der **Profiltaste** wechselt `cur_slot` zwischen `6` (Werkseinstellung bzw. kein eigenes Profil) und `0` (Profil 0). Am Gerät beobachtet: `6 → 0 → 6 → 0`.
- ✅ **Firmware 2.02** (2026-12-12, zwei Profile angelegt, Profil 3 leer): Die Profiltaste schaltet `0 → 1 → 9 → 0 …`. Leere Profile werden übersprungen, „kein Profil“ ist jetzt `9`; `6` steht nur nach dem Einschalten. Das Tool wertet daher jeden Wert außerhalb `0..2` als Werkseinstellung.
- ❌ Der A/B-Tausch hat **nicht** gewirkt. Wahrscheinliche Ursache ist der Ack-Fehler (u32 statt u16): Dadurch fehlte der letzte Chunk (`x_rumble[0]`), und die gespeicherte CRC passte nicht zum tatsächlichen Inhalt. Muss mit dem korrigierten Prototyp wiederholt werden.
- Werkszustand danach vollständig wiederhergestellt: 0 Abweichungen zu `dumps/backup_20261205_100806.bin`.
- Tasten ab Werk im X-Input-Modus: Pro-3-Taste **A** (rechts) → `BTN_EAST`, **B** (unten) → `BTN_SOUTH`.
- Hinweise zu evdev: Der echte Pro 3 am Receiver heißt bei `xpad` „8BitDo Ultimate 2 Wireless Controller“ (`2dc8:310b`). „Microsoft X-Box 360 pad 0“ (`28de:11ff`) ist dagegen das virtuelle Pad von Steam Input.

### Wiederholung mit korrigiertem Ack (2026-12-05)

- ✅ Das Image wurde vollständig geschrieben und stimmt beim Rücklesen byte-genau, inklusive `x_rumble` und CRC `0xF2C4`. Abzug: `dumps/abswap_v2_on_device.bin`.
- ✅ Profil 0 lässt sich mit der Profiltaste aktivieren (`cur_slot = 0`) und bleibt auch nach Aus- und Wiedereinschalten des Pads aktiv.
- ❌ Der A/B-Tausch wirkt trotzdem nicht, weder direkt noch nach dem Neuverbinden. Pro-3-Taste A kommt weiter als `BTN_EAST`, B als `BTN_SOUTH`.
- Danach Werkszustand wiederhergestellt (identisch mit `dumps/pro3_config_310b.bin`).

**Offene Hypothesen:**
1. Die Prüfsumme wird anders gebildet als angenommen (z. B. mit genulltem bzw. ausgeschlossenem CRC-Feld). Dann verwirft die Firmware die Profildaten, lässt die Slotwahl aber zu.
2. `gamepad_mode` bedeutet etwas anderes: Die UI kennt die Werte 0, 1 und „sonst“ mit unterschiedlichen Default-Tabellen. Möglicherweise gilt ein Profil nur in dem Modus, für den es angelegt wurde, oder der Receiver meldet im X-Input-Modus einen veralteten Wert.
3. Die Windows-Software schickt beim Speichern zusätzliche Befehle (Sync bzw. Übernahme ins Pad), die im statisch gelesenen Pfad nicht zu sehen sind.

**Nächster Schritt:** Die Windows-Software als Referenz mitschneiden (usbmon + Wireshark, Windows-VM mit USB-Passthrough): einmal A↔B speichern und den exakten Byte-Strom vergleichen.

## ✅ Referenz-Mitschnitt der Windows-Software unter Wine (2026-12-05)

Die Original-Software läuft unter **Wine 11 (Staging)** und spricht über Wines hidraw-Backend direkt mit dem Receiver.
Mitgeschnitten wurde mit `proto/hidlog/hidlog.so` (LD_PRELOAD-Logger für `/dev/hidraw*`), ohne root, VM oder usbmon.
Der A/B-Tausch aus der Windows-Software **wirkt am Controller**. Referenz: `captures/REFERENZ_windows_abswap_hid.log`,
rekonstruiertes Image: `dumps/windows_abswap_image.bin`.

```bash
WINEPREFIX=~/.local/share/wineprefixes/8bitdo HIDLOG=captures/x.log \
  LD_PRELOAD=$PWD/proto/hidlog/hidlog.so wine "8BitDo_Ultimate_Software_V2_Windows_V1.38/8BitDo Ultimate Software V2.exe"
```

### Befehlsfolge der Windows-Software (Pro 3)

| Phase | Frames |
|---|---|
| Polling (jede Sekunde) | `VERSION 0x0100` und `MEMREAD 0x000B` (len 0x20, `offset = 0x01017120`) liefert einen Firmware-String („`K]Connection_incoming: %s, type`“) |
| Config lesen | `REPORTSTATE 0` → `0x0014 sub=3` → 53 × `READ 0x0002` → `REPORTSTATE 1` |
| Live-Tastenanzeige | `REPORTSTATE 0xAA01`, danach viele `0x0003 sub=0x123` (Polling der Tastenzustände) |
| Speichern | `READ 0x14 Byte` (Header/Slot) → 53 × `WRITE 0x0001` (komplettes Image) → `COMMIT 0x0006/0x123` → `REPORTSTATE 1` |

Unsere Befehlsfolge war also schon richtig. Der Fehler lag im **Inhalt**.

### Ursache, warum unser A/B-Tausch nicht wirkte

1. **`gamepad_mode`**: Windows schreibt **3** (Plattform X-Input am Receiver `0x310B`), nicht den Wert 0 aus dem Geräte-Header.
   Der Modus bestimmt die Default-Tastentabelle (`key[i]` = physische Taste i → Ausgabe-Bitmaske):
   - Modus 0: `A B X Y L1 R1 L2 R2 L3 R3 Select Start Screenshot Home ↑ ↓ ← →`
   - Modus 1: `A B X Y … Menu Home …`
   - **Modus 3 (X-Input)**: `B A Y X L1 R1 L2 R2 L3 R3 Select Start Menu Home ↑ ↓ ← →`

   Unser „Tausch“ nach der Modus‑0-Tabelle entsprach für A/B genau der Modus‑3-Werkseinstellung und hat stattdessen **X↔Y** vertauscht.
2. **Pro-3-Bitmasken**: `R2 = 0x8000`, `HOME = 0x20000` (vertauscht gegenüber der generischen Tabelle, `AutoR2AndHome`).
3. **`crc_value`** lässt Windows auf `0xFFFFFFFF`. Die Firmware prüft ihn offenbar nicht.
4. Defaults im Modus 3: Trigger `0..255`, Sticks `17..128`, Vibration `1.0/1.0`, x_rumble `1..100`, special `0`.
   `macro_fun` bleibt **ohne Flag** (`0xFF`). `record_macro_fun`: Flag, `total_cnt = 4`, Records genullt mit `gamepad_mode = 3`.
5. **Padding**: C# serialisiert die ganze Struct neu, deshalb werden alle Füllbytes in `macro_fun`/`record_macro_fun` aller drei Profile zu `00`.
6. **Profilname**: UTF-16 **Big-Endian** (`S_File.stringToBytes`), maximal 16 Zeichen.

`proto/bitdo_profile.py build_profile()` reproduziert das Windows-Image jetzt **byte-genau (0 Abweichungen über 2348 Byte)**.

### Neue Kommandos aus dem Mitschnitt

| cmd | sub | Bedeutung (vermutet) |
|---|---|---|
| `0x0003` | `0x0123` | Tastenzustand pollen (Live-Anzeige, nach `REPORTSTATE 0xAA01`) |
| `0x000B` | 0 | Firmware-Speicher lesen (`offset` = Adresse, `len` ≤ 0x20) |
| `0x0014` | 0 / 3 | wird vor dem Lesen gesendet, CRC-Feld `0xFFFF`, Antwort leer |
| `0x0007` | `0xAA01` | Reportstate-Variante für den Live-Modus |

## ✅ Erstes funktionierendes Profil aus Linux (2026-12-05)

`python3 proto/bitdo_profile.py ab-swap --apply`, Ablauf: Werkszustand → Profil „Linux A/B“ (Modus 3, A↔B) geschrieben, zurückgelesen, abgeglichen
(0 Abweichungen zum Windows-Image außer Name und Slot).
Am Controller gemessen (evdev `event26`):

| Slot | Pro-3-Taste A | Pro-3-Taste B |
|---|---|---|
| 6 (Werkseinstellung) | `BTN_EAST` | `BTN_SOUTH` |
| 0 („Linux A/B“) | **`BTN_SOUTH`** | **`BTN_EAST`** |

Damit ist der komplette Pfad **Lesen → Profil bauen → Schreiben → Aktivieren** unter Linux ohne Windows verifiziert.

## ✅ Feature-Mitschnitt: Sticks, Trigger, Vibration, Spezialfunktionen, Rückseitentasten, Makros (2026-12-05)

Mitschnitt: `captures/features_20261205_104630_hid.log`. Auswertung: `python3 proto/parse_hidlog.py <log>`.
Das rekonstruierte Image ist `…_save1.bin`, die Makrodaten `…_macro0.bin`.
`build_profile(..., joy=, trig=, rumble=, special=, macros=)` erzeugt das Image **byte-genau (0 Abweichungen)**.
`macro_frames()` erzeugt die ersten 140 Byte der Makrodaten identisch. Der Rest ist Heap-Müll der Windows-DLL; wir füllen mit Nullen auf.
Quellen im Code: `Pro3AdvanceUI.cs:1517-1544`, `BasicAdvanceUIData.cs:1702-1775, 2144-2321, 2570-2642`.

### Profilfelder (je Profil, nach dem Flag `0x20200911`)

| Feld | Bytes | Bedeutung / Formel | Mitschnitt |
|---|---|---|---|
| `joy` | `L.start L.end R.start R.end` | start = Totzone, end = Reichweite; Skala 0..128, `byte = pct*128/100` | `10 3d 10 56` |
| `trig` | `LT.start LT.end RT.start RT.end` | Skala 0..255, `byte = pct*255/100` | `00 7f 00 b2` = LT 0–50 %, RT 0–70 % |
| `rumble` | `float L, float R` | UI-Stufe 0..5 → 0.0/0.2/…/1.0 | 0.6 / 0.6 |
| `x_rumble` | `L.start L.end R.start R.end` | 1..100 % (wird im X-Input-Modus je nach FW statt `rumble` genutzt) | unverändert `01 64 01 64` |
| `special` | u32 Bitfeld | siehe unten | `0x180` |
| `map_key[18..21]` | u32 | Rückseitentasten **P1..P4**, 0 = unbelegt | `[19] = 0x8` (P2 → Select) |

**`special`-Bits:**

| Bit | Bedeutung |
|---|---|
| 0x1 | linken Stick X invertieren |
| 0x2 | linken Stick Y invertieren |
| 0x4 | rechten Stick X invertieren |
| 0x8 | rechten Stick Y invertieren |
| 0x10 | Sticks L↔R tauschen |
| 0x80 | Trigger LT↔RT tauschen |
| 0x100 | linken Stick ↔ D-Pad tauschen (nicht zusammen mit 0x10) |
| 0x200 | Trigger im Android-Modus |
| 0x400 | rechter Stick als Trigger |
| 0x800 | Motion Enhance |
| 0x1000 | Totzonen-Option |
| 0x2000 | 4-Wege-Modus |
| 0x4000 | Sleep |
| 0x8000 | Vibration an/aus |
| 0x10000 / 0x20000 / 0x40000 | SOCD-Modi Upward / Front / After |

**Auslöser-Masken für Makros:** P1 = `0x2000000`, P2 = `0x4000000`, P3 = `0x200000`, P4 = `0x40000000`.

### Makros

Der **Kopf** steht in der Config. `record_macro_fun[profil].record[i]` belegt 0x34 Byte bei `0x694 + 0xD8·profil + 0x34·i`:

| Off | Feld |
|---|---|
| 0 | Name[32], UTF-16BE |
| 0x20 | gamepad_mode |
| 0x21 | special_flag (0) |
| 0x22 | max_steps u16 (≤ 200) |
| 0x24 | offset u16 = i·4096 |
| 0x26 | 2 Byte Padding |
| 0x28 | key_map u32 (Auslöser) |
| 0x2C | cycles_num u32 (1 = einmal, N, `0xFFFFFFFF` = endlos) |
| 0x30 | interval_ms u32 |

Die **Schritte** liegen in einem eigenen Flash-Bereich, 4 KiB je Makro. `sub = (gamepad_mode << 8) | profil`:

1. `0x0104` **EraseMacro**: nur Header, `len = 4096`, `crc = 0`, `total = 0`, `offset = i·4096`. Ack mit cmd 0x104.
2. `0x0103` **WriteMacro**: 32-Byte-Chunks, `crc = CRC16(payload)`, `total = (i·4096 + roundup32(n·10)) & 0xFFFF`, `offset = i·4096 + pos`.
3. `COMMIT 0x0006/0x123`, danach `REPORTSTATE 1`. Lesen geht mit `0x0102`.

Ein Schritt (`record_content_t`) ist 10 Byte lang: `u16 ms, u16 keys, u16 trigger_value, u16 left_joy, u16 right_joy`.
- Sticks: Byte 0 = X, Byte 1 = Y, `7f 7f` = Mitte.
- L2/R2 kommen beim Pro 3 als Bits `0x4000`/`0x8000` in `keys`, `trigger_value` bleibt 0.
- Es gibt keinen Terminator. Die Firmware richtet sich nach `max_steps`. Die Windows-Software schreibt ihren letzten Schritt mit 0 ms mit.

Mitgeschnittenes Makro „MacroTest“ auf P1, einmal:
A 164 ms, Pause, B, Pause, L1, Pause, R2, Pause, L2, Pause, R1, Pause, A, Ende (14 Schritte).

### Abgleich mit den UI-Werten (Angaben des Nutzers, Endstand nach Speichern #8)

| UI | Byte | Kommentar |
|---|---|---|
| Stick links 0–48 | `0f 3e` (15..62) | „0“ in der UI = Byte 15 (der Regler beginnt bei etwa 12 %). Byte und Prozent kommen beide aus der Reglerposition, `byte ≈ pct·128/100` ist nur eine Näherung |
| Stick rechts 0–67 | `0f 56` (15..86) | |
| Trigger L 49 % | `7c` (124) | exakt `49·255/100` |
| Trigger R 69 % | `af` (175) | exakt `69·255/100` |
| Vibration Stufe 3/5 beidseitig | 0.6f / 0.6f | |
| Makro auf **R4 (rechte Grifftaste)** | `key_map = 0x2000000` | **P1 = R4, rechter Griff**. Daraus folgt vermutlich P2 = L4, linker Griff |

Speichern #6–#8 haben die Config nicht verändert, und es gab keine weiteren Kommandos.
Diese Änderungen betrafen also keine im Gerät gespeicherten Werte oder wurden in der UI wieder zurückgenommen.

### ✅ Live-Test aus Linux (`python3 proto/bitdo_profile.py feature-test --apply`)

Das komplette Profil inklusive Makro wurde aus Linux geschrieben (Erase `0x104` → 5× `0x103` → Commit).
Config **und** Makrodaten sind zurückgelesen identisch, Makro-Lesen per `0x0102` funktioniert ebenfalls.
Gemessen am Controller (evdev `event26`):

| Funktion | Ergebnis |
|---|---|
| A↔B | ✅ |
| L2↔R2 (`0x80`) | ✅ L2 → `ABS_RZ`, R2 → `ABS_Z` |
| linker Stick ↔ D-Pad (`0x100`) | ✅ in beide Richtungen |
| P2 = **L4 (linker Griff)** → Select | ✅ |
| Makro auf P1 = **R4 (rechter Griff)** | ✅ Timing exakt (A 160 ms, Pause 4,0 s, B 120 ms) |

Makro-Verhalten der Firmware: **Antippen startet, erneutes Antippen stoppt.** Der Nutzer hatte zweimal manuell gestoppt.
Trigger: Trotz Bereich 0–49 % bzw. 0–69 % erreicht der Ausgang 255. „end“ ist also der Weg, ab dem Vollausschlag gemeldet wird.

### Makro-Tasten sind physische Tasten (GUI-Test 2026-12-05)

Profil mit Standardbelegung (X-Input: physisch A → Xbox-B). Das Makro „A 100, Pause, B 100“ erzeugte **`BTN_EAST`, dann `BTN_SOUTH`**.
Im früheren Test mit A↔B-Tausch ergab derselbe Makroschritt `A` dagegen `BTN_SOUTH`.
Die Bits in `record_content_t.keys` bezeichnen also die **Tasten am Controller** und laufen danach durch `map_key`.
Ebenfalls aus der GUI bestätigt:
- R4 (P1) → Start
- X → A
- „Linker Stick X invertieren“ (`0x1`): links/rechts vertauscht, laut Nutzer bestätigt
- Jeder Tipp auf L4 spielt das Makro genau einmal ab

### Profil löschen (Windows „Current Profile → Delete“, Mitschnitt 2026-12-05)

Nur Config-Schreiben + COMMIT, keine Makro-Befehle. Für Profil p:
- `flag[p] = 0`, Name genullt
- rumble: flag 0, Floats 1.0/1.0 · x_rumble: flag 0, Werte 1,100,1,100
- joy: flag 0, 0/128/0/128 · trig: flag 0, Modus-Standard (0/255)
- special 0, map: flag 0 + Standardtasten des Modus, macro_fun[p] genullt
- recmacro: flag 0, total_cnt 0; je Eintrag `max_steps = 0`, `key_map = 0` (Name, Modus, Zyklen bleiben stehen)
- Header-crc: Windows schreibt `0x4980`. Den Algorithmus konnten wir nicht nachbilden; die Firmware ignoriert das Feld, wir lassen es unverändert.

Umgesetzt in `Pro3Config.ClearProfile`, Test `ClearProfile_MatchesWindowsDelete`.

### Rücktasten zugeordnet (Live-Test 2026-12-05)

Aufdruck am Pro 3: Paddles hinten **PR/PL**, kleine Tasten oben an der Kante **R4/L4**.
- `P1` (`0x2000000`) = PR, `P2` (`0x4000000`) = PL. Die Windows-Software nennt diese beiden „R4/L4“.
- `P3` (`0x200000`) = L4 oben, `P4` (`0x40000000`) = R4 oben. Geprüft per Testprofil P3→Select, P4→Start und evdev.
- Im Live-Modus (`REPORTSTATE 0xAA01`) fehlen P3/P4 in den Live-Daten, und auch ihre Belegung kommt dann nicht am Gamepad-Gerät (xpad/evdev) an. Geprüft am 5.12.2026 mit Profil 1 (P3→Down, P4→Up). Außerhalb des Live-Modus senden sie normal. Das xpad-Gerät kennt keine eigenen Paddle-Tasten, es kommt nur die Belegung an.
- Im Live-Modus (`REPORTSTATE 0xAA01` + `0x0003`) melden nur PR/PL ihre Bits, die oberen R4/L4 nicht.

### Live-Tastenzustand (`0x0003/0x123` nach `REPORTSTATE 0xAA01`)

24 Datenbytes: `u32 keys | LX LY RX RY | R2 L2 | IMU …`. `keys` sind die **physischen** Tasten (vor der Belegung),
gleiche Bits wie `map_key` plus die Rücktasten-Masken. L2/R2 kommen nur analog (0–255).
Damit funktioniert die Makro-Aufnahme (`MacroRecorder`, `8bitdo-cli record`). Ende mit `REPORTSTATE 1`.

### Noch offen
- Kalibrierung, Pairing, LED: Für den Pro 3 gibt es keinen eigenen C#-Code. Firmware läuft über den Bootloader (PID `0x3208`), die Befehls-IDs sind noch nicht verfolgt.

## Zwei Config-Speicher: Receiver und Pad (2026-12-12) ✅

- Nach dem Firmware-Update über das 8BitDo-Web-Tool (Pad 2.02, Receiver 1.04) las sich die Config **über den Receiver
  leer** (nur `gamepad_mode = 0`, `cur_slot`, Rest `0xFF`), **per Kabel am Pad** war sie byte-identisch mit dem Stand
  vor dem Update. Das Update leert also den Speicher des Receivers, der im Pad bleibt.
- Ist das Pad per Kabel dran, läuft der Receiver im Leerlauf (`0x3109`): Config-`WRITE` nimmt er an (Block danach
  zurücklesbar), aber **`COMMIT` wird nicht bestätigt** und **Makro-Schritte (`ReadMacro`) beantwortet er nicht** – beides
  geht offenbar ans drahtlos verbundene Pad.
- Mit drahtlos verbundenem Pad (`0x310B`): `apply` inkl. Makro-Schritten und Commit ✅, Receiver danach = Pad.
- Angleichen: `export N --geraet kabel` → Kabel ab, Pad drahtlos → `apply N … --apply` (Makros reisen im JSON mit;
  `restore` schreibt nur den Config-Block, keine Makro-Schritte).

- ✅ (2026-12-12) `cur_slot` lässt sich **im Live-Modus** lesen (`READ 0x14`, ~12 ms), der Live-Modus läuft danach weiter.
- ✅ (2026-12-12) Außerhalb des Live-Modus sendet weder das Config-Interface noch das Tastatur/Maus-Interface beim
  Drücken von L4/R4/A Reports – es gibt keine Rohquelle für L4/R4 außer ihrer Belegung am Gamepad-Gerät.
- ❌ (2026-12-12) **Profil von außen umschalten geht nicht**: Config mit `cur_slot = 0` (sonst byte-identisch) geschrieben
  und committed → der Receiver meldet danach `cur_slot 0`, das Pad bleibt aber bei der Werkseinstellung (Profil-LED
  unverändert, L4 sendet nichts), auch nach Aus-/Einschalten. Der Wert wurde zurückgeschrieben. Die Original-Software
  hat ebenfalls nur `get…CurrentSlot`, keine Setter. Umschalten nur per Profiltaste.

## Ultimate Bluetooth: Dock im Leerlauf (2026-12-13) ✅

- Controller aus → Dock `2dc8:3109` „Ultimate Wireless Controller“ mit Config-Interface (Report `0x81` raus, `0x02` rein).
  Ist der Controller verbunden, wird der Dock zu `3106` (nur X-Input, kein HID) – dann kein Konfig-Weg unter Linux.
- Rahmen **mit Längenbyte**: `81 | n | 04 | cmd | sub | len | crc | …` (Inhalt wie beim Pro 3, um ein Byte verschoben).
- Version (cmd `0x0100`, nur lesend): Antwort `02 04 04 00 00 01 06 00 4c f0 06 00 … | 68 00 00 80 07 60` →
  Firmware `0x68` = 1.04, verbundene Pad-PID **`0x6007`**. Der Dock spricht also das Advance-Protokoll des Pro 3.
- Das Original-Programm stellt den Ultimate über dieselben DLL-Funktionen ein wie den Pro 3
  (`readUltimateBT`/`writeUltimateBT`, Makros, `WritePro2Name`, `StartConfig`) und kennt einen Leerlauf-Modus (`m_IDLE`).
- **Konfiguration lesen ✅** (`8bitdo-cli ultimate`, nur lesend): `ReadConfig(0x914)` klappt mit dem Längenbyte-Rahmen.
  Aufbau wie beim Pro 3, aber `map_key` hat **20** statt 22 Tasten (`map_key_t_Pro2`) → Map je Profil 0x54 statt 0x5C,
  alles ab den Makros liegt 0x18 früher, Gesamtgröße **0x914** (Pro 3: 0x92C).
- Stand am Testgerät (nach dem Firmware-Update): Dock-Speicher **leer** (Flags/Namen `0xFF`, `cur_slot` 6 = Werkseinstellung),
  Makro-Aufnahme-Bereich ab 0x674 mit Nullen.
- **Schreiben ✅ (Feldtest 2026-12-13):** `8bitdo-cli ultimate testprofil --apply` schreibt Profil 1 (Flag `0x20200911`,
  Name, Map-Flag + 20 Tasten, Reihenfolge A B X Y L1 R1 L2 R2 L3 R3 Select Start Screenshot/Menu Home ↑ ↓ ← → P1 P2)
  in 44-Byte-Chunks. Alle Chunks bestätigt, Zurücklesen identisch, **aber kein Ack auf Commit** (cmd 6/0x123).
  Controller eingeschaltet → verbindet über den Dock → Profiltaste → **A und B vertauscht**. Die Einstellungen im Dock
  wirken also auf den Controller.
- **R2/Home ✅:** Pro-3-Werte stimmen (R2 `0x8000`, Home `0x20000`), im Feldtest kamen R2 und Home richtig an.
- **Wo gespeichert wird ✅:** Der Dock antwortet nie auf den Commit (auch nicht mit `cmd 7 sub 1` davor wie im
  Leerlauf-Modus der Windows-Software). Nach Ab- und Anstecken liest er sich wieder leer. Trotzdem bleibt das Profil
  erhalten: Dock leer → Controller einschalten → Profiltaste → A/B weiter vertauscht. Der Dock hält den Datensatz nur
  im RAM und überträgt ihn beim Verbinden; **gespeichert wird im Controller**.
- Längenbyte korrigiert: `n` = 0x04 + 16-Byte-Header + Daten (Commit: `0x11`), wie `FUN_1040d290`. Größere Werte
  wurden für Version/Lesen/Schreiben auch angenommen.
- Folge: Lesen aus dem Dock zeigt nur, was seit dem Anstecken geschrieben wurde, nicht den Stand im Controller. ❓
  Ob es einen Weg gibt, die Controller-Konfiguration über den Dock zurückzulesen.
- Alt: Nächster Schritt war: Konfiguration lesen (nur lesend) und das Struct `custom_config_record_t` der Ultimate-Variante
  mit dem des Pro 3 vergleichen. ❓ Ob Einstellungen im Dock landen und beim Verbinden zum Controller übertragen werden.

### Ultimate BT: Dock-Weg wirkt nur einmal (2026-12-13, Feldtest) ✅/❓

- Klarer Tastentest mit `evdev`: Profil aus → rechts = B, unten = A. Profil an → rechts = A, unten = B.
  Im Controller steht also das **allererste** Testprofil (A/B getauscht), alle späteren Schreibvorgänge kamen nicht an,
  auch nicht mit korrigiertem Längenbyte, `cmd 7` 1/0 um das Schreiben (wie `Reportstate` im Leerlauf-Modus)
  und gesetztem `crc_value` (CRC-16/MODBUS über 0x914 Byte, `_ANSI_CRC_16@8`, wie die Windows-Software).
- Nach Verbinden und Trennen des Controllers liest sich der Dock **leer**, aber mit `cur_slot 0`:
  Der Dock verwirft seinen RAM-Datensatz und übernimmt nur den Status des Controllers.
- Erklärung: Beim ersten Mal war der Controller nach dem Firmware-Flash ohne Konfiguration und hat die des Docks
  übernommen. Hat er eine eigene, gewinnt sie.
- Die Windows-Software spricht den eingeschalteten Ultimate direkt an: `PID_UltimateBTRR = 0x3106` über HID.
  Unter Linux hat `0x3106` nur das XUSB-Interface (255/93/1). MS-OS-Deskriptor (`0xEE`, Vendor-Code `0x90`):
  Compat-ID nur `XUSB10`, kein Moduswechsel durch die Abfrage. `usbrr_changeXinputMode` setzt nur einen Schalter,
  der nach einem Firmware-Update ausgewertet wird.
- Gelöst über das Kabel, siehe nächster Abschnitt. Der Dock-Weg wird nicht mehr benutzt.

## Ultimate Bluetooth am Kabel: Einstellungsmodus 2dc8:6007 (2026-12-13) ✅

Quelle: Mitschnitt der „8BitDo Ultimate Software" V1 (2.16) in der Windows-VM (`captures/*_ultimate-kabel.pcapng`),
danach unter Linux nachgebaut und am Gerät geprüft (Lesen, Schreiben, Commit, Rücklesen, Tastentest).

**Umschalten (Anklopfen):** Der eingeschaltete Ultimate am Kabel (`3106`, XUSB) bekommt fünf Rüttel-Pakete
(XUSB-Ausgabe `00 08 00 <stark> <schwach> 00 00 00`) mit den Werten (1,0) (0,1) (1,1) (5,1) (0,0), **je 16 ms
Abstand**, das Ganze dreimal (Pausen 330 ms und 1,36 s). Etwa eine Sekunde später meldet er sich als `2dc8:6007`
mit einem HID-Interface (Report `0x81` raus, `0x02` rein, 64 Byte). Ohne die 16 ms Abstand passiert nichts.
Unter Linux geht das über die Force-Feedback-Schnittstelle von xpad (`EVIOCSFF`, Werte × 256), kein Treiber-Lösen
nötig: `UltimateSwitch.SendKnock`. Im Modus `6007` sendet der Controller keine Gamepad-Eingaben.

**Protokoll:** wie am Dock mit Längenbyte (`81 | n | 04 | Kopf | Nutzdaten`), aber 45-Byte-Blöcke (n = 0x3e,
füllt die 64 Byte genau). Ablauf der V1:

| Schritt | Rahmen |
|---|---|
| Hallo (Kanal 0) | `81 05 00 21 01` → Antwort `02 22 6f …` |
| Eingaben aus | cmd 7 sub 0 |
| Lesen | cmd 2, total `0x674`, je 45 Byte (V1 schickt crc `0x4f5b`, `0xffff` geht auch) |
| Schreiben | cmd 1, total `0x674`, je 45 Byte, crc = CRC-16/MODBUS **des Blocks** |
| Commit | cmd 6 sub `0x15` → Ack nach ~100 ms (Pro 3: sub `0x123`) |
| Zurück zum Gamepad | cmd 7 sub 1, dann dreimal `81 05 00 51 02` → meldet sich wieder als `3106` |

Die V1 schickt außerdem gelegentlich cmd `0x14` sub 3 (crc `0xffff`); fürs Schreiben nicht nötig.
cmd `0x100` (Version) fragt sie nicht ab.

**Datensatz `0x674` Byte:** bis zum Ende der Tastenbelegungen (`0x1DC`) gleich dem Dock-Datensatz
(`UltimateLayout`, 20 Tasten je Profil). Ab `0x1DC` folgt ein kürzerer Makro-Bereich, den das Tool unverändert
zurückschreibt. `crc_value` (`0x0C`) lässt die V1 auf `0xFFFFFFFF`.

**Werkseinstellung eines neuen Profils (V1):** Modus XInput, A/B wie beim Pro 3 (A → `0x1000`, B → `0x2000`),
X/Y **nicht** getauscht (`0x10`/`0x20`), Stern → Screenshot, P1 leer, P2 → `0x10000`, Trigger 30–100 %
(`UltimateDefaults`). Hinweis zur Beschriftung: Der Ultimate hat A rechts, B unten. Am PC zählt die Position,
deshalb wirkt die Taste mit dem Aufdruck B in der Werkseinstellung als Xbox-A.

**Im Tool:** CLI `ultimate` (umschalten, lesen, sichern, zurückschalten; `--bleiben` lässt ihn im
Einstellungsmodus für `show`/`restore`/`apply`, Ende mit `ultimate zurueck`). Oberfläche: Knopf
„Ultimate einstellen“, nach dem Speichern „Controller freigeben“; beim Schließen schaltet sie ihn zurück.
Bleibt er doch im Einstellungsmodus hängen: Kabel ziehen und wieder einstecken.

### Ultimate: Makros (2026-12-13) ✅

Mitschnitt der V1 (Makro A, B, X auf P1) und Feldtests mit eigenen Makros (Zeiten am evdev gemessen).
Anders als beim Pro 3 stehen die Makros **im Datensatz selbst**: `macro_fun[3]` ab `0x1DC`, je `0x188` Byte,
endet genau bei `0x674`. Kein EraseMacro/WriteMacro, normaler Schreibvorgang mit Commit.

| Offset in `macro_fun` | Inhalt |
|---|---|
| `0x00` | u32 flag `0x20200911` |
| `0x04` | u8 `total_cnt` (Anzahl Makros), 3 Byte Füllung |
| `0x08 + 96·i` | Eintrag i (bis 4), Aufbau wie `macro_key_record_t_Pro2` |

| Offset im Eintrag | Inhalt |
|---|---|
| `0x00` | u32 Auslöser (P1 `0x02000000`, P2 `0x04000000`) |
| `0x04` | u16 Zeit[18] in **ms**, wie lange der Schritt gehalten wird; V1 füllt leere mit `51` |
| `0x28` | u16 Tasten[18] (Bitmaske wie map_key, nur 16 Bit: kein Home/Menu/Screenshot) |
| `0x4C` | u8 Sticks[18]: links 1 hoch, 2 runter, 4 links, 8 rechts; rechts `0x10/0x20/0x40/0x80` |
| `0x5E` | u8 Anzahl Schritte, danach 1 Byte Füllung |

Gemessen: Schritt-Zeiten 20, 40, 50, 100, 200, 300 ms und Pausen (Tasten 0) 100 und 500 ms kommen exakt so
(±2 ms) am evdev an. Die Schritte folgen lückenlos aufeinander. Kein Name, keine Wiederholung.
`crc_value` (`0x0C`) setzt die V1 neu, der Controller prüft ihn aber nicht (Schreiben ohne Änderung wirkt).
Im Tool: `UltimateMacros`; Oberfläche mit Auslöser P1/P2, ohne Name/Wiederholung.

**Aufnahme:** Im Einstellungsmodus sendet der Ultimate keine Tasten; die Live-Abfrage des Pro 3
(REPORTSTATE `0xAA01`, cmd 3 sub `0x123`) bleibt unbeantwortet. Die Oberfläche gibt ihn deshalb für die
Aufnahme als Gamepad frei, liest das xpad-evdev-Gerät (`UltimateGamepad`: BTN_SOUTH→A, BTN_EAST→B,
BTN_NORTH→X, BTN_WEST→Y, Hat→Steuerkreuz, ABS_Z/RZ ≥ 64→L2/R2) und klopft danach wieder in 6007.
Aufgenommen wird damit, was der Controller nach der Belegung des aktiven Profils sendet.

**Firmware-Version (2026-12-13) ✅:** Die Antwort auf das Hallo `81 05 00 21 01` im Einstellungsmodus ist
`02 22 VV …` wie beim Dock: `VV` = Version × 100 (`0x6F` → 1.11, passt zur aufgespielten `type41_1.11.dat`).
`bcdDevice` von 3106 (`0x0114`) ist **nicht** die Firmware. Als Gamepad (3106, nur xpad) lässt sich die Version nicht abfragen.

**Trigger und Vibration (2026-12-13) ✅:** gleiche Felder wie beim Pro 3 und am Kabel wirksam. Gemessen:
linker Trigger 0–50 % meldet halb gedrückt schon fast Vollausschlag (Werte nur in 2er-Schritten, also
hochskaliert). Vibration links 1/5 gegen rechts 5/5 deutlich schwächer gespürt.

## Weitere Controller (aus der Windows-Software, 2026-12-23) ❓ ungetestet

Erkennung hinter einem Empfänger (`2dc8:310B`, von mehreren Pads geteilt): Antwort auf den Versionsbefehl `0x0100`, Pad-PID bei data[4..5].
Alle drei nutzen den Rahmen ohne Längenbyte. Bis zum Ende der Tastenbelegung (0x1F4) ist der Aufbau gleich wie beim Pro 3,
ebenso die Reihenfolge der 22 Tasten-Plätze.

| Pad | PID (Empfänger) | Größe | macro_fun | record_macro_fun | x_rumble | danach |
|---|---|---|---|---|---|---|
| Ultimate 2 Wireless | 0x6012 (0x6013) | 0x638 | – | 0x1F4 | 0x47C | Bewegung, Licht |
| Ultimate 2 Bluetooth | 0x600F (0x6011) | 0xAD0 | 0x1F4 | 0x68C | 0x914 | Bewegung, Licht |
| Arcade-Controller | 0x600B (0x600C) | 0x92C | 0x1F4 | 0x68C | 0x914 | – |

Pro 2 offen: `readPro2` in der DLL liest 0x914 Byte, die C#-Struktur hat nur 0x674; dazu PIDs 0x6003/0x6006 mit verschiedenen Rahmen.
SF30 Pro/SN30 Pro: nicht in der Geräteliste (`PID_SN30Pro` 0x207C gehört zu den Maus-Ansichten).
