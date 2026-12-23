# 8BitDo Firmware-Update: Pro 3 (`0x6009`) und Pro 3 Adapter (`0x600A`)

Rekonstruiert aus `8BitDoAdvance.dll` (Ultimate Software V2 für Windows, v1.38, x86-Debug-Build) und dem
dazugehörigen C#-Code (`AdvanceSuper/UpdatePage.xaml.cs`, `AdvanceSuper.Hid/Dinput.cs`). Die Analyse ist
rein statisch: Disassembly mit `objdump` und Namensauflösung über die Export-Tabelle bzw. `re/native/index.tsv`.
Die Hilfsskripte liegen im Scratchpad (`fwasm/dis.py`, `fwasm/fn.py`). Es wurde **nichts** an ein Gerät
gesendet. Die Header-Felder des Pro-3-Images sind an der echten Datei v2.02 (289 336 Byte) geprüft.

Konfidenz: ✅ = im Disassembly eindeutig belegt, 🟡 = plausibel abgeleitet, ❓ = offen

> ⚠️ **Gefahrenhinweis.** Alle Befehle dieses Dokuments löschen oder beschreiben Flash. Vor allem das
> Erase-Kommando `0x0004` nimmt beliebige Adressen und Längen an, und die DLL prüft sie nirgends.
> Eine falsche Adresse im Boot-Modus könnte Bootloader oder Konfiguration treffen. Diese Spezifikation
> beschreibt, was das Original tut. Sie garantiert nicht, dass ein Nachbau keinen Schaden anrichtet.
> Unbedingt in Kapitel 7 die offenen Punkte lesen.

---

## 1. Überblick

| | Pro 3 Controller | Pro 3 Adapter (Receiver) |
|---|---|---|
| App-PID | `0x6009`, über den Receiver auch `0x310B` (X-Input, `IF2`) | `0x3109` |
| Bootloader-PID | `0x3208`, Boot-PID-Abfrage liefert `0x6009` | `0x3208`, Boot-PID-Abfrage liefert `0x600A` |
| firmware_type (Server) | 86 | 87 |
| Dateiaufbau | zwei Images (`0x600E` + `0x6009`) | ein Image |
| Flash-Modus | **App-Modus** (direkt, auch per 2.4G über den Receiver) **oder** Boot-Modus | **nur Boot-Modus** |
| DLL-Zweig | `FUN_103f8c90` ab `0x103fd1e5` | ab `0x103ff972` |

Ablauf in der DLL: `JPUpdateProcessGamepad(path, pid, index)` speichert `pid` → `DAT_10c5f330` und
`index` → `DAT_10c5f388`. Danach startet `JPUpdateThread` den Worker `FUN_103f8c90` per `CreateThread`.
Den Fortschritt (0–100) liefert `getprogress()` aus `DAT_10c5f38c`, den Erfolg `getsuccess()` aus `DAT_10c56053`.
Abbrechen geht mit `closeFile()`: Es setzt `DAT_10c5605d = 1`, und die Schleifen prüfen dieses Flag. Bei
einem Fehler ruft der Worker den Callback `DAT_10c5f4bc` mit dem GBK-String „升级失败“ (Update fehlgeschlagen) auf.

---

## 2. Dateiformat `.dat`

### 2.1 Header (28 Byte = 7 × u32 LE) ✅

Die DLL liest am Dateianfang 0x1C Byte nach `DAT_10c5f334..` (Header 1). Beim Pro 3 liest sie außerdem an
Offset `0x1C + size1` noch einmal 0x1C Byte nach `DAT_10c5f350..` (Header 2).

| Offset | Feld | Verwendung in der DLL | Pro 3 v2.02, Hdr 1 | Pro 3 v2.02, Hdr 2 |
|---|---|---|---|---|
| +0x00 | `ver` | Hdr 2: wird an `saveColdeBlock1` (cmd `0xC4`) übergeben | `0x00000001` | `0x000000CA` (= 202 → v2.02) 🟡 |
| +0x04 | `addr` | Hdr 2: Startadresse für das Erase im Boot-Modus. Hdr 1: **ungenutzt** | `0x40004000` | `0x01018000` |
| +0x08 | `size` | Länge der Image-Daten | `0x00027800` (161 792) | `0x0001F200` (127 488) |
| +0x0C | `pid` | Hdr 1 muss `0x600E` sein, Hdr 2 `0x6009` (Pro 3) | `0x600E` | `0x6009` |
| +0x10..0x1B | – | ungenutzt, in v2.02 = 0 | 0 | 0 |

### 2.2 Layout

**Pro 3** (geprüft: 0x38 + 0x27800 + 0x1F200 = 0x46A38 = 289 336 = Dateigröße ✅)

```
0x00000            Header 1 (pid 0x600E, size1)
0x0001C            Image 1 (size1 Byte)  → Flash 0x40000000 + off
0x0001C+size1      Header 2 (pid 0x6009, size2)
0x00038+size1      Image 2 (size2 Byte)  → Flash (App-Modus) off  bzw. (Boot-Modus) 0x01018000 + off
```

**Adapter**: 307 228 = 0x1C + 0x4B000. Es gibt nur Header 1 und danach `size1` Byte Image. Die DLL prüft
beim Adapter **keine** PID im Header. Das Image enthält offenbar den kompletten Flash ab 0. Die ersten
`A` Byte überspringt die DLL; `A` meldet das Gerät (siehe 4.2). 🟡
Header von 1.04 (2026-12-23 gelesen ✅): `ver` = 0x68 (1.04), `addr` = `0x3000`, `size` = 0x4B000, `pid` = 0x600A, danach
8 ASCII-Zeichen (`0319284K`, Bedeutung ❓) und 4 Nullbytes. `addr` ist sehr wahrscheinlich `A`: Bei Image-Offset 0x3000
liegt ein auffällig anderer Block (Entropie 7,1 statt 7,9). 🟡

### 2.3 Lesen und Verschlüsselung ✅

- `readFile_buffer(file, off, len, buf)` und `readFile_CRC(file, off, len)` springen auf **`off + 0x1C`** und lesen
  roh. Alle Offsets, die der Worker übergibt, sind deshalb „Dateioffset − 0x1C“. Image 1 hat den
  übergebenen Offset `off`. Image 2 hat `size1 + 0x1C + off` und landet damit tatsächlich bei `0x38 + size1 + off`.
- Die DLL **entschlüsselt nichts** und macht kein XOR. Beide Images sind trotzdem hochentropisch (≈ 7,999 Bit/Byte).
  Sie sind also verschlüsselt oder komprimiert und werden so, wie sie sind, ans Gerät geschickt. Entschlüsseln
  muss das Gerät selbst. 🟡
- Das `md5`-Feld des Servers ist **kein** Integritätsschutz. C# vergleicht `MD5(dateilänge.ToString())`
  (`HttpTool.cs:141/169`, `Tools.GenerateMD5`), also nur die Länge. `startUpdate_new` prüft außerdem nur
  `fileInfo.Length == fileSize`. Ein eigenes Tool sollte daher selbst prüfen: Größe = Summe aus Headern und Images, PIDs.

---

## 3. HID-Transport

### 3.1 Interface und Handles ✅/🟡

Vor dem Flashen öffnet C# mit `SHid.open_Hid(j)` → `Open_Hid(index)` das Gerät aus der DLL-Geräteliste.
`Open_Hid` öffnet **denselben Pfad zweimal**: einmal `GENERIC_WRITE` (→ `0x10c63a10`) und einmal
`GENERIC_READ` mit `FILE_FLAG_OVERLAPPED` (→ `0x10c63a14`). Der Worker übernimmt diese Handles über
`Open_WriteUpdateHid1`/`Open_ReadUpdateHid1` (beide liefern nur die Globals zurück) als `DAT_10c56048`/`DAT_10c56044`.
`Close_Hid_DLL` ruft vorher fälschlich `DeleteFileW` auf den Gerätepfad auf, die Handles bleiben also offen.

