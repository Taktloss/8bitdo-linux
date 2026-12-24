# 8BitDo Linux Tool

Linux-Ersatz für die *8BitDo Ultimate Software V2*, derzeit für den **8BitDo Pro 3** (über Receiver oder Kabel) und den **Ultimate Bluetooth** (über USB-Kabel).
Protokoll-Doku: [re/PROTOCOL.md](re/PROTOCOL.md) · Plan: [plan.md](plan.md)

## Installieren

```bash
./install.sh              # baut GUI + CLI eigenständig nach ~/.local, Startmenü-Eintrag „8BitDo Linux“, fragt nach der udev-Regel
./install.sh --uninstall
```

Voraussetzung: .NET SDK 8. Danach liegen `8bitdo-gui` und `8bitdo-cli` in `~/.local/bin`.

## Oberfläche

- links: Controller, die drei Profile (⋯-Menü: JSON laden/speichern, Profil löschen), Speichern/Verwerfen
- oben: Belegung · Makros · Sticks · Trigger · Vibration · Weitere
- **Belegung**: Taste im Controller-Bild anklicken (Vorder- und Rückseite mit L4/R4), rechts die gewünschte Ausgabe wählen. Geänderte Tasten sind blau.
- ungespeicherte Änderungen werden markiert; der Controller wird beim Ein-/Ausstecken automatisch erkannt
- jeder Schreibvorgang legt vorher ein Backup an und liest danach zur Kontrolle zurück

### Hauptmenü und mehrere Controller

Angeschlossene 8BitDo-Controller werden von selbst erkannt. Ist beim Start nur einer da, öffnet er sich direkt; bei
mehreren fragt das Hauptmenü, welcher es sein soll. „☰ Menü“ oben links blendet eine Leiste ein: zurück zum Hauptmenü,
anderen Controller öffnen, Firmware, Diagnose-Datei. Ungespeicherte Änderungen bleiben beim Wechsel ins Hauptmenü
erhalten; bevor sie durch einen anderen Controller ersetzt würden, fragt das Programm nach.

### Eigene Controller-Fotos (optional)

Die App bringt nur eine eigene Vektorzeichnung mit. Wer Fotos möchte, legt freigestellte PNGs (transparenter Hintergrund, gerade von vorne bzw. hinten) hier ab:
`~/.local/share/8bitdo-linux/skins/pro3/front.png` und `back.png`, für den Ultimate Bluetooth
`~/.local/share/8bitdo-linux/skins/ultimate/front.png` und `back.png`. Für den Tastentest des SF30 Pro: `~/.local/share/8bitdo-linux/skins/sf30pro/front.png` (800 × 380). Fehlt eine Datei, wird die Zeichnung verwendet
(beim Ultimate eine eigene mit Xbox-Anordnung: Stick oben links, Steuerkreuz innen unten).
Die Klickflächen sind auf bestimmte Bilder abgestimmt; ein anderes Foto muss gleich ausgerichtet und freigestellt sein.
Fotos gehören nicht ins Repo (Herstellerbilder sind urheberrechtlich geschützt).

### Makros aufnehmen

Auf der Seite „Makros“ bei einem Makro „● Aufnehmen“ klicken, die Folge am Controller spielen, „Stopp“. Aufgenommen werden
die Tasten am Controller (vor der Umbelegung) inkl. L2/R2 und die Pausen dazwischen; Sticks, ★ und Home nicht.
Per Kommandozeile: `8bitdo-cli record 10`.

### Tastentest

Auf der Seite „Belegung“ schaltet „● Tastentest“ eine Live-Vorschau ein; umbelegen geht währenddessen weiter.

- **Echte Tasten**: zeigt, welche Taste du am Controller wirklich drückst (Live-Modus des Pads). R4/L4 oben meldet der Controller dabei nicht – sie sind ausgegraut und senden in diesem Modus auch nichts.
- **Was das Spiel sieht**: liest das normale Gamepad-Gerät (`/dev/input/eventN`) und zeigt, was Spiele empfangen – also das Ergebnis der Belegung des am Controller aktiven, gespeicherten Profils. Funktioniert auch mit R4/L4. Leuchtet an der Stelle der Taste, die diese Ausgabe ab Werk sendet. Per Kommandozeile: `8bitdo-cli gamepad 10`.

### Tastentest in der Hauptansicht

