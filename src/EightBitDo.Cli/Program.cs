using EightBitDo.Firmware;
using EightBitDo.Devices;
using EightBitDo.Devices.Pro3;
using EightBitDo.Hid;

const string Usage = """
    8bitdo-cli – Konfiguration für 8BitDo-Controller (derzeit Pro 3)

      list                      Konfigurations-Interfaces auflisten
      info                      Firmware, verbundenes Pad, aktiver Slot
      show [DATEI]              Profile anzeigen (Gerät oder Dump)
      backup [DATEI]            Komplette Config sichern
      restore DATEI [--apply]   Config aus Dump zurückschreiben (ohne --apply nur Trockenlauf)
      ultimate [--bleiben]      Ultimate BT am Kabel: Einstellungsmodus, lesen + sichern (ultimate zurueck beendet)
      pad [DATEI] [--demo]      Ultimate 2 und Arcade-Controller: nur lesen, anzeigen und sichern (ungetestet;
                                --demo zeigt Beispieldaten ohne Controller)
      diagnose [DATEI.json]     Diagnose-Datei für noch nicht unterstützte Controller erstellen (nur lesend, sendet nichts ab)
      diagnose zeigen DATEI     so eine Datei auswerten
      export N [DATEI.json] [--teile LISTE]
                            Profil N (1–3) als JSON ausgeben; LISTE z. B. makros,sticks
                            (name, belegung, sticks, trigger, vibration, spezial, makros; Standard: alles)
      apply N DATEI.json [--apply]
                                Profil N aus JSON anlegen/überschreiben (ohne --apply nur Anzeige);
                            mit --teile nur diese Teile übernehmen, der Rest bleibt wie am Gerät
      record [SEKUNDEN]         Makro am Controller einspielen (Standard 10 s, Enter beendet früher);
                                gibt die Schritte im Textformat aus (nur lesend)
      gamepad [SEKUNDEN]        zeigt, was Spiele vom Pad empfangen (Tasten nach der Belegung)

    Dieses Programm:
      update                    sucht auf GitHub nach einer neueren Version (installiert nichts)
      version                   zeigt die installierte Version

    Firmware (Pro 3 = pro3, Receiver = adapter):
      fw list GERÄT             verfügbare Versionen beim 8BitDo-Server
      fw download GERÄT [VER]   Datei laden (Standard: neueste) und prüfen
      fw info DATEI [GERÄT]     Aufbau einer .dat-Datei anzeigen
      fw simulate DATEI         kompletten Update-Ablauf gegen einen simulierten Pro 3 testen (sendet nichts)
      fw receiver DATEI         Trockenlauf für den Pro-3-Receiver: zeigt den Update-Ablauf an einem simulierten
                                Receiver (sendet nichts; Schreiben ist noch nicht eingebaut)
      fw probe [DATEI]          nur lesend: Report-Pause + Prüfsumme von Block 0 am Pro 3 abfragen
      fw flash DATEI --apply --experimentell
                                Firmware auf den Pro 3 schreiben (Pad per USB-Kabel + Receiver angesteckt, sichert vorher die Config)
      fw bootprobe [SEKUNDEN]   nur lesend: wartet auf den Bootloader (L1+R1+Start beim Einstecken), zeigt
                                Kennung und Deskriptor und fragt die Ziel-PID ab

    Bei mehreren Controllern gleichzeitig: --geraet receiver | kabel | ultimate | /dev/hidrawN wählt das Gerät.
    Vor jedem Schreiben wird automatisch gesichert nach ~/.local/share/8bitdo-linux/backups.
    """;

var a = args.ToList();
bool apply = a.Remove("--apply");
bool experimental = a.Remove("--experimentell");
var parts = Pro3Parts.All;
string cmd = "help";