Damit ist das Update-Interface **dasselbe Config-Interface wie in `PROTOCOL.md`**: Output-Report `0x81`, Input-Report `0x02`.
`0x310B` wird nur mit Usage-Page `0xFF7A` / Usage 1 in die Liste aufgenommen (IF2). Für `0x3208` gibt es in der
Enumeration (`FUN_10441290`) offenbar keine Usage-Prüfung. ❓ Den Report-Deskriptor des Bootloaders kennen wir nicht.
Linux-Empfehlung: den hidraw-Knoten wählen, dessen Deskriptor `85 81` enthält, und beim Bootloader den Deskriptor vorher ausgeben.

### 3.2 Schreiben und Lesen ✅

- `WriteUpdateHid_reportID(h, data, rid, n)`: Puffer = `[rid] + data[0..n-1]`, dann `WriteFile(n+1)`.
  Unter Linux entspricht das `write(fd, [rid, data…])` mit n+1 Byte.
- `ReadUpdateHid(h, buf, n)`: overlapped `ReadFile(n+1)` und `WaitForSingleObject` mit **3000 ms**. Bei Timeout `CancelIo`.
  Gibt **0 bei Erfolg** zurück und kopiert die Bytes 1..n, also **ohne Report-ID-Byte**, nach `buf`.
  Im Folgenden heißt dieser Puffer `r[]`. In einem Linux-`read()`-Puffer mit Report-ID gilt `raw[i] = r[i-1]`.
- Gelesen wird einfach der nächste Input-Report. Es gibt keinen Filter auf Report-ID oder Kommando.

### 3.3 Paket (Update-Kanal `0x05`) ✅

Der Aufbau ist derselbe wie beim Config-Frame (`0x04`) aus `PROTOCOL.md`, nur mit Kanal `0x05`.
Offsets beziehen sich auf die Nutzdaten nach der Report-ID:

| Off | Größe | Feld |
|---|---|---|
| 0 | 1 | `0x05`. In `Generate…`: `0x06`, falls `DAT_10c56051` gesetzt ist (nur Ultimate 2 „wireless update“). `0x45`/`0x85`/`0x5E` nur bei PIDs `0x2060`/`0x2062`. **Für Pro 3 und Adapter immer `0x05`** |
| 1 | 2 | `cmd` (LE) |
| 3 | 2 | `sub` (LE), obere Hälfte des Kommando-Dwords |
| 5 | 2 | `len` = Anzahl Datenbytes |
| 7 | 2 | `crc` = CRC16 über die Datenbytes (nur wenn Daten vorhanden sind, sonst bleibt der Wert aus `len`.hi = 0) |
| 9 | 4 | `param` (LE) |
| 13 | 4 | `addr` (LE) |
| 17 | ≤ 46 | Daten (Puffer insgesamt 64 Byte, Rest 0) |

Bytes 5..8 bilden technisch ein u32: `(crc16 << 16) | len`. Den CRC fügt `Generate_BootCmdPacketupdate`
(`0x10412e20`) nur ein, wenn `DAT_10c5f4a0 == 0` ist. Der Worker setzt das Flag am Anfang auf 0.
`…Packetupdate1` und `…Packetupdate2` setzen den CRC immer. `readBootCRC2` baut sein Paket selbst und lässt
den CRC weg (`len` = 0x14, CRC-Feld = 0).

**CRC16** (`FUN_1040efc0`) ✅: CRC-16/MODBUS. Reflektiert, Polynom 0x8005 (Tabelle `{0x0000, 0xA001}`),
Startwert 0xFFFF, kein XorOut. Bitweise, LSB zuerst. Testvektoren (selbst berechnet):
`"123456789"` → `0x4B37`, 46 × `0x00` → `0x14CF`, Bytes `00 01 … 2D` (46 Byte) → `0x7CED`, 20 × `0xCC` → `0x3D9E`.

### 3.4 Senden mit Antwort: die drei Generatoren ✅

Jeder Versuch: Paket schreiben, einen Report lesen, auswerten. Bei Misserfolg folgen `Sleep(100)` und der nächste
Versuch, **maximal 3 Versuche**. Ob der Boot-Modus gilt, entscheidet jeweils `currentbootpid(index, pid)`:
Das ist der Fall, wenn das Gerät an `index` mit der PID `0x3208` enumeriert ist.

| | App-Modus (`currentpid`: PID `0x6009` oder `0x310B`) | Boot-Modus (PID `0x3208`) |
|---|---|---|
| Schreiben | Report `0x81`, **63** Datenbytes (`[81]+r[0..62]`, 64 Byte gesamt) | Report `0x81`, **64** Datenbytes (65 Byte gesamt) |
| Lesen | 64 + 1 Byte | 64 + 1 Byte |
| `Generate…` (`0x10412e20`) | OK, wenn `(r[0] & 5) == 5`, `r[1..2] == 0` und `r[3..4] == cmd`. Status `1` + Echo → **Fehler** | OK, wenn `r[0] == 5`, Status (`r[1..2]`) **0 oder 1** und Echo `r[3..4]`. Alternativ `r[1] == 5`, Status `r[2..3]` ∈ {0,1}, Echo `r[4..5]`. **Status 1 zählt im Boot-Modus als Erfolg!** |
| `…Packetupdate1` (`0x10411ac0`, nur `readBootCRC`) | immer App-Modus: `(r[0] & 0x0F) == 5`, Status 0, Echo | – |
| `…Packetupdate2` (`0x10411ed0`, nur `initOldDevice`) | wie `Generate`, App-Zweig | nur die Variante `r[1] == 5`, Status `r[2..3] == 0`, Echo `r[4..5]`. Kopiert 16 Byte ab `r[0x12]` |

Antwortdaten liegen ab `r[0x11]` (bzw. `r[0x12]` bei der Variante mit einem Byte Versatz), ihre Länge steht in `r[5..6]`.

Der Bootloader `0x3208` antwortet anscheinend mit **einem zusätzlichen Byte vor `0x05`**. Darauf deuten
`getBOOTPID`, die C#-Abfrage, `eraseBootFlash1`, `readBootCRC2` und `Packetupdate2` hin, die alle
`r[1] == 5` / Echo `r[4]` / Daten ab `r[0x12]` erwarten. Das ist ❓ und muss am Gerät bestätigt werden.

---

## 4. Kommandos (Update-Kanal)