Läuft automatisch: Gedrückte Tasten leuchten im Controllerbild grün. Standard ist „Was das Spiel sieht“ – die
Oberfläche liest mit, was Spiele empfangen, und rechnet über die Belegung des am Controller aktiven Profils auf die
Taste zurück (auch L4/R4; senden zwei Tasten dasselbe, leuchten beide; unbelegte Tasten sind grau). „Echte Tasten“
zeigt Rohdaten, schaltet aber solange L4/R4 ab – auch in Spielen. Die Ansicht folgt dem Profil, das am Controller
aktiv ist (außer das offene Profil hat ungespeicherte Änderungen).

### SF30 Pro und andere 8BitDo-Pads im Xbox-Modus (nur Tastentest)

Manche 8BitDo-Controller melden sich am USB-Kabel als Xbox-360-Controller. Das Programm erkennt sie am Herstellernamen
und zeigt ihn im Hauptmenü mit einem Tastentest: Gedrückte Tasten leuchten, geprüfte bleiben grün umrandet. Einstellen
lassen sie sich nicht. Getestet mit dem SF30 Pro: mit START+X einschalten, dann das Kabel anstecken.
Über Bluetooth und in den anderen Startmodi wird er hier nicht erkannt. Kommandozeile: `8bitdo-cli gamepad 10`.

### Exportieren / Importieren mit Auswahl

Im Profil-Menü („…“) fragt „Exportieren (Auswahl)“, was in die Datei soll: Tastenbelegung, Makros, Sticks, Trigger,
Vibration, Spezialfunktionen, Profilname. „Importieren (Auswahl)“ zeigt, was die Datei enthält, und ersetzt nur die
angehakten Teile – der Rest des Profils bleibt. Kommandozeile: `export N DATEI --teile makros,sticks` und
`apply N DATEI --teile makros --apply`.

### Makro auf eine Taste legen

In der Hauptansicht eine Rücktaste (PR, PL, L4, R4) anklicken: unter „Makro auslösen“ stehen alle Makros des Profils.
Antippen legt das Makro auf diese Taste; lag dort schon eins, tauschen die beiden ihre Tasten.

### Live-Anzeige bei Sticks und Triggern

Auf den Seiten „Sticks“ und „Trigger“ zeigen die Diagramme die aktuelle Stellung: ein grüner Punkt im Stick-Kreis
(grau innerhalb der Totzone) bzw. Druckweg und resultierende Ausgabe auf der Trigger-Kurve. „Am Controller“ zeigt
die Rohwerte, „Was das Spiel sieht“ die Ausgabe mit den gespeicherten Einstellungen des aktiven Profils.

### Updates

„Firmware & Updates“ sucht einmal am Tag oder per „Jetzt suchen“ beim 8BitDo-Server nach neuer Firmware und auf GitHub
nach einer neueren Version dieses Programms (per Kommandozeile: `8bitdo-cli update`). Ein gelber Punkt zeigt, dass es
etwas Neues gibt. Das Programm installiert sich nicht selbst; aktualisiert wird mit `git pull && ./install.sh`.

## Bauen und Starten (Entwicklung)

```bash
dotnet build EightBitDo.sln
dotnet test                                   # Byte-Vergleiche gegen die Windows-Mitschnitte (falls lokal vorhanden)
dotnet run --project src/EightBitDo.Cli -- info
dotnet run --project src/EightBitDo.Gui
```

Zugriff ohne root: `sudo cp packaging/udev/70-8bitdo.rules /etc/udev/rules.d/ && sudo udevadm control --reload && sudo udevadm trigger`.

## Kommandozeile

| Befehl | Wirkung |
|---|---|
| `8bitdo-cli list` | gefundene 8BitDo-Interfaces |
| `8bitdo-cli info` | Firmware, verbundenes Pad, aktiver Slot |
| `8bitdo-cli show [DATEI]` | Profile anzeigen |
| `8bitdo-cli backup [DATEI]` | komplette Config sichern |
| `8bitdo-cli restore DATEI --apply` | Config zurückschreiben (sichert vorher automatisch) |
| `8bitdo-cli export N [DATEI.json]` | Profil N (1–3) inkl. Makros als JSON |
| `8bitdo-cli apply N DATEI.json --apply` | Profil N aus JSON anlegen/überschreiben |

