# Firmware-Seite Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** GUI-Seite „Firmware“, die neue Versionen automatisch findet und Pro 3 sowie Ultimate BT flasht.

**Architecture:** Update-Suche und Flash-Abläufe wandern als wiederverwendbare Klassen nach `EightBitDo.Firmware`
(bzw. `EightBitDo.Devices` für Geräte-Abfragen). CLI und GUI rufen dieselben Klassen. Die GUI bekommt ein eigenes
ViewModel und eine Seite im bestehenden Stil.

**Tech Stack:** .NET 8, Avalonia 11.3, CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-12-firmware-page-design.md`

## Global Constraints
- Kein Flash ohne ausdrückliche Bestätigung; nie automatisch flashen.
- Downloads nur nach `~/.local/share/8bitdo-linux/firmware/`; nichts von 8BitDo ins Repo.
- Auto-Suche höchstens einmal pro 24 h; „Jetzt suchen“ ignoriert die Sperre.
- Flash nur Pro 3 (Pad, App-Modus, Receiver angesteckt, Backup vorher) und Ultimate (Bootloader, Boot-PID 0x6007).
- Receiver/Dock: nur Anzeige.
- Während eines Flashs kein anderer Gerätezugriff der GUI (Live-Test stoppen, Polling über `Busy` sperren).
- Texte deutsch, Stil wie bestehende Seiten.

## Review Focus
- Kein Internet / Server-Fehler → Karte zeigt „Suche fehlgeschlagen“, App bleibt bedienbar (Test in Task 1).
- Versionsvergleich „1.9“ vs „1.10“ muss numerisch sein, nicht als Text (Test in Task 1).
- Bootloader erscheint nicht innerhalb von 120 s → sauberer Abbruch mit Hinweis, kein Hängen (Test in Task 3).
- Flash schlägt mitten drin fehl → Fehlermeldung mit Hinweis „Bootloader bleibt, erneut versuchen“ (Test in Task 3).
- Pro-3-Flash ohne angesteckten Receiver → Ablehnung mit Erklärung, wie in der CLI (Test in Task 3).

---

### Task 1: Update-Suche mit Tagessperre

**Files:**
- Create: `src/EightBitDo.Firmware/UpdateCheck.cs`
- Test: `tests/EightBitDo.Tests/UpdateCheckTests.cs`

**Interfaces:**
- Produces:
  - `static int FirmwareVersion.ToNumber(string v)` – "1.11" → 111, "2.02" → 202, "1.9" → 109.
  - `interface IFirmwareSource { Task<IReadOnlyList<FirmwareInfo>> ListAsync(FirmwareTarget t, bool beta = false, CancellationToken ct = default); }` – `FirmwareServer` implementiert es.
  - `record LatestFirmware(FirmwareTarget Target, FirmwareInfo? Latest, string? Error)`.
  - `sealed class UpdateCheck(IFirmwareSource src, string cachePath)` mit
    `bool IsDue(DateTimeOffset now)`, `Task<IReadOnlyList<LatestFirmware>> CheckAsync(IEnumerable<FirmwareTarget> targets, DateTimeOffset now, CancellationToken ct)` (speichert Zeitpunkt + Ergebnis als JSON in `cachePath`), `IReadOnlyList<LatestFirmware> Cached()`.
  - Standard-Cachepfad: `~/.local/share/8bitdo-linux/firmware/check.json`.

- [ ] **Step 1: Tests** `Version_numbers_compare_numerically` (ToNumber("1.10") > ToNumber("1.9")), `Due_after_24h_only` (nach Check: IsDue(now+23h) false, IsDue(now+25h) true, ohne Cache true), `Server_error_is_reported_per_target` (Fake-Quelle wirft für UltimateBt → Error != null, Pro3 trotzdem Latest), `Latest_is_highest_version` (Liste 1.09, 1.11, 1.10 → 1.11), `Cache_roundtrip` (neue Instanz liefert dasselbe in `Cached()`).
- [ ] **Step 2:** `dotnet test --filter UpdateCheck` → FAIL (Typen fehlen).
- [ ] **Step 3:** Implementieren; `FirmwareServer : IFirmwareSource` ergänzen.
- [ ] **Step 4:** `dotnet test` → alle grün.

### Task 2: Installierte Versionen erkennen

**Files:**
- Create: `src/EightBitDo.Devices/InstalledFirmware.cs`
- Test: `tests/EightBitDo.Tests/InstalledFirmwareTests.cs`

**Interfaces:**
- Consumes: `Pro3Device.Find()`, `Pro3Device.Open(info)`, `ReadVersion()` (Firmware, PadProductId), `HidrawEnumerator.Enumerate()`.
- Produces:
  - `record InstalledDevice(FirmwareTarget Target, string? Version, string Note)` (Version null = nicht lesbar; Note z. B. „im Bootloader lesbar“).
  - `static IReadOnlyList<InstalledDevice> InstalledFirmware.Read()` – PadProductId 0x6009 → Pro3, 0x600A → Pro3Adapter; Ultimate-Dock (2dc8:3109 mit Namen „Ultimate Wireless“) → Version über Abfrage; 2dc8:3106 vorhanden → UltimateBt mit Version null, Note „im Normalbetrieb nicht lesbar“.
  - `static string? InstalledFirmware.ParseDockVersion(ReadOnlySpan<byte> reply)` – Antwort auf `81 05 00 21 01 00 …`: Report-ID 0x02, Version = Byte 2 (0x68 → "1.04"); sonst null.
- Hinweis: Pro-3-Receiver und Ultimate-Dock haben beide 2dc8:3109; unterscheiden über den Gerätenamen („Pro 3 Receiver“ vs. „Ultimate Wireless Controller“).

- [ ] **Step 1: Tests** `Parses_dock_reply` (Bytes `02 22 68 00 00 80 23 00 01 53` → "1.04"), `Rejects_other_reports` (Report-ID 0x81 → null).
- [ ] **Step 2:** FAIL. **Step 3:** implementieren (Gerätezugriff in try/catch, ein Gerät, das nicht antwortet, wird übersprungen). **Step 4:** grün.
- [ ] **Step 5:** Am Gerät: `8bitdo-cli fw installed` (neuer Unterbefehl, gibt die Liste aus) zeigt den Ultimate-Dock bzw. Pro 3.

### Task 3: Flash-Abläufe als gemeinsame Klassen

**Files:**
- Create: `src/EightBitDo.Devices/FirmwareUpdates.cs` (braucht Pro3Device und Firmware-Projekt)
- Modify: `src/EightBitDo.Cli/Program.cs` (`fw flash`, `fw ultimate` rufen die neuen Klassen), `HidRawBootPort` nach `FirmwareUpdates.cs` verschieben
- Test: `tests/EightBitDo.Tests/FirmwareUpdateTests.cs`

**Interfaces:**
- Produces:
  - `record FlashProgress(int Percent, string Step)`.
  - `static class Pro3Update`: `Pro3Target Prepare(FirmwareFile fw, bool allowWithoutReceiver = false)` (findet Pad per Kabel, prüft Receiver, legt Backup an; wirft `InvalidOperationException` mit den CLI-Texten), `record Pro3Target(HidrawInfo Pad, double Before, string Backup)`, `FlashResult Run(Pro3Target t, FirmwareFile fw, IProgress<FlashProgress>? p)`.
  - `static class UltimateUpdate`: `Task<HidrawInfo?> WaitForBootloaderAsync(TimeSpan timeout, CancellationToken ct, Func<IEnumerable<HidrawInfo>>? enumerate = null)`, `void Run(HidrawInfo boot, FirmwareFile fw, IProgress<FlashProgress>? p)` (nutzt `UltimateBootFlasher`, prüft Boot-PID).
- [ ] **Step 1: Tests** `Wait_times_out_cleanly` (Enumerator liefert nie 3208, Timeout 300 ms → null), `Wait_finds_bootloader` (liefert beim 3. Aufruf ein 3208-Gerät), `Flash_failure_keeps_hint` (Fake-Bootloader bestätigt Schreiben nicht → `IOException`, Text enthält „erneut“).
- [ ] **Step 2:** FAIL. **Step 3:** implementieren, CLI umstellen (Ausgaben unverändert). **Step 4:** `dotnet test` grün; `8bitdo-cli fw simulate` unverändert.

### Task 4: GUI-Seite „Firmware“

**Files:**
- Create: `src/EightBitDo.Gui/ViewModels/FirmwareViewModel.cs`, `src/EightBitDo.Gui/Views/FirmwarePage.axaml(.cs)`
- Modify: `ViewModels/MainWindowViewModel.cs` (`Page.Firmware`, `IsFirmware`, `Firmware`-Property, Auto-Suche nach dem Start), `Views/MainWindow.axaml` (Nav-Eintrag „Firmware“ mit Punkt bei Update, Seite einhängen)

**Interfaces:**
- Consumes: Task 1–3.
- Produces: `FirmwareViewModel` mit `ObservableCollection<FirmwareCard> Cards`, `bool HasUpdate`, `IAsyncRelayCommand CheckNowCommand`, `IAsyncRelayCommand<FirmwareCard> UpdateCommand`; `FirmwareCard`: Title, Installed, Latest, Date, Notes, `bool UpdateAvailable`, `bool CanFlash`, Status, Progress.
- Verhalten:
  - Start: `UpdateCheck.IsDue` → im Hintergrund suchen; sonst `Cached()` anzeigen.
  - „Aktualisieren“: Bestätigungsdialog mit Geräte-spezifischer Anleitung (Pro 3: „Pad per Kabel, Receiver angesteckt, Oberfläche greift sonst nicht zu“; Ultimate: „Controller aus, L1 + R1 + Start halten, Kabel einstecken“), Download, dann Flash in `Task.Run`; vorher `StopLiveTestAsync`, `Busy = true`; Fortschritt auf der Karte; am Ende Erfolg/Fehler.
  - Ultimate „installiert“ unbekannt → Update-Knopf immer anbieten („neueste installieren“).
- [ ] **Step 1:** Bauen, `./install.sh`, GUI neu starten (`pgrep -x 8bitdo-gui` → kill, `setsid nohup 8bitdo-gui &`).
- [ ] **Step 2:** Manuell: Seite zeigt Karten, „Jetzt suchen“ füllt neueste Versionen, ohne Netzwerk erscheint Fehlertext.
- [ ] **Step 3:** README-Abschnitt „Firmware in der Oberfläche“.