| cmd | sub | Name (DLL) | len / param / addr | Daten | Antwort |
|---|---|---|---|---|---|
| `0x0003` | 0 | `writeFirmware1/2` | n ≤ 0x2E (+CRC) / Gesamtgröße des Images / Zieladresse | n Byte Image | Status |
| `0x0004` | 0 | `eraseBootFlash`, `eraseBootFlash1` | 0 / **Länge** / **Startadresse** | – | Status |
| `0x0007` | 0 | `reset` | 8 / 8 / 0 | – (`len` = 8, ohne Daten und ohne CRC) | Rückgabe wird ignoriert |
| `0x0008` | 0 | Boot-PID abfragen (`getBOOTPID`, C# `readBootPID`) | 2 / 2 / 0 | – | Daten `[0..1]` = Ziel-PID (`0x6009`/`0x600A`) |
| `0x00C1` | 0 | `initOldDevice` (Adapter) | 0/0/0 | – | 16 Byte Geräteinfo (siehe 4.2) |
| `0x00C1` | `0x8000` | `initDevice1` (Pro 3, vor Image 1) | 0/0/0 | – | Status |
| `0x00C2` | 0 | `SaveHead4K` (Adapter) | 0/0/0 | – | Status |
| `0x00C3` | 0 | `readBootCRC` (Pro 3, App-Modus) | 0x0C (+CRC) / 0x0C / 0 | `{addr u32, len u32, len u32}` | Daten `[0..1]` = CRC16 des Flash-Bereichs |
| `0x00C3` | 0 | `readBootCRC2` (Adapter) | 0x14 (**ohne CRC**) / 0x14 / 0 | `{0, 0x1000, 0, sum32, n}` | Status, `r[0x12..0x13]` = CRC16 |
| `0x00C4` | 0 | `saveColdeBlock1` (Pro 3) | 8 (+CRC) / 8 / 0 | `{size2 u32, hdr2.ver u32}` | Status |

Auf dem **Config-Kanal** (`0x04`, Report `0x81`, 63 Byte):

| Frame (Nutzdaten nach `0x81`) | Zweck |
|---|---|
| `04 07 00 00 00 …` | `SwitchReportUpdate` (Pro 3, App-Modus): cmd 7, sub 0 = Input-Reports anhalten. Gilt als erfolgreich, wenn `r[0] == 4`, `r[1] == 4` und `r[3] == 7` |
| `04 0C 00 …` | `DinputBoot6` (C#): **Adapter in den Bootloader springen lassen** (bis zu 5 Schreibversuche, ohne Antwort) |
| `04 00 01 …` | `getRR_CMD` = Version (cmd `0x0100`): `raw[22..23]` = `0x600A` (Adapter) bzw. `0x6009` (Pad) |

### 4.1 Pro 3 Controller (`0x6009`) – Ablauf ✅

Vorbedingung: `currentpid` oder `currentbootpid` ist wahr. Header 2 wird gelesen, und `hdr2.pid` muss
`0x6009` sein. Stimmt die PID nicht, endet der Worker **still**: kein Fehler-Callback und kein Erfolg.
Image 1 wird nur geflasht, wenn `hdr1.pid == 0x600E` ist. Sonst fehlen auch `0xC4` und `reset`.

**A) App-Modus** (Gerät läuft als `0x6009` oder `0x310B`; schreiben 63 Byte, Antwort `&5`):

1. `SwitchReportUpdate` (`81 04 07 00 …`). ⚠️ Bei einem Lese-Timeout wird der Retry-Zähler **nicht**
   heruntergezählt. Ohne passende Antwort wartet das Original also endlos (Versuche im 3-s-Takt).
2. Image 2 (`0x6009`) in 4-KiB-Blöcken. `off` = 0, 0x1000, … bis `size2`:
   - `readBootCRC`: Daten `{off, 0x1000, 0x1000}`. Dann CRC16 der Datei über **0x1000 Byte** ab Dateioffset `0x38+size1+off`
     vergleichen. Der lokale Puffer ist immer 0x1000 Byte groß, beim letzten Teilblock also mit Stack-Müll `0xCC` aufgefüllt.
   - Gleich → Block überspringen (differentielles Update).
   - Ungleich → `erase(addr=off, len=0x1000)`, dann `writeFirmware1` für `min(0x1000, rest)` Byte
     in Häppchen zu 0x2E. Im Block sind das 89 × 46 + 1 × 2 Byte, `addr = off + i`, `param = size2`.
   - Fortschritt = `off·100 / (size1+size2)`.
3. `initDevice1` (cmd `0xC1`, sub `0x8000`), danach **`Sleep(1000)`**.
4. `erase(addr=0x40000000, len=size1)` als **ein** Kommando.
5. Image 1 (`0x600E`) in 0x1000-Blöcken, jeweils in 0x2E-Häppchen: `addr = 0x40000000 + off`,
   `param = size1`, Daten aus Dateioffset `0x1C + off`. Diesmal **ohne** CRC-Skip.
6. `saveColdeBlock1` (cmd `0xC4`, Daten `size2`, `hdr2.ver`).
7. `Close_Hid` (wirkungslos), danach `reset` (cmd 7). Erfolg wird gesetzt, bevor `reset` geschickt wird.

**B) Boot-Modus** (Gerät `0x3208`, Boot-PID `0x6009`; schreiben 64 Byte):

1. `erase(addr=hdr2.addr (0x01018000), len=size2)`.
2. Image 2 in 0x1000-Blöcken (0x2E-Häppchen) nach `addr = 0x01018000 + off`, `param = size2`. Kein CRC-Vergleich.
3. Wenn `hdr1.pid == 0x600E`: `erase(0x40000000, size1)`, danach Image 1 in 0x2E-Schritten nach
   `0x40000000 + off`, `param = size1`. Kein `initDevice1`.
4. `saveColdeBlock1`, `reset`, `Close_Hid`.

Im App-Modus sind die Adressen für Image 2 also **relativ** (ab 0), im Boot-Modus absolut ab `0x01018000`.
Vermutung: Im App-Modus schreibt das Gerät in einen Download-Slot, und erst nach `0xC4`/`reset` kopiert der
Bootloader das Image. 🟡 `hdr1.addr = 0x40004000` wird **nicht** benutzt, die DLL nimmt die Konstante
`DAT_10c4c038 = 0x40000000`. ❓

### 4.2 Pro 3 Adapter (`0x600A`) – Ablauf ✅

Den Sprung in den Bootloader erledigt **C#**, nicht die DLL. Die DLL verlangt `currentbootpid`, sonst kommt
sofort der Fehler-Callback.