| `8bitdo-cli record [SEKUNDEN]` | Makro am Controller einspielen, gibt die Schritte als Text aus |
| `8bitdo-cli gamepad [SEKUNDEN]` | zeigt, was Spiele vom Pad empfangen |

Backups landen automatisch in `~/.local/share/8bitdo-linux/backups`. Seit 1.7.1 enthalten sie auch die Makros; bei älteren sagt `restore`, welche fehlen.

Hängen Receiver und Pro 3 (per Kabel) gleichzeitig dran, wählt `--geraet receiver`, `--geraet kabel` oder
`--geraet /dev/hidrawN` das Gerät (Ultimate: `--geraet ultimate`). Passen mehrere, bricht der Befehl ab, statt zu raten. **Receiver und Pad haben je einen eigenen Config-Speicher**: Ein Firmware-Update
des Receivers (z. B. über das Web-Tool) leert dessen Speicher, der im Pad bleibt erhalten. Gleichziehen:
`8bitdo-cli export 1 p1.json --geraet kabel` (für jedes Profil), dann Kabel abziehen, Pad drahtlos verbinden und
`8bitdo-cli apply 1 p1.json --apply`. (Ohne drahtlos verbundenes Pad
bestätigt der Receiver das Speichern nicht.)

### Firmware

Am einfachsten und offiziell: **„Ultimate Software Online“** von 8BitDo im Chrome/Chromium-Browser (WebHID).
Die Kommandozeile kann es auch für den Pro 3 (Gerät `pro3`) und seinen Receiver (`adapter`, nur lesen/laden):

| Befehl | Wirkung |
|---|---|
| `8bitdo-cli fw list pro3` | verfügbare Versionen beim 8BitDo-Server |
| `8bitdo-cli fw download pro3 [VER]` | Datei laden und prüfen (Cache in `~/.local/share/8bitdo-linux/firmware`) |
| `8bitdo-cli fw info DATEI` | Aufbau der .dat-Datei |
| `8bitdo-cli fw simulate DATEI` | kompletter Ablauf gegen einen simulierten Pro 3, sendet nichts |
| `8bitdo-cli fw verify DATEI` | nur lesend: Hauptfirmware am Gerät mit der Datei vergleichen |
| `8bitdo-cli fw flash DATEI --apply --experimentell` | Firmware auf den Pro 3 schreiben |

**Firmware schreiben ist experimentell und standardmäßig aus.** In der Oberfläche schaltet man es unter
„Firmware & Updates“ → „Experimentell“ ein (gilt dann auch für die Kommandozeile), einmalig geht es mit `--experimentell`.
**Auf eigene Gefahr:** Geht beim Schreiben etwas schief, kann der Controller unbrauchbar werden.

Nach dem Schreiben prüft die Oberfläche, ob der Controller wieder startet und die neue Version meldet. Über „Ergebnis
melden …“ lässt sich das freiwillig als GitHub-Issue mitteilen: Es öffnet sich vorausgefüllt im Browser (Gerät, alte und neue
Firmware, Ergebnis, Programmversion, ggf. Fehlermeldung), abgeschickt wird es nur von dir. Von selbst sendet das Programm nichts.

Für `fw flash` muss der **Pro 3 per USB-Kabel** und **zusätzlich sein Receiver bzw. die Base** angesteckt sein:
Mit Firmware 2.02 startet der Pro 3 am Kabel ohne Receiver alle paar Sekunden neu (auch mit dem offiziellen Tool
beobachtet). Vorher wird die Config gesichert, die 8BitDo-Oberfläche muss geschlossen sein. Notfall: L1 + R1 + Start
halten und das Kabel einstecken (Status-LED blinkt rot) = Bootloader, dann mit dem Web-Tool neu aufspielen.

### Profil-JSON (Beispiel)

Rücktasten wie am Controller aufgedruckt: `PR`/`PL` = Paddles hinten (in der Windows-Software „R4/L4“),
`R4`/`L4` = kleine Tasten oben neben R1/L1. Alternativ gehen die internen Namen `P1`–`P4`.

```json
{
  "name": "Shooter",
  "mapping": { "A": "A", "B": "B", "PL": "Select" },
  "leftTrigger": { "start": 0, "end": 124 },
  "rumbleLeft": 3, "rumbleRight": 3,
  "special": ["SwapTriggers"],
  "macros": [ { "name": "Combo", "trigger": "PR", "steps": ["A 120", "- 500", "B 120"] } ]
}
```