try
{
    if (TakeOption(a, "--teile") is { } list) parts = Pro3ProfileJson.ParseParts(list);
    if (TakeOption(a, "--geraet") is { } which) Pro3Device.Preferred = which;
    // a mistyped option must not end up as a file name or be ignored
    if (a.FirstOrDefault(x => x.StartsWith("--") && x is not ("--version" or "--help" or "--demo" or "--bleiben" or "--zweit" or "--ohne-receiver")) is { } unknown)
        throw new ArgumentException($"Option „{unknown}“ unbekannt – siehe 8bitdo-cli help");
    if (a.Count > 0) cmd = a[0];
    switch (cmd)
    {
        case "version" or "--version":
            Console.WriteLine($"8bitdo-linux {AppUpdateCheck.Current}");
            return 0;
        case "update":
        {
            var rel = AppUpdateCheck.Default().CheckAsync(DateTimeOffset.Now).GetAwaiter().GetResult();
            Console.WriteLine($"Installiert: {AppUpdateCheck.Current}, neueste Version: {rel.Version} vom {rel.Published.LocalDateTime:dd.MM.yyyy}");
            Console.WriteLine(AppUpdateCheck.IsNewer(rel, AppUpdateCheck.Current)
                ? $"Update verfügbar: {rel.Url}\nIm Projektordner ausführen: {AppUpdateCheck.HowTo}" : "Das Programm ist aktuell.");
            return 0;
        }
        case "list":
            foreach (var d in HidrawEnumerator.Enumerate().Where(d => d.VendorId == HidrawEnumerator.Vendor8BitDo))
                Console.WriteLine($"{d}{(d.IsConfigInterface ? "   [Konfiguration]" : "")}");
            return 0;
        case "ultimate":
        {
            // Ultimate Bluetooth on the cable: switch to config mode (2dc8:6007), read + back up, switch back
            if (a.ElementAtOrDefault(1) == "zurueck")
            {
                var open = HidrawEnumerator.Find8BitDoConfigInterfaces().FirstOrDefault(Pro3Device.IsUltimateCable);
                if (open == null) { Console.WriteLine("Ultimate ist nicht im Einstellungsmodus."); return 0; }
                using (var d = Pro3Device.Open(open)) d.ReturnToGamepad();
                Console.WriteLine("Zurück im Gamepad-Modus.");
                return 0;
            }
            Console.WriteLine("Schalte den Ultimate (am Kabel) in den Einstellungsmodus …");
            var info = Pro3Device.EnterUltimateConfig()
                       ?? throw new InvalidOperationException("Kein Ultimate am Kabel gefunden – Controller per USB-Kabel anschließen (Dock/2,4 GHz gehen nicht)");
            using var dev = Pro3Device.Open(info);
            Console.WriteLine($"Gerät: {dev.Info}");
            try
            {
                var cfg = dev.ReadConfig();
                Console.WriteLine($"Gesichert: {Backups.Save(dev)}");
                Show(cfg);
            }
            finally
            {
                if (!a.Contains("--bleiben"))
                {
                    dev.ReturnToGamepad();
                    Console.WriteLine("Zurück im Gamepad-Modus.");
                }
                else Console.WriteLine("Bleibt im Einstellungsmodus (show/profile/restore gehen jetzt) – Ende mit: ultimate zurueck");
            }
            return 0;
        }
        case "diagnose":
        {
            if (a.Count > 1 && a[1] == "zeigen")
            {
                if (a.Count < 3) throw new ArgumentException("Datei fehlt: diagnose zeigen DATEI");
                foreach (var line in Diagnostics.FromJson(File.ReadAllText(a[2])).Analyse()) Console.WriteLine(line);
                return 0;
            }
            var diag = Diagnostics.Collect();
            string file = a.Count > 1 ? a[1] : Diagnostics.FileName;
            File.WriteAllText(file, diag.ToJson());
            foreach (var d in diag.Devices)
                Console.WriteLine($"{d.Usb} {d.Name}: {(d.Error ?? (d.Reads.Count > 0 ? $"{d.Reads.Sum(r => r.Data.Length / 2)} Byte gelesen" : d.Version != null ? "Version gelesen" : d.Framing))}");
            Console.WriteLine($"Gespeichert: {Path.GetFullPath(file)}\n{Diagnostics.Contents}");
            Console.WriteLine($"Zum Einschicken dieses Formular öffnen und die Datei hineinziehen:\n{diag.IssueUrl()}");
            return 0;
        }
        case "pad":
        {
            PadSnapshot? pad;
            if (a.Remove("--demo")) pad = ReadOnlyPad.Demo();
            else
            {
                var info = ReadOnlyPad.Candidates().FirstOrDefault()
                           ?? throw new IOException("Kein passender Controller gefunden (Ultimate 2, Arcade-Controller)");
                pad = ReadOnlyPad.Read(info);
            }
            if (pad == null) throw new IOException("Das Gerät meldet keinen bekannten Controller – ist er eingeschaltet?");
            Console.WriteLine($"{pad.Model.Name}{(pad.Firmware is { } f ? $", Firmware {f:0.00}" : "")}{(pad.Simulated ? " – BEISPIELDATEN" : "")}");
            Console.WriteLine("Nur Anzeige: auf echten Geräten noch nicht getestet, es wird nichts geschrieben.");
            if (pad.Problems.Count > 0) Console.WriteLine($"⚠ Speicheraufbau passt nicht ({string.Join(", ", pad.Problems)}) – die Anzeige ist wahrscheinlich falsch.");
            for (int i = 0; i < Pro3Layout.ProfileCount; i++)
            {
                Console.WriteLine($"Profil {i + 1}: {pad.Config.GetProfile(i)?.Name}");
                foreach (var line in PadModel.Describe(pad.Config, i)) Console.WriteLine($"  {line}");
            }
            if (!pad.Simulated)
            {
                if (a.Count > 1) { File.WriteAllBytes(a[1], pad.Image); Console.WriteLine($"Gesichert: {a[1]}"); }
                else Console.WriteLine($"Gesichert: {pad.Save()}");
            }
            Console.WriteLine($"Stimmt die Anzeige? Bitte melden (öffnet nur ein Formular):\n{pad.IssueUrl()}");
            return 0;
        }
        case "info":
        {
            using var dev = Pro3Device.OpenFirst();
            Console.WriteLine($"Gerät: {dev.Info}");
            var v = dev.ReadVersion();
            Console.WriteLine(v == null ? "Version: keine Antwort" : $"Firmware {v.Firmware:0.00}, Pad-PID 0x{v.PadProductId:x4}");
            int slot = dev.ReadCurrentSlot();
            Console.WriteLine($"Aktiv: {Pro3Layout.SlotText(slot)} (cur_slot {slot})");
            return 0;
        }
        case "show":
        {
            Pro3Config cfg;
            if (a.Count > 1) cfg = ConfigBackup.Parse(File.ReadAllBytes(a[1])).Config;
            else { using var dev = Pro3Device.OpenFirst(); cfg = dev.ReadConfig(); }
            Show(cfg);
            return 0;
        }
        case "backup":
        {
            using var dev = Pro3Device.OpenFirst();
            var backup = dev.ReadBackup(allowMissingMacros: true);
            string path;
            if (a.Count > 1) File.WriteAllBytes(path = a[1], backup.ToBytes());
            else path = Backups.Save(backup.ToBytes(), dev.IsUltimate ? "ultimate" : "pro3");
            Console.WriteLine($"Gesichert: {path}");
            WarnMacros(backup, "ließen sich nicht lesen (Controller aus?) und fehlen in der Sicherung");
            return 0;
        }
        case "restore":
        {
            if (a.Count < 2) { Console.Error.WriteLine(Usage); return 1; }
            // backups of the display-only pads have the same size, only the name tells them apart
            if (PadModel.All.Any(m => Path.GetFileName(a[1]).StartsWith(m.Key + "_", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Diese Sicherung stammt von einem Controller, der hier nur angezeigt wird – sie wird nicht geschrieben");
            var wanted = ConfigBackup.Parse(File.ReadAllBytes(a[1]));
            using var dev = Pro3Device.OpenFirst();
            Console.WriteLine($"Gerät: {dev.Info}");
            if (wanted.IsUltimate != dev.IsUltimate)
                throw new InvalidOperationException($"Die Sicherung stammt von einem {(wanted.IsUltimate ? "Ultimate Bluetooth" : "Pro 3")}, das Gerät ist ein anderes");
            Show(wanted.Config);
            WarnMacros(wanted, "stehen nicht in dieser älteren Sicherung. Danach laufen dort die Schritte, die gerade auf dem Controller liegen");
            if (wanted.IsOldUltimate) Console.WriteLine("⚠ Ältere Sicherung ohne Makros: Die Makros auf dem Controller bleiben, wie sie sind.");
            if (!apply) { Console.WriteLine("Trockenlauf – mit --apply wirklich schreiben."); return 0; }
            Console.WriteLine($"Vorher gesichert: {Backups.Save(dev)}");
            dev.Restore(wanted);
            Console.WriteLine("✅ geschrieben und zurückgelesen (identisch bis auf cur_slot)" + (wanted.MissingMacros.Count > 0 ? " – Makros bitte prüfen" : ""));
            return 0;
        }
        case "export":
        {
            int n = ProfileArg(a);
            using var dev = Pro3Device.OpenFirst();
            var prof = dev.ReadProfile(n) ?? throw new ArgumentException($"Profil {n + 1} ist nicht angelegt");
            var json = Pro3ProfileJson.Serialize(prof, parts);
            if (a.Count > 2) { File.WriteAllText(a[2], json); Console.WriteLine($"Gespeichert: {a[2]}"); }
            else Console.WriteLine(json);
            return 0;
        }
        case "apply":
        {
            int n = ProfileArg(a);
            if (a.Count < 3) throw new ArgumentException("JSON-Datei fehlt");
            var text = File.ReadAllText(a[2]);
            using var dev = Pro3Device.OpenFirst();
            var cfg = dev.ReadConfig();
            // only the chosen parts replace what is on the device; on an empty slot the rest gets the defaults
            var existing = parts == Pro3Parts.All ? null : dev.ReadProfile(n, cfg);
            var prof = existing == null ? Pro3ProfileJson.Deserialize(text, dev.IsUltimate, parts) : Pro3ProfileJson.ApplyTo(existing, text, parts, dev.IsUltimate);
            if (dev.IsUltimate && UltimateMacros.Problem(prof.Macros) is { } problem) throw new FormatException(problem);
            var adapted = cfg.WithDeviceMode(n, prof);
            if (adapted.Mode != prof.Mode) Console.WriteLine($"Modus {prof.Mode} aus der Datei wird {adapted.Mode}: Der Modus gilt für alle Profile zusammen.");
            prof = adapted;
            var preview = new Pro3Config(cfg.ToArray());
            preview.SetProfile(n, prof);
            Show(preview, n);
            if (!apply) { Console.WriteLine("Trockenlauf – mit --apply wirklich schreiben."); return 0; }
            Console.WriteLine($"Vorher gesichert: {Backups.Save(dev)}");
            dev.WriteProfile(n, prof);
            Console.WriteLine($"✅ Profil {n + 1} geschrieben und zurückgelesen" +
                              (prof.Macros.Count > 0 ? $" (inkl. {prof.Macros.Count} Makro(s))" : ""));
            Console.WriteLine("Aktivieren: Profiltaste am Controller drücken.");
            return 0;
        }
        case "fw":
            if (apply && !experimental && a.ElementAtOrDefault(1) is ("flash" or "ultimate") && !EightBitDo.Devices.AppSettings.Load().ExperimentalFlashing)
                throw new InvalidOperationException("Firmware schreiben ist experimentell und ausgeschaltet. Zum Erlauben --experimentell anhängen " +
                                                    "oder in der Oberfläche unter „Firmware & Updates“ einschalten. Es wurde nichts geschrieben.");
            return Fw(a.Skip(1).ToList(), apply);
        case "gamepad":
        {
            double secs = Seconds(a, 10);
            var path = EightBitDo.Hid.GamepadEvdev.Find() ?? EightBitDo.Hid.XboxModePad.Find()?.EventPath ?? throw new InvalidOperationException("Kein 8BitDo-Gamepad unter /dev/input gefunden");
            using var pad = EightBitDo.Hid.GamepadEvdev.Open(path);
            Console.WriteLine($"{path} – {secs:0} s, Tasten drücken …");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string last = "";
            while (sw.Elapsed.TotalSeconds < secs)
            {
                var st = pad.Read();
                var now = string.Join(" ", st.Buttons);
                if (now != last) { Console.WriteLine($"{sw.Elapsed.TotalSeconds,7:0.00} s  {(now == "" ? "-" : now)}"); last = now; }
                Thread.Sleep(10);
            }
            return 0;
        }
        case "record":
        {
            double secs = Seconds(a, 10);
            using var dev = Pro3Device.OpenFirst();
            var rec = new MacroRecorder();
            Console.Error.WriteLine($"Aufnahme {secs:0.#} s – Tasten am Controller drücken (Enter beendet) …");
            var end = DateTime.UtcNow.AddSeconds(secs);
            ushort last = 0;
            using (dev.StartLive())
            {
                while (DateTime.UtcNow < end && !rec.Full)
                {
                    if (!Console.IsInputRedirected && Console.KeyAvailable && Console.ReadKey(true).Key == ConsoleKey.Enter) break;
                    if (dev.PollLive() is not { } st) continue;
                    rec.Feed(st.StepButtons);
                    if (rec.Current != last)
                    {
                        last = rec.Current;
                        Console.Error.WriteLine($"  {rec.Elapsed.TotalSeconds,6:0.00} s  {Pro3Text.FormatButtons(last)}");
                    }
                    Thread.Sleep(8);
                }
            }
            var steps = rec.Finish();
            Console.Write(Pro3Text.FormatSteps(steps));
            Console.Error.WriteLine($"{steps.Count} Schritte");
            return 0;
        }
        default:
            Console.WriteLine(Usage);
            return cmd is "help" or "-h" or "--help" ? 0 : 1;
    }
}
catch (Exception e) when (e is TaskCanceledException or HttpRequestException)
{
    Console.Error.WriteLine("Fehler: Der Server ist nicht erreichbar oder antwortet nicht – später noch einmal versuchen.");
    return 2;
}
catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or FormatException
                               or InvalidOperationException or HttpRequestException
                               or System.Text.Json.JsonException)
{
    Console.Error.WriteLine($"Fehler: {e.Message}");
    return 2;
}

/// <summary>Removes "--name VALUE" and returns the value; an option without one is an error.</summary>
static string? TakeOption(List<string> a, string name)
{
    int i = a.IndexOf(name);
    if (i < 0) return null;
    if (i + 1 >= a.Count || a[i + 1].StartsWith("--")) throw new ArgumentException($"Nach {name} fehlt die Angabe");
    var value = a[i + 1];
    a.RemoveRange(i, 2);
    return value;
}

/// <summary>"2.5" and "2,5" are both two and a half seconds.</summary>
static double Seconds(List<string> a, double standard)
{
    if (a.Count < 2) return standard;
    return double.TryParse(a[1].Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0
        ? v : throw new ArgumentException($"„{a[1]}“ ist keine Zeit in Sekunden");
}

static void WarnMacros(ConfigBackup b, string text)
{
    if (b.MissingMacros.Count > 0) Console.WriteLine($"⚠ Makro-Schritte von {string.Join(", ", b.MissingMacros)} {text}.");
}

static int ProfileArg(List<string> a)
{
    if (a.Count < 2 || !int.TryParse(a[1], out int n) || n is < 1 or > 3)
        throw new ArgumentException("Profilnummer 1–3 angeben");
    return n - 1;
}

static int Fw(List<string> a, bool apply)
{
    static FirmwareTarget Target(string s) => s.ToLowerInvariant() switch
    {
        "pro3" or "controller" => FirmwareTarget.Pro3,
        "adapter" or "receiver" => FirmwareTarget.Pro3Adapter,
        "ultimate" => FirmwareTarget.UltimateBt,
        "ultimate-dock" or "dock" => FirmwareTarget.UltimateBtDock,
        _ => throw new ArgumentException($"unbekanntes Gerät „{s}“ – pro3, adapter, ultimate, ultimate-dock"),
    };
    switch (a.ElementAtOrDefault(0))
    {
        case "list":
        {
            using var srv = new FirmwareServer();
            foreach (var f in srv.ListAsync(Target(a.ElementAtOrDefault(1) ?? "pro3")).GetAwaiter().GetResult())
                Console.WriteLine($"{f.Version,-6} {f.Date}  {f.Size,7} Byte  {(f.Notes ?? "").Split('\n')[0].Trim()}");
            return 0;
        }
        case "download":
        {
            var t = Target(a.ElementAtOrDefault(1) ?? "pro3");
            using var srv = new FirmwareServer();
            var list = srv.ListAsync(t).GetAwaiter().GetResult();
            var pick = a.Count > 2 ? list.FirstOrDefault(f => f.Version == a[2]) : list.FirstOrDefault();
            if (pick == null) throw new InvalidOperationException("Version nicht gefunden");
            var path = srv.DownloadAsync(t, pick).GetAwaiter().GetResult();
            Console.WriteLine($"{pick.Name} {pick.Version}: {path} (Aufbau geprüft)");
            return 0;
        }
        case "info":
        {
            var t = Target(a.ElementAtOrDefault(2) ?? "pro3");
            var fw = FirmwareFile.Parse(File.ReadAllBytes(a.ElementAtOrDefault(1) ?? throw new ArgumentException("fw info DATEI [GERÄT]")), t);
            Console.WriteLine($"{t}, {fw.Length} Byte{(fw.VersionText is { } v ? $", Version {v}" : "")}");
            foreach (var img in fw.Images)
                Console.WriteLine($"  PID 0x{img.Pid:X4}  ver 0x{img.Version:X}  addr 0x{img.Address:X8}  {img.Size} Byte ab Datei-Offset 0x{img.FileOffset:X}");
            return 0;
        }
        case "simulate":
        {
            var fw = FirmwareFile.Parse(File.ReadAllBytes(a.ElementAtOrDefault(1) ?? throw new ArgumentException("fw simulate DATEI")), FirmwareTarget.Pro3);
            foreach (var boot in new[] { false, true })
            {
                var dev = new SimulatedPro3(boot);
                var res = new Pro3Flasher(dev, fw).Run();
                bool ok = dev.ReadBack(boot ? Pro3Flasher.BootMainBase : 0, fw.Main.Size).SequenceEqual(fw.Main.Data)
                          && dev.ReadBack(Pro3Flasher.SecondaryBase, fw.Secondary!.Size).SequenceEqual(fw.Secondary.Data);
                var counts = dev.Requests.GroupBy(r => BootCmd.Name(r.Cmd)).Select(g => $"{g.Key} {g.Count()}");
                Console.WriteLine($"{(boot ? "Boot-Modus" : "App-Modus ")}: {res.Packets} Pakete ({string.Join(", ", counts)}) – " +
                                  $"Speicher danach {(ok ? "identisch mit der Datei ✅" : "FALSCH ❌")}");
            }
            return 0;
        }
        case "receiver":
        {
            // dry run only: never opens a device. Flashing the receiver is not verified on hardware (re/FIRMWARE.md §4.2)
            if (apply) throw new InvalidOperationException("Den Receiver zu beschreiben ist noch nicht eingebaut – nur der Trockenlauf ohne --apply");
            var fw = FirmwareFile.Parse(File.ReadAllBytes(a.ElementAtOrDefault(1) ?? throw new ArgumentException("fw receiver DATEI")), FirmwareTarget.Pro3Adapter);
            Console.WriteLine($"Datei: Pro-3-Receiver {fw.VersionText}, PID 0x{fw.Main.Pid:X4}, ver 0x{fw.Main.Version:X}, addr 0x{fw.Main.Address:X8}, {fw.Main.Size} Byte");
            Console.WriteLine("Trockenlauf am simulierten Receiver – es wird nichts gesendet.");
            Console.WriteLine($"Angenommen: App ab 0x{fw.Main.Address:X} (aus der Datei), Löschblock 0x{SimulatedPro3Adapter.AssumedEraseBlock:X} (die echten Werte nennt erst der Bootloader).");
            var dev = new SimulatedPro3Adapter(fw.Main.Address);
            var res = new Pro3AdapterFlasher(dev, fw, null, m => Console.WriteLine("  " + m)).Run();
            var counts = dev.Requests.GroupBy(r => BootCmd.Name(r.Cmd)).Select(g => $"{g.Key} {g.Count()}");
            var app = fw.Main.Data.AsSpan((int)fw.Main.Address);
            bool ok = dev.ReadBack(app.Length).AsSpan().SequenceEqual(app);
            Console.WriteLine($"{res.Packets} Pakete ({string.Join(", ", counts)}) – Speicher danach {(ok ? "identisch mit der Datei ✅" : "FALSCH ❌")}");
            return ok ? 0 : 1;
        }
        case "probe":
        {
            // read-only: pause input reports, CRC query of the first 4 KiB block, resume reports
            var info = Pro3Device.Pick(Pro3Device.Find().Where(Pro3Device.IsPro3).ToList(), Pro3Device.Preferred);
            Console.WriteLine($"Gerät: {info}");
            using var hid = new EightBitDo.Hid.HidrawDevice(info.DevicePath);
            var link = new HidBootLink(hid, bootMode: false, trace: m => Console.WriteLine("  " + m), rawTrace: m => Console.WriteLine("    " + m));
            try
            {
                Console.WriteLine("1) Report-Pause (cmd 7):");
                Console.WriteLine(link.PauseReports() ? "   → Antwort ✅" : "   → keine passende Antwort");
                Console.WriteLine("2) Prüfsumme Block 0 (cmd 0xC3):");
                var q = new byte[12];
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(4), 0x1000);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(8), 0x1000);
                var r = link.Exchange(new BootRequest(BootCmd.Crc, Param: 12, Data: q));
                if (r == null) Console.WriteLine("   → keine Antwort");
                else
                {
                    Console.WriteLine($"   → Status {r.Status}, Daten {Convert.ToHexString(r.Data)}");
                    if (a.Count > 1 && r.Data.Length >= 2)
                    {
                        var fw = FirmwareFile.Parse(File.ReadAllBytes(a[1]), FirmwareTarget.Pro3);
                        var mine = Pro3Flasher.FileBlockCrc(fw.Main, 0);
                        var dev = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(r.Data);
                        Console.WriteLine($"   Datei {fw.VersionText}: 0x{mine:X4}, Gerät: 0x{dev:X4} → {(mine == dev ? "gleich" : "verschieden")}");
                    }
                }
            }
            finally
            {
                hid.Write(EightBitDo.Protocol.Frame.Plain(EightBitDo.Protocol.Cmd.ReportState, EightBitDo.Protocol.Cmd.ReportsResume));
                Console.WriteLine("3) Reports wieder an");
            }
            return 0;
        }
        case "verify":
        {
            // read-only: CRC of every main-image block vs. file; survives a resetting device by retrying across reconnects
            var fw = FirmwareFile.Parse(File.ReadAllBytes(a.ElementAtOrDefault(1) ?? throw new ArgumentException("fw verify DATEI [--zweit]")), FirmwareTarget.Pro3);
            bool second = a.Contains("--zweit");
            var img = second ? fw.Secondary ?? throw new InvalidDataException("Die Datei hat kein Zweit-Image") : fw.Main;
            uint baseAddr = second ? Pro3Flasher.SecondaryBase : 0;
            int blocks = (img.Size + Pro3Flasher.Block - 1) / Pro3Flasher.Block;
            var got = new ushort?[blocks];
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int windows = 0;
            while (got.Any(g => g == null) && sw.Elapsed.TotalSeconds < 60)
            {
                HidrawInfo info;
                try { info = Pro3Device.Pick(Pro3Device.Find().Where(Pro3Device.IsPro3).ToList(), Pro3Device.Preferred); }
                catch (IOException) { Thread.Sleep(100); continue; }   // not there right now
                windows++;
                try
                {
                    using var hid = new EightBitDo.Hid.HidrawDevice(info.DevicePath);
                    var link = new HidBootLink(hid, bootMode: false);
                    try
                    {
                        if (!link.PauseReports()) continue;
                        for (int b = 0; b < blocks; b++)
                        {
                            if (got[b] != null) continue;
                            var q = new byte[12];
                            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(q, baseAddr + (uint)(b * Pro3Flasher.Block));
                            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(4), Pro3Flasher.Block);
                            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(q.AsSpan(8), Pro3Flasher.Block);
                            var r = link.Exchange(new BootRequest(BootCmd.Crc, Param: 12, Data: q));
                            if (r is { Status: 0, Data.Length: >= 2 }) got[b] = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(r.Data);
                            else break;
                        }
                    }
                    finally
                    {
                        // without this the pad sends no input until it reconnects
                        hid.Write(EightBitDo.Protocol.Frame.Plain(EightBitDo.Protocol.Cmd.ReportState, EightBitDo.Protocol.Cmd.ReportsResume));
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException) { Thread.Sleep(100); }
            }
            int same = 0;
            for (int b = 0; b < blocks; b++)
            {
                var mine = Pro3Flasher.FileBlockCrc(img, b * Pro3Flasher.Block);
                if (got[b] == mine) same++;
                Console.WriteLine($"Block {b,2}: Gerät {(got[b] is { } g ? $"0x{g:X4}" : "  –   ")}  Datei 0x{mine:X4}  {(got[b] == null ? "?" : got[b] == mine ? "ok" : "ANDERS")}");
            }
            Console.WriteLine($"{(second ? "Zweit-Image" : "Hauptfirmware")}: {same}/{blocks} Blöcke wie Datei {fw.VersionText} · {windows} Verbindungsfenster");
            return 0;
        }
        case "installed":
        {
            var found = EightBitDo.Devices.InstalledFirmware.Read();
            if (found.Count == 0) Console.WriteLine("Kein bekanntes 8BitDo-Gerät gefunden.");
            foreach (var d in found) Console.WriteLine($"{d.Target,-15} {d.Version ?? "?",-6} {d.Note}");
            return 0;
        }
        case "ultimate":
        {
            // Ultimate Bluetooth controller: update/restore in the bootloader 2dc8:3208 (re/FIRMWARE.md U14)
            var fw = FirmwareFile.Parse(File.ReadAllBytes(a.ElementAtOrDefault(1) ?? throw new ArgumentException("fw ultimate DATEI [--apply]")),
                                        FirmwareTarget.UltimateBt);
            Console.WriteLine($"Datei: Ultimate BT, ver 0x{fw.Main.Version:X} ({fw.Main.Version / 100}.{fw.Main.Version % 100:00}), {fw.Main.Size} Byte → 0x{fw.Main.Address:X8}");
            Console.WriteLine("Warte bis 120 s auf den Bootloader (Controller aus, L1 + R1 + Start halten, Kabel einstecken) …");
            var boot = EightBitDo.Devices.UltimateUpdate.WaitForBootloaderAsync(TimeSpan.FromSeconds(120), default).GetAwaiter().GetResult();
            if (boot == null) { Console.WriteLine("Kein Bootloader erschienen."); return 1; }
            Thread.Sleep(800);
            using var hid = new EightBitDo.Hid.HidrawDevice(boot.DevicePath);
            var port = new EightBitDo.Devices.HidRawBootPort(hid);
            var log = new List<string>();
            var flasher = new UltimateBootFlasher(port, fw, null, m => { log.Add(m); Console.WriteLine("  " + m); });
            var pid = flasher.QueryBootPid();
            Console.WriteLine(pid == null ? "Bootloader antwortet nicht." : $"Bootloader für PID 0x{pid:X4}");
            if (pid != UltimateBootFlasher.BootPid) return 1;
            if (!apply) { Console.WriteLine("Trockenlauf – nichts geschrieben. Zum Schreiben --apply anhängen."); return 0; }
            int last = -1;
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            EightBitDo.Devices.UltimateUpdate.Run(port, fw, new SyncProgress<FlashProgress>(p => { if (p.Percent != last) { last = p.Percent; Console.Write($"\r{p.Percent,3} %"); } }),
                                    m => { log.Add(m); Console.WriteLine("\n  " + m); });
            Console.WriteLine($"\nFertig in {t0.Elapsed.TotalSeconds:0} s, Reset gesendet. Der Controller sollte jetzt normal starten.");
            return 0;
        }
        case "bootprobe":
        {
            double secs = Seconds(a, 90);
            Console.WriteLine($"Warte bis {secs:0} s auf 2dc8:3208 (L1 + R1 + Start halten und USB-Kabel einstecken) …");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            List<EightBitDo.Hid.HidrawInfo> boot = [];
            while (sw.Elapsed.TotalSeconds < secs)
            {
                boot = EightBitDo.Hid.HidrawEnumerator.Enumerate().Where(d => d.VendorId == 0x2DC8 && d.ProductId == 0x3208).ToList();
                if (boot.Count > 0) break;
                Thread.Sleep(300);
            }
            foreach (var d in EightBitDo.Hid.HidrawEnumerator.Enumerate().Where(d => d.VendorId == 0x2DC8))
                Console.WriteLine($"{d}  Deskriptor: {Convert.ToHexString(d.ReportDescriptor)}");
            if (boot.Count == 0) { Console.WriteLine("Kein Bootloader (2dc8:3208) erschienen."); return 1; }
            Thread.Sleep(500);
            foreach (var d in boot)
            {
                Console.WriteLine($"Boot-PID-Abfrage an {d.DevicePath}:");
                try
                {
                    using var hid = new EightBitDo.Hid.HidrawDevice(d.DevicePath);
                    var link = new HidBootLink(hid, bootMode: true, rawTrace: m => Console.WriteLine("    " + m));
                    var r = link.Exchange(new BootRequest(BootCmd.BootPid, Param: 2, LenField: 2, WithCrc: false));
                    Console.WriteLine(r is { Data.Length: >= 2 }
                        ? $"  → Bootloader für PID 0x{r.Data[0] | r.Data[1] << 8:X4} ✅"
                        : "  → keine Antwort");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine("  " + e.Message); }
            }
            Console.WriteLine("Nichts geschrieben. Zum Verlassen: Kabel ziehen, Controller aus- und wieder einschalten.");
            return 0;
        }
        case "flash":
        {
            var fw = FirmwareFile.Parse(File.ReadAllBytes(a.ElementAtOrDefault(1) ?? throw new ArgumentException("fw flash DATEI --apply")),
                                        FirmwareTarget.Pro3);
            if (System.Diagnostics.Process.GetProcessesByName("8bitdo-gui").Length > 0)
                throw new InvalidOperationException("Erst die 8BitDo-Oberfläche schließen – sie greift sonst gleichzeitig aufs Gerät zu");
            var target = EightBitDo.Devices.Pro3Update.Prepare(fw, a.Contains("--ohne-receiver"));
            double before = target.Before;
            string backup = target.Backup;
            Console.WriteLine($"Pro 3 per Kabel, Firmware {before:0.00} → Datei {fw.VersionText}");
            Console.WriteLine($"Config gesichert: {backup}");
            if (!apply)
            {
                Console.WriteLine("Trockenlauf – zum Schreiben --apply anhängen.");
                return 0;
            }
            if (!Console.IsInputRedirected)
            {
                Console.Write("Während des Updates Kabel nicht ziehen und den Controller nicht ausschalten. Zum Starten JA eingeben: ");
                if (Console.ReadLine()?.Trim() != "JA") { Console.WriteLine("Abgebrochen – nichts geschrieben."); return 1; }
            }
            var log = new List<string>();
            int lastPct = -1;
            var res = EightBitDo.Devices.Pro3Update.Run(target, fw, new SyncProgress<FlashProgress>(p =>
            {
                if (p.Percent != lastPct) { lastPct = p.Percent; Console.Write($"\r{p.Percent,3} %  {p.Step,-40}"); }
            }), log.Add);
            Console.WriteLine();
            var logPath = Path.Combine(Path.GetDirectoryName(backup)!, $"fw-update-{DateTime.Now:yyyyMMdd_HHmmss}.log");
            File.WriteAllLines(logPath, log);
            Console.WriteLine($"Fertig: {res.BlocksWritten} Blöcke geschrieben, {res.BlocksSkipped} unverändert, {res.Packets} Pakete, {res.Duration.TotalSeconds:0} s. Protokoll: {logPath}");
            Console.WriteLine("Der Controller startet neu. Danach mit „8bitdo-cli info“ die Version prüfen.");
            return 0;
        }
        default:
            throw new ArgumentException("fw list|download|info|installed|simulate|probe|flash|ultimate");
    }
}

static void Show(Pro3Config c, int only = -1)
{
    bool any = Enumerable.Range(0, Pro3Layout.ProfileCount).Any(c.IsEnabled);
    Console.WriteLine($"Modus {(any ? c.Mode.ToString() : "– (noch nie gespeichert)")}, aktiv: {Pro3Layout.SlotText(c.CurrentSlot)}");
    for (int i = 0; i < Pro3Layout.ProfileCount; i++)
    {
        if (only >= 0 && i != only) continue;
        var p = c.GetProfile(i);
        if (p == null) { Console.WriteLine($"Profil {i + 1}: –"); continue; }
        Console.WriteLine($"Profil {i + 1}: \"{p.Name}\"");
        Console.WriteLine($"  Sticks   L {p.LeftStick.StickStartPercent}–{p.LeftStick.StickEndPercent} %  R {p.RightStick.StickStartPercent}–{p.RightStick.StickEndPercent} %");
        Console.WriteLine($"  Trigger  L {p.LeftTrigger?.TriggerStartPercent}–{p.LeftTrigger?.TriggerEndPercent} %  R {p.RightTrigger?.TriggerStartPercent}–{p.RightTrigger?.TriggerEndPercent} %");
        Console.WriteLine($"  Vibration L {p.RumbleLeft * 5:0}/5  R {p.RumbleRight * 5:0}/5");
        Console.WriteLine($"  Spezial  {p.Special}");
        var def = Pro3Defaults.Keys(p.Mode);
        var changed = Enumerable.Range(0, Pro3Layout.KeySlots).Where(k => p.Keys[k] != def[k])
            .Select(k => $"{Pro3Text.Printed(((Pro3KeySlot)k).ToString())}→{Pro3Text.FormatButtons(p.Keys[k])}");
        Console.WriteLine($"  Belegung {string.Join(", ", changed).DefaultIfEmpty("Standard")}");
        for (int m = 0; m < Pro3Layout.MacroSlots; m++)
            if (c.MacroHeader(i, m) is { } h)
                Console.WriteLine($"  Makro {m}: \"{h.Name}\" auf {Pro3Text.Printed(h.Trigger.ToString())}, {h.Steps} Schritte, " +
                                  (h.Cycles == Pro3Macro.Forever ? "endlos" : $"{h.Cycles}×"));
    }
}

static class Ext
{
    public static string DefaultIfEmpty(this string s, string d) => s.Length == 0 ? d : s;
}

/// <summary>Reports immediately on the calling thread (Progress&lt;T&gt; would post to the thread pool and reorder console output).</summary>
sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