0. App-Modus `0x3109`: Mit `getRR_CMD` die Version prüfen (`raw[22..23] == 0x600A`). Danach `jumpBoot()` →
   `DinputBoot6` → `81 04 0C 00 …` (63 Byte). Das Gerät meldet sich neu als `0x3208`. C# fragt dann mit
   `81 05 08 00 00 00 02 00 00 00 02 …` (64 Byte) die Boot-PID ab. Erwartet wird `raw[2] == 5`, `raw[5] == 8` und
   `raw[19..20] == 0x600A` (C#-Indizes 1/4/18 nach dem entfernten Report-ID-Byte). Erst dann startet `JPUpdateProcessGamepad`.
1. `initOldDevice` (cmd `0xC1`, sub 0, über `Packetupdate2`). Antwort 16 Byte: `A = u32[0]` (Beginn der App,
   übersprungener Bootloader-Bereich), `u32[1]` und `u32[2]` werden nicht benutzt, `B = u32[3]` (Erase-Blockgröße).
2. `n = size1 − A`. Für `i = 0 … ceil(n/B)−1`: `eraseBootFlash1(addr=i·B, len=B)`.
   ⚠️ **Report-ID 0**, 64 Byte: Unter Windows wird `[00]` geschickt, also gehen die Nutzdaten ohne Report-ID ans Gerät.
   Erfolg: `r[1] == 5`, `r[2..3] == 0`, `r[4..5] == 4`. Die Schleife hat **kein wirksames Limit** (der Zähler
   wird nie verringert) und wiederholt endlos.
3. `Cal_Crc`: Prüfsumme `sum32` = Summe der u32-LE-Wörter (mod 2³²) über `floor(n/4)` Wörter ab Dateioffset `A + 0x1C`.
4. Schreiben: `off` = 0 … n in Schritten von 0x2E. `writeFirmware2` → cmd 3, `addr = off` (relativ),
   `len = min(0x2E, n−off)` + CRC, Daten aus Dateioffset `A + off + 0x1C`. `param = DAT_10c5f358`:
   Das ist die Größe aus Header 2, die beim Adapter **nie gelesen** wird, also praktisch 0 oder ein Restwert. ❓
   Fortschritt = `off·100/n`.
5. `SaveHead4K` (cmd `0xC2`). 🟡 Vermutlich wird der erste 4-KiB-Sektor (Header/Vektortabelle) erst jetzt
   festgeschrieben, damit ein Abbruch die App ungültig, den Bootloader aber intakt lässt.
6. `readBootCRC2` (cmd `0xC3`, Report-ID 0, `len` = 0x14 ohne CRC, `param` = 0x14, `addr` = 0, Daten
   `{0, 0x1000, 0, sum32, n}`). Endlose Wiederholung, bis Status 0 und Echo `0xC3` kommen.
   **Bug:** Die DLL vergleicht `r[0x12..0x13]` mit dem CRC16 von 20 Stack-Bytes `0xCC` (= `0x3D9E`), nicht mit
   Dateidaten. Sie meldet Erfolg, wenn die Werte **ungleich** sind. Die eigentliche Prüfung macht also das Gerät,
   und die DLL wertet praktisch nur „Status 0“ aus.
7. `Close_Hid`, `reset` (cmd 7). Erfolgs-Flag setzen.

**Trockenlauf (2026-12-23):** `Pro3AdapterFlasher` bildet diesen Ablauf nach, bisher nur gegen `SimulatedPro3Adapter`
(`fw receiver DATEI`). Das zeigt nur, dass der Ablauf in sich stimmt, nicht dass ein echter Receiver ihn annimmt.
Abweichungen vom Original: keine endlosen Wiederholungen, Boot-PID und `A`/`B` werden vor dem ersten Löschen geprüft.
Zusätzlich muss `A` zur Adresse im Dateikopf passen (1.04: 0x3000). `B` = 0x1000 im Simulator ist eine Annahme.
Mit der echten Datei 1.04 läuft der Trockenlauf durch. Geschrieben wurde am Gerät noch nichts.

---

## 5. Wartezeiten und Wiederholungen ✅

| Stelle | Wert |
|---|---|
| Lese-Timeout pro Antwort | 3000 ms (`ReadUpdateHid`) |
| `Generate*`-Versuche | 3, dazwischen `Sleep(100)` |
| `SwitchReportUpdate` | 3 Versuche nur bei Schreibfehlern, bei Lesefehlern endlos |
| `eraseBootFlash1`, `readBootCRC2` (Adapter) | Startwert 10, wird aber nie verringert → endlos |
| nach `initDevice1` (Pro 3, App-Modus) | `Sleep(1000)` |
| `writeFirmware*` | bricht beim ersten fehlgeschlagenen Häppchen ab (nach den 3 Generate-Versuchen) |

## 6. Fehlerfälle, Abbruch, Recovery

- Jeder fehlgeschlagene Schritt springt in denselben Pfad: Thread-Handle schließen, Callback „升级失败“, Ende.
  Den Bootloader verlässt das Gerät dann **nicht**, es wird kein Reset geschickt.
- Pro 3: Der Boot-Modus-Pfad (`0x3208` + Boot-PID `0x6009`) ist vollständig implementiert, und C# startet ihn
  direkt, wenn das Pad als `0x3208` auftaucht. 🟡 Ein abgebrochenes Update lässt sich also vermutlich im Bootloader
  wiederholen. Einen Sprungbefehl in den Bootloader schickt die Software für den Pro 3 **nicht**. Wie man das Pad
  manuell dorthin bringt (Tastenkombination?), ist ❓.
- Adapter: Geflasht wird nur im Bootloader. Der Bootloader-Bereich (`< A`) wird nie adressiert, da alle Adressen relativ sind.
  🟡 Nach einem Abbruch sollte der Adapter wieder als `0x3208` erscheinen. C# erkennt ihn dann über die Boot-PID-Abfrage und startet neu.
- **Gefährlich:** Wer absolute statt relative Adressen sendet oder `A`/`B` falsch liest, kann den Bootloader löschen.
  Beim Pro 3 im Boot-Modus sind die Adressen absolut (`0x01018000`, `0x40000000`). Erase-Länge und -Adresse
  kommen dort unverändert aus der Datei, also immer gegen Plausibilitätsgrenzen prüfen.

## 6a. Am Gerät bestätigt (Pro 3 per Kabel, Firmware 2.00, 5.12.2026, nur lesend)

| Befehl | Gesendet | Antwort (hidraw, mit Report-ID) | Ergebnis |
|---|---|---|---|
| Report-Pause (Config-Kanal cmd 7) | `81 04 07 00 …` | `02 04 04 00 07 00 …` | ✅ antwortet, `r[0]=4, r[1]=4, r[3]=7` wie in der DLL erwartet. Offene Frage 2 ist damit beantwortet. |
| CRC Block 0 (`0xC3`, App-Modus) | `81 05 C3 00 00 00 0C 00 74 06 0C 00 00 00 00 00 00 00 00 00 00 00 00 10 00 00 00 10 …` | `02 05 00 00 C3 00 02 00 … ` Daten ab `r[0x11]` = `7C 4F` | ✅ Status 0, Echo `0xC3`, CRC `0x4F7C`. Die Datei 2.02 hat für Block 0 `0x0EF4`, also wird dieser Block geschrieben |

**Bootloader (L1 + R1 + Start beim Einstecken, LED blinkt rot):** Der Controller erscheint als `2dc8:3208` „8BitDo Boot“.
Report-Deskriptor `05 8C 09 01 A1 01 09 03 15 00 26 FF 00 75 08 95 40 81 02 09 04 15 00 26 FF 00 75 08 95 40 91 02 C0`:
Vendor-Page `0xFF8C`, **keine Report-IDs**, 64 Byte rein, 64 Byte raus. Unter Linux schreibt man daher `00` + 64 Byte Nutzdaten.
Das führende `00` entfernt der Kernel. Mit `81` davor (65 Byte) kommt **keine** Antwort. Die Antwort beginnt mit `00 05 …`,
das ist der „Versatz um ein Byte“ aus §3.4. Boot-PID-Abfrage `05 08 00 00 00 02 00 00 00 02 …` →
`00 05 00 00 08 00 04 00 03 A6 04 00 … [0x12] 09 60 00 00`: Status 0, Echo 8, Ziel-PID **0x6009** ✅.
Den Zustand verlässt man durch Kabel ziehen und Aus- und Einschalten. Offene Frage 1 ist damit beantwortet.

Der Version-Befehl (`0x0100`) meldet per Kabel `Pad-PID 0x6009` und Firmware 2.00. Über den Receiver meldet er dagegen dessen eigene Version (1.01).

## 7. Offene Fragen

| # | Frage | Konfidenz der jetzigen Annahme |
|---|---|---|
| 1 | Report-Deskriptor des Bootloaders `0x3208`: Gibt es nummerierte Reports? Woher kommt das zusätzliche Byte vor `0x05` in den Antworten? Warum funktionieren dort Report-ID `0x81` **und** `0x00`? | ❓ niedrig. Vor jedem Schreibzugriff mit usbmon/Deskriptor am Gerät klären |
| 2 | Antwortet `SwitchReportUpdate` (cmd 7 auf Kanal 4) wirklich? Laut PROTOCOL.md kommt auf cmd 7 keine Antwort, die DLL wartet aber auf eine | ❓ mittel |
| 3 | Bedeutung von `hdr1.addr = 0x40004000` gegenüber der hart kodierten Konstante `0x40000000` | ❓ |
| 4 | Was ist das `0x600E`-Image (Zweit-MCU, Ressourcen)? Was bewirkt `0xC1`/`0x8000`? | 🟡 Interpretation |
| 5 | App-Modus über den Receiver (`0x310B`): Leitet der Receiver alles 1:1 ans Pad weiter, und ist der CRC-Skip dafür gedacht? | 🟡 der Code lässt es zu (`currentpid` akzeptiert `0x310B`) |
| 6 | Adapter `param` bei cmd 3 (Restwert `DAT_10c5f358`): Ignoriert das Gerät das Feld? | ❓, 0 senden ist plausibel |
| 7 | `initOldDevice`-Felder `u32[1]` und `u32[2]`, echte Werte von `A` und `B` | ❓ am Gerät lesen (nur lesend, cmd `0xC1`) |
| 8 | Verifikation: Beim Pro 3 gibt es nach dem Schreiben **keine** Rücklese-Prüfung (nur den CRC-Skip davor), beim Adapter nur die geräteseitige Prüfung über `0xC3` | ✅ statisch belegt |
| 9 | Byte 0 `0x06` (`DAT_10c56051`) kann bei Pro 3/Adapter nur durch einen hängengebliebenen Zustand aus einem Ultimate-2-Update auftreten | 🟡 |
| 10 | Was passiert, wenn das Gerät bei `reset` sofort neu startet? Die DLL wartet bis zu 3 × 3 s und ignoriert das Ergebnis | ✅ |

---

# 8BitDo Ultimate Bluetooth (`0x6007`) und Dock (`0x3106`/`0x6008`)

Statisch rekonstruiert wie oben (`objdump` + Ghidra-Dekompilat der Funktionsbäume ab `0x1045a6a0` und `0x10457250`,
Ablage im Scratchpad unter `ultbt/`, `ultbt2/`, `ultbt3/`). Es wurde **nichts** an ein Gerät gesendet. Die beiden
Firmware-Dateien (`type41_1.11.dat`, `type42_1.04.dat`) wurden nur gelesen.

> ⚠️ **Kurzfassung vorweg:** Dieser Pfad hat mit dem Pro-3-Protokoll (Kanal `0x05`, CRC-16, Adressen pro Paket)
> **nichts** zu tun. Es ist das alte 8BitDo-„FirmwareUpdaterTools“-Protokoll (Quellpfad in den Log-Strings:
> `advance-super\8BitDoFirmwareUpdaterTools\updateDlg.cpp`). Es ist praktisch identisch mit dem, was fwupd im
> Plugin `ebitdo` implementiert (gleiche Kommando-Nummern, gleicher Header, gleiche Key-Tabelle in Teilen) 🟡.
> Geflasht wird **nur im Bootloader**, und der Bootloader ist ein HID-Gerät.

## U1. Welcher Pfad? ✅

| | Controller | Dock / 2.4G-Adapter |
|---|---|---|
| C#-Konstante | `PID_UltimateBT` = `0x6007` | `PID_UltimateBTRR` = `0x3106` |
| firmware_type (Server) | 41 | 42 |
| Header-PID in der Datei | `0x6007` | **`0x6008`** (nicht `0x3106`) |
| `startUpdate_new()` | in keiner `JPUpdateProcessGamepad`-Liste → `else` → `dll_updateGampeWithFile(path, device_check_temp)` | ebenso |
| DLL | Export `updateGampeWithFile` (`0x1045a6a0`) → Worker `FUN_10457250` („UsbUpdateProcess“) | ebenso |

Weitere C#-Details:

- `SHid.findUltimateDevice()` überschreibt `PID_UltimateBT` mit `0x3106`, sobald `FindHid(0x2DC8, 0x3106)` etwas findet.
  Danach liefert `getType()` auch für das Dock **41**, weil die 41-Abfrage zuerst kommt. Im Boot-Fall ist die
  42-Abfrage (`BootPID == PID_UltimateBTRR`) toter Code, weil die Zeile davor für beide PIDs schon 41 zurückgibt.
  Ob der Server für das Dock je Typ 42 bekommt, hängt also von der Reihenfolge ab. 🟡 Ein eigenes Tool sollte
  Datei und Gerät selbst zuordnen: Controller ↔ Header-PID `0x6007`, Dock ↔ `0x6008`.
- `update()` startet `startUpdate_new` **sofort** nur, wenn das gewählte Gerät schon eine Bootloader-PID hat
  (u. a. `0x3208`, `0x5750`). Für `0x6007`/`0x3106` im Normalbetrieb geht es stattdessen in `jumpBoot()` (siehe U3).
  Für die Ultimate-BT-PIDs gibt es in `RefreshView1()` **keinen** Zweig, der nach dem Sprung automatisch weitermacht.
  Der Benutzer startet das Update danach also erneut mit dem Gerät im Bootloader. 🟡
- Dateiprüfung in C#: nur `fileInfo.Length == fileSize` (wie beim Pro 3).
- Fortschritt: `updateProgress()` pollt `dll_getProgress()` (→ `this+0x1C8` im Update-Objekt). Erfolg = Wert 100.

## U2. Voraussetzung in der DLL: Gerät muss im Bootloader sein ✅

`FUN_10457250` macht nur weiter, wenn VID/PID des Geräts am übergebenen Index (`DAT_10c63da0`/`DAT_10c63d9c`)
in dieser Liste steht (`FUN_10450060`):

| VID:PID | Bemerkung |
|---|---|
| `0483:5750`, `2DC8:5750` | klassischer 8BitDo-/STM-Bootloader (auch in fwupd `ebitdo`) |
| `0483:5760` | |
| `2DC8:3206`, `2DC8:3002`, `2DC8:3007` | |
| `2DC8:3208` | Sonderfall, siehe U6 |

Sonst kehrt der Worker sofort zurück, ohne Fehlermeldung. `0x6007` und `0x3106` selbst werden **nie** direkt geflasht.

Danach: `Open_Hid(index)` (dieselbe Funktion wie beim Pro 3: zwei Handles auf denselben HID-Pfad, Write
`DAT_10c63a10`, Read overlapped `DAT_10c63a14`).

## U3. Sprung in den Bootloader (C#, `jumpBoot()`) ✅/❓

`jumpBoot()` startet drei Threads im Abstand von je 200 ms. Jeder prüft selbst, ob das gewählte Gerät zu ihm passt:

| Thread | Bedingung | gesendete Bytes | Weg |
|---|---|---|---|
| `switchBoot` | Gerät im Switch-Modus (`findSwitch`) | `01 66 AA 00 50 01` | `writeSwitch` (Nintendo-Protokoll), 5 Versuche |
| `dinputBoot` → `DinputBoot(VID, PID_Current)` | gewähltes Gerät hat `PID_Current` | `05 00 50 01 00 00` | `WriteHid(…, 8)`, 5 Versuche ❓ (8-Byte-Write; unter Windows bei 64-Byte-Reports vermutlich wirkungslos) |
| `dinputBoot` → **`DinputNewBoot(0x2DC8, PID_UltimateBT)`** | gewähltes Gerät = `0x6007` (bzw. `0x3106` nach dem Tausch oben) | **`81 05 00 51 00 00 … 00`** (64 Byte gesamt) | `WriteHidAdvance`: roh, Byte 0 = Report-ID `0x81`, 5 Versuche, keine Antwort erwartet |
| `DS4Boot` | nur `054C:05C4` | – | irrelevant |

`DinputNewBoot` ist der eigentliche Sprungbefehl für die Ultimate BT. Im Stil dieses Protokolls (U5) gelesen:
`pkt_len = 5`, `type = 0`, `subtype = 0x51`, Rest 0. Die Vorlage `changeDinput_CMD` hat an Offset 4 eine `02`,
die vor dem Senden auf `00` gesetzt wird. 🟡 Das Kommando geht über das **Config-Interface mit Report `0x81`** aus
`PROTOCOL.md`. Es braucht also einen beschreibbaren HID-Zugang zum Gerät im Normalbetrieb.

**Konsequenz für Linux:** Im Zustand „`2dc8:3106`, ein Interface, Klasse 255/93/1 (X-Input, `xpad`)“ gibt es
**keinen** HID-Knoten. `0x51` lässt sich dann nicht über hidraw schicken. Die Original-Software kennt keinen
anderen Weg: keinen Vendor-Control-Transfer, keine WinUSB-/libusb-Importe (Importe der DLL: nur `HID.DLL`,
`SETUPAPI`, `WS2_32` für einen TCP-Debugpfad). Also entweder

1. das Gerät in einen Modus bringen, in dem es ein HID-Interface mit Report `0x81` hat (D-Input/Switch/Kabel als `0x6007`) ❓, oder
2. den Bootloader per Tastenkombination/Knopf beim Einstecken starten (steht nicht im Code, nur in den Anleitungen von 8BitDo) ❓.

Ob `0x3106` unter Windows einen beschreibbaren HID-Zugang hat, ist statisch nicht zu klären. Die X-Input-HID-Sammlung,
die Windows für XUSB-Geräte anlegt, hat keinen Vendor-Output-Report. ❓

## U4. Transport im Bootloader ✅

Welcher Rahmen gilt, entscheidet das globale `DAT_10c63a08`. Es ist **1 nur bei `2DC8:3208`** (gesetzt in der
Enumeration `FUN_10441290` und in `FUN_10458490`), sonst 0.

| | `a08 = 0` (alle Boot-PIDs außer `0x3208`) | `a08 = 1` (`0x3208`) |
|---|---|---|
| Schreiben (`WriteHid`, `0x10448990`) | `WriteFile` 65 Byte: `[00] + buf[0..63]` → **Report-ID 0**, 64 Datenbytes | `WriteHid_reportID(buf, 0x81, 64)` → `[81] + buf[0..63]` |
| Lesen (`ReadHid`, `0x10446bc0`) | `ReadFile` 65 Byte, Report-ID-Byte wird verworfen, 64 Byte nach `r[]` | gleich |
| Lese-Timeout | **300 ms** (nicht 3000 ms wie beim Pro 3) | gleich |

Linux (hidraw): Schreiben = `write(fd, [0x00] + 64 Byte)`. Lesen liefert bei Geräten **ohne** nummerierte Reports
direkt die 64 Datenbytes ohne führendes Byte. Bei `0x3208` (nummeriert) kommt die Report-ID mit. ❓ Den
Report-Deskriptor des jeweiligen Bootloaders (Report-Größe 64? IDs?) vor dem ersten Schreiben lesen.

## U5. Paketformat („ebitdo“) ✅

Gilt für Anfragen **und** Antworten. Offsets im 64-Byte-Puffer `buf` (ohne Report-ID):

| Off | Größe | Feld |
|---|---|---|
| 0 | 1 | `pkt_len` = Anzahl der folgenden gültigen Bytes |
| 1 | 1 | `type` = `0x00` |
| 2 | 1 | `subtype` (Kommando) |
| 3 | 2 | `cmd_len` (LE) = 1 ohne Nutzdaten, sonst `payload_len + 3` |
| 5 | 1 | `cmd` (Unterkommando) |
| 6 | 2 | `payload_len` (LE), nur wenn Nutzdaten vorhanden |
| 8 | n | Nutzdaten |

Kein CRC, keine Adresse, keine Gesamtgröße im Paket. Die Bytes hinter `pkt_len` werden nicht gelöscht, außer
bei den einfachen Kommandos (`FUN_10454d90` macht `memset` auf 0). Dort stehen also Reste des vorigen Pakets.
Ein Nachbau sollte mit Nullen auffüllen. 🟡

**Subtypes / Kommandos**

| Bytes (`buf[0..]`) | Name (fwupd-Name in Klammern, 🟡) | Richtung | Verwendung |
|---|---|---|---|
| `05 00 1A 01 00 00` | GET_VERIFICATION_ID | → | Start, nur lesend |
| `05 00 1D 01 00 00` | TRANSFER_TIMEOUT | → | nach jedem Lese-Timeout im Hauptloop |
| `05 00 16 01 00 04` | UPDATE_FIRMWARE_DATA / FW_GET_VERSION | → | nach dem Transfer (U7), nur lesend |
| `23 00 16 1F 00 01 1C 00` + 28 B | … / FW_UPDATE_HEADER | → | Header, nur bei `a08 = 0` |
| `27 00 16 23 00 00 20 00` + 32 B | … / FW_UPDATE_DATA | → | ein Daten-Chunk |
| `13 00 16 0F 00 06 0C 00` + 12 B | … / FW_SET_ENCODE_ID | → | nach dem letzten Chunk |
| `05 00 16 01 00 02` | … / FW_UPDATE_OK | → | Abschluss |
| `…  00 19 …` | VERIFICATION_ID | ← | Antwort auf `0x1A` |
| `…  00 16 xx xx 14` | ACK | ← | treibt die Zustandsmaschine |
| `…  00 16 xx xx 15` / `18` | NAK / TRANSFER_ABORT | ← | Abbruch |
| `0C 00 16 xx xx 04 lo hi v0 v1` | Versionsantwort | ← | `version = buf[8] | buf[9]<<8` |

Die DLL prüft bei Antworten nur `buf[1] == 0` und `buf[2]` (Subtype). Den ACK-Code liest sie aus `buf[5]`.

Daten-Chunks: Datei-`Read(32)`, also **32 Byte Nutzdaten → 39 Byte Paket → genau ein Report**. Die DLL kann zwar
in 39-Byte-Fragmente zerlegen, bricht aber nach dem ersten **erfolgreichen** `WriteFile` ab (Logikfehler). Mehr als
32 Byte pro Chunk darf ein Nachbau also nie schicken. ✅

## U6. Ablauf in `FUN_10457250` ✅

Zustand im Update-Objekt: `S = this+0x1BC`, gesendete Bytes `sent = this+0xCC`, Fertig-Flag `this+4`.

1. Wenn `0x3208`: `S = 2`.
2. **GET_VERIFICATION_ID** senden. Danach eine Laufzeit-Korrektur der Key-Tabelle (`FUN_10451c80`, siehe U8).
3. `ReadHid` in einer Schleife, bis eine Antwort kommt. Bei jedem Timeout (300 ms) wird `0x1A` erneut gesendet.
   **Ohne Limit.**
4. Antwort `buf[2] == 0x19` (`FUN_10452c90` → `FUN_10457770`):
   - Seriennummer: `s0 = u32 buf[5..8]`, `s1 = u32 buf[9..12]`, `s2 = u32 buf[13..16]`. Drei weitere u32 werden nur geloggt.
   - `ft = u32 buf[5+0x24 .. 5+0x27]`: `ft & 0xFF` = Firmware-Typ, `(ft>>8) & 0xFF` → `DAT_10c63dc0`, `ft >> 16` → `DAT_10c63dbc`.
   - **`ft & 0xFF` muss 1 sein**, sonst MessageBox und Abbruch. (200 ginge nur mit einem Flag, das nie gesetzt wird.)
5. `FUN_104504d0`: Datei öffnen, **28 Byte Header ab Dateioffset 0** lesen (`ver`, `addr`, `size`, `pid`, …), `S = 1`, `sent = 0`.
   - Versionssperre nur bei `a08 = 0` **und** `dbc == 0x105`: Bei `dc0 ∈ {0,1}` muss `ver & 0xFFFF ≥ 0x89` sein. Bei
     `dc0 == 2` wird abgebrochen, wenn `ver & 0xFFFF < 0x1F6` ist oder wenn `ver & 0xFFFF == 0x1F6` und `ver >> 16 ≠ 0`
     gilt. Der Abbruch erfolgt still. Die Dateien hier (`0x6F`, `0x68`) würden daran scheitern, wenn der Bootloader `0x105` meldet. 🟡
   - **`a08 = 0`:** `SendFirmwareHeader` (`FUN_10459330`): Header-Paket mit
     `{ver, addr, size}` + **16 Byte `0xCC`** (nicht initialisierter Stack im Debug-Build, nicht die Nullen aus der Datei).
     Dann `ReadHid`. Die erste Antwort wird **hier verbraucht** (nur geloggt). Kommt nichts, wird nach mehr als 4 s
     (`_time64`-Differenz) erneut gesendet, höchstens 3-mal.
   - **`a08 = 1` (`0x3208`):** Es wird kein Header gesendet. Stattdessen wird PID geprüft: `pid` aus dem Header muss
     `DAT_10c63dac` gleichen. Diese Variable wird nur in `FUN_104530f0` beschrieben, und dafür gibt es im ganzen Binary
     **keinen Aufrufer und keinen Zeiger**. Sie bleibt also 0. Der Vergleich schlägt dann fehl:
     `CallbackChangeErrorPID(0x6007, 0)` und Abbruch. 🟡 **Über diesen Pfad ist ein Gerät, das als `0x3208` bootet,
     statisch gesehen nicht flashbar.**
6. Hauptloop: `ReadHid`. Kommt eine Antwort → Dispatch. Bei Timeout `0x1D` senden. Für `0x3208` endet die Schleife
   nach 3 Timeouts in Folge, sonst **erst mit dem Fertig-Flag**.
7. Dispatch bei `buf[2] == 0x16` (`FUN_10452060`, Code in `buf[5]`):

| Code | Zustand | Aktion |
|---|---|---|
| `0x14` ACK | `S = 1` | Datei neu öffnen, `S = 2`, **Seek auf 0x1C**, 32 Byte lesen, FW_UPDATE_DATA senden, `sent += n`, `Sleep(100)` |
| `0x14` ACK | `S = 2` | nächste 32 Byte lesen und senden, `sent += n`, Fortschritt `= sent·100/size − 1`. Bei `sent ≥ size`: `Sleep(100)`, FW_SET_ENCODE_ID senden, `S = 3` |
| `0x14` ACK | `S = 3` | Busy-Loop (200 000 leere Durchläufe), dann U7 |
| `0x15`, `0x18` | beliebig | Abbruch (`FUN_1044ff00`: Fertig-Flag setzen, kein Erfolg) |
| `0x04` | beliebig | Geräteversion = u16 ab `buf[8]` → `this+0x20` |

Pro Chunk gibt es also genau ein ACK. Die Adresse vergibt der Bootloader selbst (fortlaufend ab `hdr.addr`). Es gibt
weder Erase-Kommando noch Rücklesen noch CRC. Die Integrität prüft nur das Gerät (verschlüsseltes Image, Encode-ID). 🟡

Unklar: Bei `a08 = 0` wird das ACK auf den Header in `SendFirmwareHeader` verbraucht. Die Zustandsmaschine bekommt das
erste ACK (für `S = 1`) daher vermutlich erst als Antwort auf das nächste `0x1D` nach 300 ms. ❓ Ein Nachbau sollte die
Header-Antwort selbst auswerten (ACK → Chunk 0 senden).

## U7. Abschluss ✅

- `0x3208`: `05 00 16 01 00 02 0C` (FW_UPDATE_OK, dahinter ein Restbyte `0C`), Fortschritt 100, fertig.
  (Wegen U6/5 nur theoretisch erreichbar.)
- Sonst `FUN_10458490`: Bei Boot-PID `5750`/`0483:5001`/`0483:5760`/`3206` wird FW_GET_VERSION gesendet und die
  Antwort gelesen (`buf[0] == 0x0C`, `buf[2] == 0x16`, `buf[5] == 4` → Version). Für `3002`/`3007` gibt es keine Abfrage.
  - Version **0 oder `0xFFFF`** → kein FW_UPDATE_OK, kein Fertig-Flag, die Schleife läuft weiter (hängt). ❓
  - sonst **FW_UPDATE_OK** senden, Fortschritt 100, Fertig-Flag.
- Danach schickt die DLL **keinen Reset**. Vermutlich startet der Bootloader nach FW_UPDATE_OK von selbst neu. 🟡
- Nur bei Flags, die C# **nie** setzt (`usbrr_changeXinputMode`, `usbrr_for_ps_classic` werden nicht aufgerufen),
  würde sie zusätzlich einen 40-Byte-Konfigblock bei `0x08003000` lesen (Subtype `0x31`) und mit geändertem
  Modusbyte zurückschreiben (Subtype `0x32`). Für den Nachbau irrelevant, aber ein Hinweis darauf, dass der X-/D-Input-Modus
  des Docks im Flash liegt. 🟡

## U8. Encode-ID ✅

Nach dem letzten Chunk: `e_i = s_i XOR K[s_i & 0xF]` für i = 0..2, gesendet als 12 Byte LE (FW_SET_ENCODE_ID).
`K` ist die Tabelle bei `0x10c4c338`. Ihre ersten vier Einträge überschreibt `FUN_10451c80` vor jedem Update:

| Index | Wert | Index | Wert | Index | Wert | Index | Wert |
|---|---|---|---|---|---|---|---|
| 0 | `0xD4284DEB` | 4 | `0xD0859AE1` | 8 | `0x92BD03F0` | 12 | `0xB91901C9` |
| 1 | `0xF14AA66C` | 5 | `0xE5457A30` | 9 | `0x5573C6ED` | 13 | `0x3917EDFE` |
| 2 | `0x8C2571D4` | 6 | `0x217C1783` | 10 | `0x57D8845B` | 14 | `0xBCD6344F` |
| 3 | `0x8F67DFC9` | 7 | `0xB61DDFA9` | 11 | `0x827197AC` | 15 | `0xCF9E23B5` |

(Statisch stehen an 0–3 `0x186976E5 0xCAC67ACD 0x38F27FEE 0x0A4948F1`. Diese Werte gelten nicht. Die zweite Tabelle
bei `0x10c4c380` wird ebenfalls gepatcht, an den Stellen 4–7 auf `0xB75B7753 0x1F8FFA5C 0xBFF8CF43 0xC4936167`,
aber für die Encode-ID nicht benutzt.) Die Werte in fwupd weichen teilweise ab. Für 8BitDo-Geräte zählen die DLL-Werte.

## U9. Dateien ✅

| | `type41_1.11.dat` (Controller) | `type42_1.04.dat` (Dock) |
|---|---|---|
| Größe | 104 988 = `0x1C + 0x19A00` | 262 172 = `0x1C + 0x40000` |
| `ver` | `0x6F` (111 → 1.11) | `0x68` (104 → 1.04) |
| `addr` | `0x01018000` (wie Pro-3-Image 2) | `0x00003000` |
| `size` | `0x19A00` → 3 280 Chunks à 32 B | `0x40000` → 8 192 Chunks |
| `pid` | `0x6007` | `0x6008` |
| Inhalt | Entropie ≈ 7,998 → verschlüsselt | ≈ 7,97, teils Klartext (`2DC8…`) |

Die DLL liest nur Header 1, sendet `ver/addr/size` und streamt danach `size` Byte ab Dateioffset `0x1C`, wie sie sind.
Sie prüft `pid` nur im `0x3208`-Zweig und entschlüsselt nichts. Ein Nachbau sollte selbst prüfen:
`len == 0x1C + size`, `size % 32 == 0`, `pid` passend zum Ziel, und `addr` nicht anfassen (nur weiterreichen).

## U10. Unterschiede zum Pro-3-Pfad

| | Pro 3 (`JPUpdateProcessGamepad`) | Ultimate BT / Dock (`updateGampeWithFile`) |
|---|---|---|
| Protokoll | Kanal `0x05`, cmd/sub/len/CRC16/param/addr | ebitdo: `pkt_len/type/subtype/cmd_len/cmd/payload_len` |
| Report-ID | `0x81` | **0** (Boot-PIDs außer `0x3208`) |
| Daten pro Paket | ≤ 46 B, Adresse explizit | **32 B**, keine Adresse, ACK-getaktet |
| Erase | explizit (cmd 4) | implizit im Bootloader nach dem Header |
| Integrität | CRC16 pro Paket, CRC-Vergleich pro 4-KiB-Block | keine. Abschluss mit Encode-ID (XOR-Key) |
| App-Modus-Flash | ja (Pro 3) | **nein**, nur Bootloader |
| Lese-Timeout | 3000 ms, 3 Versuche | 300 ms, Wiederholung über `0x1A`/`0x1D`, meist ohne Limit |
| Reset am Ende | cmd 7 | keiner (FW_UPDATE_OK) |

## U11. Abbruch, Recovery, Gefahren

- Jeder Fehler setzt nur das Fertig-Flag. Die DLL schickt nie einen Reset, das Gerät bleibt im Bootloader. Da der
  Bootloader den Header selbst auswertet und den App-Bereich neu beschreibt, ist ein abgebrochenes Update vermutlich
  durch einen kompletten Neustart der Sequenz (GET_ID → Header → alle Chunks → Encode-ID → OK) zu reparieren. 🟡
  Der Bootloader selbst wird nie adressiert, weil das Protokoll keine Adressen kennt. Das ist sicherer als der Pro-3-Pfad.
- Die C#-Oberfläche erkennt ein Gerät im Bootloader über `Boot.findBootUpdate()` und `getDevicePID()`. Letzteres fragt
  mit dem **Pro-3-Bootloader-Kommando** `0x0008` (Kanal `0x05`) nach. Ein ebitdo-Bootloader (`0x5750` …) antwortet darauf
  vermutlich nicht. Dann wird kein Firmware-Typ ermittelt, und die Recovery über die GUI scheitert. ❓
- **Gefahren:**
  - Ein falsches Image (z. B. die Dock-Datei auf dem Controller) prüft nur das Gerät. Die DLL schickt ohne PID-Check los.
    Selbst prüfen!
  - Der Header löst im Bootloader vermutlich das Löschen aus. Ab dann ist die App weg, bis FW_UPDATE_OK kommt. 🟡
  - Mehr als 32 Byte pro Chunk, falsches `pkt_len` oder fehlende ACK-Synchronisation (zu schnell senden) kann das Image korrumpieren.
  - Ungefährlich zum Ausprobieren im Bootloader sind nur GET_VERIFICATION_ID (`0x1A`) und FW_GET_VERSION. 🟡

## U12. Offene Fragen

| # | Frage | Konfidenz der jetzigen Annahme |
|---|---|---|
| U-1 | **Welche USB-PID hat der Bootloader von Ultimate BT bzw. Dock?** Der C#-Code nimmt `0x3208` + Boot-PID `0x6007` an (`getType`). Der DLL-Pfad funktioniert aber nur mit den ebitdo-PIDs (`0x5750`, `0x3206`, `0x3002`, …) (U6/5). | ❓ entscheidend. Am Gerät nur `lsusb`/Deskriptor lesen |
| U-2 | Wie kommt das Gerät aus X-Input `0x3106` (ohne HID) in den Bootloader? Tastenkombination, anderer Modus mit `0x6007`/HID? | ❓ Anleitung des Herstellers bzw. Beobachtung |
| U-3 | Ist `81 05 00 51 00 …` (Subtype `0x51`) wirklich „Enter Bootloader“, und hat `0x6007` ein Interface mit Report `0x81`? | 🟡 |
| U-4 | Header-Reservebytes: Die DLL schickt `0xCC × 16`. Prüft das der Bootloader? | 🟡 Nachbau: wie das Original `0xCC` senden oder die Datei-Nullen nehmen. Beides ungetestet |
| U-5 | Wie wird das erste ACK nach dem Header synchronisiert (U6 unten)? | ❓ |
| U-6 | Report-Größe und Report-IDs des Bootloader-Deskriptors | ❓ vor dem ersten Schreiben lesen |
| U-7 | Bootet das Gerät nach FW_UPDATE_OK selbst neu? | 🟡 |
| U-8 | Firmware-Typ in der GET_ID-Antwort muss 1 sein. Meldet der Ultimate-Bootloader das? | 🟡 |

## 8. Feldtest Pro 3 2.00 → 2.02 (2026-12-05) ⚠️

- App-Modus-Update mit `8bitdo-cli fw flash`: alle 6425 Pakete Status 0, danach meldet das Gerät 2.02.
- Danach USB-Neustart-Schleife (~2,4 s, erste LED blinkt), auch ohne Steam und nach Kaltstart.
- `fw verify`: Hauptfirmware 31/32 Blöcke identisch (Block 31 nur teilweise belegt → Rest-Flash weicht ab, erwartbar).
  C3 auf `0x40000000+off` liefert für alle 40 Blöcke andere CRCs – vermutlich liest C3 diesen Bereich nicht (2. Chip). ❓
- Die Startadresse `0x40000000` ist im Original eine nur gelesene Konstante (4 Lese-Referenzen, keine Schreibzugriffe).
- Das offizielle Web-Tool „Ultimate Software Online“ hat 2.02 erneut geschrieben. Danach im 310b-Modus **dieselbe
  Schleife**, solange nur das Ultimate-Dock am PC hing. Laut Kernel-Log war die Pro-3-Base die ganze Zeit **nicht**
  angeschlossen (Port 1-1 = Ultimate-Dock, Seriennr. f100…); mit 2.00 lief der Pro 3 ohne Base stabil.
  Mit angesteckter Base: stabil. ⇒ Ursache ist sehr wahrscheinlich 2.02 im Kabelbetrieb ohne Receiver, nicht der
  eigene Flash-Ablauf. `fw flash` wählt deshalb den Pad per PID 0x6009 aus (der Receiver meldet sich ebenfalls als
  „Pro 3“) und verlangt, dass der Receiver angesteckt ist (`--ohne-receiver` zum Erzwingen).
- Profile 1 und 2 haben beide Updates unverändert überstanden.

## U13. Bootloader am Gerät gefunden (2026-12-12) ✅

- **Ultimate Bluetooth (Controller per USB-C-Kabel, ausgeschaltet):** **L1 + R1 + Start** oder **L1 + R1 + Select**
  beim Einstecken halten → LED blinkt, Gerät erscheint als **`2dc8:3208` „8BitDo Boot“** – dieselbe Kennung wie der
  Pro-3-Bootloader. Normal eingesteckt: `2dc8:3106` „8BitDo Ultimate Controller“ (X-Input, kein hidraw).
- Damit ist U3 (Sprung per `81 05 00 51` nur über HID) für Linux umgangen: Der Bootloader ist per Tastenkombination
  erreichbar. Für `3208` gilt laut U4 der Rahmen mit `a08 = 1`.
- **`fw bootprobe` (nur lesend):** gleicher Deskriptor wie beim Pro-3-Bootloader (64-Byte-Reports, keine Report-ID).
  Anfrage `05 08 00 00 00 02 …` → Antwort `… 07 60 …` = **Bootloader für PID `0x6007`** (Ultimate BT) ✅.
  Damit gilt für den Ultimate BT derselbe Bootloader-Weg wie beim Pro 3; das Image muss zu `0x6007` passen.
- Verlassen: Kabel ziehen (nichts geschrieben).

## U14. Ultimate BT im Bootloader `3208`: „V2“-Ablauf des 8BitDo Firmware Updater (2025) ✅/🟡

Quelle: `8BitDoFirmwareUpdaterTools.dll` (2025-07), `UsbUpdateProcessV2` → `FUN_1000bd20`, nur gelesen; Mitschnitt
eines (unter Wine) abgebrochenen Laufs.

Paket wie beim Pro 3 (`05 | cmd | sub | len | crc16 | param | addr | daten`), Report-ID 0, 64 Byte. CRC-16/MODBUS über die
Daten, ohne Daten `0xFFFF`. Antwort: `00 05 | status | echo | … | daten ab 0x12`. Erfolg nur bei Status 0 und Echo.

1. cmd 8 (Boot-PID, crc 0) → `0x6007`.
2. cmd 5 = Speicher **lesen** (`0x0800001C`, `0x1FFFF7E8`, STM32-Adressen) – beim Ultimate Status 1, wird ignoriert.
3. cmd 4 Löschen `addr 0x01018000`, `param = size` (0x19A00), Timeout 8 s, 3 Versuche.
4. cmd 4 Löschen `0x01017040`, Länge 0x20 (**Versionswort**), Ergebnis egal.
5. cmd 3 Schreiben in 46-Byte-Paketen, `addr = 0x01018000 + off`, `param = size`, Daten roh aus der Datei (verschlüsselt).
6. cmd 4 `0x01017040`/0x20 erneut, dann **cmd 2** „Version setzen“: 4 Byte `ver` nach `0x01017040`.
7. cmd 7 Reset.

**Der Bootloader startet die App nur, wenn das Versionswort bei `0x01017040` geschrieben ist.** 🟡

**Feldtest 2026-12-12:** Der Updater unter Wine brach im Löschschritt ab („startErashFlash Error“). Danach
startete der Controller nur noch im Bootloader; ein cmd-7-Reset landete wieder im Bootloader. Ursache vermutlich:
App gelöscht oder Versionswort weg, ohne dass Schritt 5–6 kam. Wiederherstellung: `8bitdo-cli fw ultimate DATEI --apply`
(`UltimateBootFlasher`, Ablauf 3–7).

**Wiederherstellung 2026-12-12 ✅:** `fw ultimate UltimateBt_1.11.dat --apply` im Bootloader: alle Schritte beim ersten
Versuch bestätigt (Status 0), 21 s. Nach dem Reset meldet sich der Controller wieder normal als `2dc8:3106`
„8BitDo Ultimate Controller“. Damit ist der V2-Ablauf (U14) am Gerät bestätigt.