Fehlende Felder bekommen Standardwerte. Sticks werden roh angegeben (0..128 = 0..100 %), Trigger ebenfalls roh (0..255). Vibration geht in Stufen 0–5.
`mapping`: Taste am Controller → gesendete Taste (X-Input-Namen: A = unten, B = rechts). Die Grifftasten heißen `PR`/`PL` (intern `P1`/`P2`), die kleinen Tasten oben `L4`/`R4` (intern `P3`/`P4`).

Die Python-Prototypen in `proto/` bleiben als Referenz- und Testwerkzeuge erhalten.

### Ultimate 2 und Arcade-Controller (nur Anzeige, ungetestet)

Ultimate 2 Wireless, Ultimate 2 Bluetooth und der Arcade-Controller werden erkannt, ihre Profile angezeigt und auf Wunsch gesichert.
Der Speicheraufbau stammt nur aus der Windows-Software und wurde **noch nie an einem echten Gerät geprüft**. Deshalb sperrt das
Programm bei ihnen jeden Schreibbefehl. Wer so einen Controller hat: über **„Ergebnis melden …“** bitte sagen, ob die Werte stimmen.

- CLI: `8bitdo-cli pad [DATEI]` (lesen, anzeigen, sichern), `pad --demo` zeigt Beispieldaten; Oberfläche: `EIGHTBITDO_DEMO_PAD=1 8bitdo-gui`.
- **Pro 2** fehlt noch: Es gibt mehrere Varianten mit anderem Protokollrahmen, und die Angaben zur Speichergröße widersprechen sich.
- **SF30 Pro / SN30 Pro** kennt auch die Windows-Software nicht als einstellbares Gerät (nur den SN30 Pro+).

### Diagnose-Datei für andere Controller

Dein 8BitDo-Controller wird nicht oder falsch erkannt? Mit einer Diagnose-Datei hilfst du beim Einbauen:

1. Controller anschließen und einschalten. Am besten vorher in der 8BitDo-Software Profil 1 anlegen, mit einem Namen und ein, zwei umgelegten Tasten.
2. In der Oberfläche **„Diagnose-Datei erstellen …“** (Startseite ohne erkannten Controller) oder `8bitdo-cli diagnose`.
3. Es öffnet sich ein GitHub-Formular. Datei hineinziehen, Fragen beantworten, abschicken.

Das Programm liest dabei nur und lädt selbst nichts hoch. In der Datei stehen Gerätekennungen und die gelesenen Einstellungen, auch Profil- und
Makronamen, aber keine Seriennummern, Benutzernamen oder Pfade. GitHub-Meldungen sind öffentlich.
Auswerten: `8bitdo-cli diagnose zeigen DATEI`.

### Ultimate Bluetooth Controller

- Einstellen: Controller per **USB-Kabel** anschließen, in der Oberfläche **„Ultimate einstellen“** (er rüttelt kurz und
  wechselt in den Einstellungsmodus), Profile ändern, speichern, dann **„Controller freigeben“** (passiert auch beim Schließen).
  CLI: `8bitdo-cli ultimate` (lesen + sichern), `ultimate --bleiben` für `show`/`restore`, Ende mit `ultimate zurueck`.
  Makros gehen auf P1/P2 (bis 18 Schritte, ohne Wiederholung). Makros lassen sich auch aufnehmen: Dafür wird der Ultimate kurz als Gamepad freigegeben und danach wieder in den Einstellungsmodus geschaltet. Der Tastentest zeigt beim Ultimate „Was das Spiel sieht“; er gibt ihn dafür ebenfalls kurz als Gamepad frei und startet nicht automatisch. Hängt er im Einstellungsmodus: Kabel ab und wieder an.
- Bootloader: Controller aus, **L1 + R1 + Start** (oder Select) halten und das USB-Kabel einstecken → `2dc8:3208` „8BitDo Boot“.
- `8bitdo-cli fw list ultimate`, `fw download ultimate 1.11`, dann `fw ultimate DATEI` (Trockenlauf) und `fw ultimate DATEI --apply --experimentell`.
- Auch zur Rettung, wenn der Controller nur noch im Bootloader startet (z. B. nach einem abgebrochenen Update).
