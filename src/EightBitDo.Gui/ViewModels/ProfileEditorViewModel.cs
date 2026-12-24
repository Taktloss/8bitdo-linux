using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EightBitDo.Devices.Pro3;

namespace EightBitDo.Gui.ViewModels;

/// <summary>Editable copy of one Pro 3 profile. Percent values map to raw bytes like the Windows UI;
/// untouched values keep their exact raw bytes.</summary>
public partial class ProfileEditorViewModel : ViewModelBase
{
    public int Index { get; }
    public string Number => $"Profil {Index + 1}";
    /// <summary>Slot number for the sidebar badge.</summary>
    public string Slot => (Index + 1).ToString();

    [ObservableProperty] private bool _exists;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private GamepadMode _mode = GamepadMode.XInput;

    // sticks 0..128, triggers 0..255 (raw)
    private byte _lsStart, _lsEnd, _rsStart, _rsEnd, _ltStart, _ltEnd, _rtStart, _rtEnd;
    private AxisRange _xrL = new(1, 100), _xrR = new(1, 100);

    [ObservableProperty] private int _rumbleLeft = 5;
    [ObservableProperty] private int _rumbleRight = 5;

    public ObservableCollection<SpecialOption> Specials { get; } = [];
    public ObservableCollection<KeyMapRow> Mapping { get; } = [];
    public ObservableCollection<MacroEditorViewModel> Macros { get; } = [];

    public static IReadOnlyList<string> Outputs { get; } =
        new[] { "-" }.Concat(Enum.GetValues<Pro3Button>().Where(b => b != 0).Select(b => b.ToString())).ToList();

    /// <summary>Output picker, grouped like on the controller; IsOn marks the selected key's output.</summary>
    public IReadOnlyList<OutputGroup> OutputGroups { get; } =
    [
        new("Aktionstasten", ["A", "B", "X", "Y"], 4, "X-Input-Namen: A = unten, B = rechts, X = links, Y = oben"),
        new("Schultern", ["L1", "R1", "L2", "R2"], 4),
        new("Stick-Klick", ["L3", "R3"], 4),
        new("Steuerkreuz", ["Up", "Down", "Left", "Right"], 4),
        new("System", ["Select", "Start", "Home", "Menu", "Screenshot"], 2),
    ];

    private void UpdateChips()
    {
        foreach (var g in OutputGroups)
        foreach (var c in g.Chips) c.IsOn = SelectedKey?.Output == c.Name;
    }

    private bool _loading;

    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private KeyMapRow? _selectedKey;
    [ObservableProperty] private bool _showBack;

    public ProfileEditorViewModel(int index)
    {
        Index = index;
        foreach (var (flag, label) in SpecialLabels)
        {
            var o = new SpecialOption(flag, label);
            o.PropertyChanged += (_, _) => Touch();
            Specials.Add(o);
        }
        Macros.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null)
                foreach (MacroEditorViewModel m in e.NewItems) m.PropertyChanged += (_, a) =>
                    {
                        // selecting a step, the recording display and the like change nothing in the profile
                        if (a.PropertyName is nameof(MacroEditorViewModel.Name) or nameof(MacroEditorViewModel.Trigger) or nameof(MacroEditorViewModel.Forever)
                            or nameof(MacroEditorViewModel.Cycles) or nameof(MacroEditorViewModel.IntervalMs) or nameof(MacroEditorViewModel.StepsText)) Touch();
                        UpdateMacroChoices();
                    };
            UpdateMacroChoices();
            OnPropertyChanged(nameof(HasMacros));
            OnPropertyChanged(nameof(MacroUsage));
            Touch();
        };
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(IsDirty) or nameof(SelectedKey) or nameof(ShowBack) or nameof(Header)
                or nameof(IsActive) or nameof(Exists) or nameof(DisplayName) or nameof(StatusText)
                or nameof(HasMacros) or nameof(MacroUsage) or nameof(SubText) or nameof(IsEmpty)
                or nameof(SelectedKeyIsBack) or nameof(ShowMacroChoice) or nameof(SelectedKeyMacro) or nameof(HasSelectedKeyMacro) or nameof(MacroHint)))
                Touch();
        };
        Load(null);
    }

    /// <summary>Counts every change by the user, to notice edits made while a save or read was running.</summary>
    public int Edits { get; private set; }

    /// <summary>Switches the layout without marking the profile as changed.</summary>
    public void SetUltimate(bool value)
    {
        bool was = _loading;
        _loading = true;
        try { IsUltimate = value; }
        finally { _loading = was; }
    }

    private void Touch()
    {
        if (_loading) return;
        Edits++;
        IsDirty = true;
    }

    /// <summary>Slot name for the list; empty slots show "leer".</summary>
    /// <summary>Profiles created by the Ultimate Software V1 have no name (field all 0xFF): show "Profil N" then.</summary>
    public string DisplayName => !(Exists || IsDirty) ? "leer" : string.IsNullOrWhiteSpace(Name) ? Number : Name;
    public string StatusText => (IsActive ? "aktiv" : "") + (IsDirty ? (IsActive ? " · " : "") + "ungespeichert" : "");
    /// <summary>Second line of the sidebar card.</summary>
    public string SubText => IsDirty ? (IsActive ? "Aktiv, ungespeichert" : "Ungespeichert") : !Exists ? "Leer" : IsActive ? "Aktiv am Controller" : "Gespeichert";
    public bool IsEmpty => !Exists && !IsDirty;
    public bool HasMacros => Macros.Count > 0;

    /// <summary>Ultimate Bluetooth: 20 key slots (no L4/R4 on top), macros only on P1/P2 without name or repeat.</summary>
    public bool IsUltimate
    {
        get => _isUltimate;
        set
        {
            if (!SetProperty(ref _isUltimate, value)) return;
            foreach (var r in Mapping) r.Exists = !value || r.Slot is not (Pro3KeySlot.P3 or Pro3KeySlot.P4);
            foreach (var m in Macros) m.IsUltimate = value;
            OnPropertyChanged(nameof(ShowMacroChoice));
            OnPropertyChanged(nameof(MacroUsage));
            foreach (var n in new[] { nameof(ShowFrontDrawing), nameof(ShowBackDrawing), nameof(ShowFrontPhoto),
                                      nameof(ShowBackPhoto), nameof(ShowUltimateFrontPhoto), nameof(ShowUltimateBackPhoto) })
                OnPropertyChanged(n);
            AddMacroCommand.NotifyCanExecuteChanged();
        }
    }
    private bool _isUltimate;

    /// <summary>Own skin photos: skins/pro3 for the Pro 3, skins/ultimate for the Ultimate; else the drawing.</summary>
    public bool ShowFrontDrawing => IsUltimate ? Skins.UltimateFrontPhoto == null : Skins.NoFrontPhoto;
    public bool ShowBackDrawing => IsUltimate ? Skins.UltimateBackPhoto == null : Skins.NoBackPhoto;
    public bool ShowFrontPhoto => !IsUltimate && Skins.HasFrontPhoto;
    public bool ShowBackPhoto => !IsUltimate && Skins.HasBackPhoto;
    public bool ShowUltimateFrontPhoto => IsUltimate && Skins.UltimateFrontPhoto != null;
    public bool ShowUltimateBackPhoto => IsUltimate && Skins.UltimateBackPhoto != null;

    public bool ShowMacroChoice => SelectedKeyIsBack;
    private int MacroLimit => IsUltimate ? UltimateMacros.Triggers.Length : Pro3Layout.MacroSlots;
    public string MacroUsage => $"{Macros.Count} von {MacroLimit} belegt";
    public string Header => Number + (Exists ? $" · {Name}" : " · leer") + (IsActive ? " ●" : "");

    partial void OnNameChanged(string value) => Refresh();
    partial void OnExistsChanged(bool value) => Refresh();
    partial void OnIsActiveChanged(bool value) => Refresh();
    partial void OnIsDirtyChanged(bool value) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(Header));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(SubText));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private SpecialOption Sp(Pro3Special f) => Specials.First(o => o.Flag == f);
    public SpecialOption InvertLeftX => Sp(Pro3Special.InvertLeftX);
    public SpecialOption InvertLeftY => Sp(Pro3Special.InvertLeftY);
    public SpecialOption InvertRightX => Sp(Pro3Special.InvertRightX);
    public SpecialOption InvertRightY => Sp(Pro3Special.InvertRightY);
    public SpecialOption SwapSticks => Sp(Pro3Special.SwapSticks);
    public SpecialOption SwapLeftStickDpad => Sp(Pro3Special.SwapLeftStickDpad);
    public SpecialOption SwapTriggers => Sp(Pro3Special.SwapTriggers);
    public SpecialOption VibrationSwitch => Sp(Pro3Special.Vibration);

    /// <summary>Special functions without their own page.</summary>
    public IEnumerable<SpecialOption> ExtraSpecials => Specials.Where(o => o.Flag is not (Pro3Special.InvertLeftX or
        Pro3Special.InvertLeftY or Pro3Special.InvertRightX or Pro3Special.InvertRightY or Pro3Special.SwapSticks or
        Pro3Special.SwapLeftStickDpad or Pro3Special.SwapTriggers or Pro3Special.Vibration));

    /// <summary>Key slots by index for the controller drawing.</summary>
    public KeyMapRow this[int i] => Mapping[i];

    [RelayCommand]
    private void SelectKey(KeyMapRow row)
    {
        if (SelectedKey != null) SelectedKey.IsSelected = false;
        SelectedKey = row;
        row.IsSelected = true;
        UpdateChips();
        UpdateMacroChoices();
    }

    // ------------------------------------------------------------- macros on the back buttons

    /// <summary>Macros can only be started by the back buttons PR, PL, L4, R4.</summary>
    public bool SelectedKeyIsBack => SelectedKey?.Slot is Pro3KeySlot.P1 or Pro3KeySlot.P2 or Pro3KeySlot.P3 or Pro3KeySlot.P4;

    private Pro3MacroTrigger? SelectedTrigger => SelectedKeyIsBack ? Enum.Parse<Pro3MacroTrigger>(SelectedKey!.Slot.ToString()) : null;

    /// <summary>Choices for the selected back button: every macro of this profile.</summary>
    public ObservableCollection<MacroChoice> MacroChoices { get; } = [];

    public string? SelectedKeyMacro => SelectedTrigger is { } t ? Macros.FirstOrDefault(m => m.Trigger == t)?.Name : null;
    public bool HasSelectedKeyMacro => SelectedKeyMacro != null;
    public string MacroHint => Macros.Count == 0
        ? "Noch keine Makros in diesem Profil – auf der Seite „Makros“ aufnehmen oder anlegen."
        : "Antippen legt das Makro auf diese Taste. Lag dort schon eins, tauschen die beiden ihre Tasten.";

    private void UpdateMacroChoices()
    {
        MacroChoices.Clear();
        if (SelectedTrigger is { } t)
            foreach (var m in Macros)
                MacroChoices.Add(new MacroChoice(m, m.Trigger == t,
                    m.Trigger == t ? "liegt auf dieser Taste" : $"liegt auf {ProfileEditorViewModel.TriggerText(m.Trigger)}"));
        OnPropertyChanged(nameof(SelectedKeyIsBack));
        OnPropertyChanged(nameof(SelectedKeyMacro));
        OnPropertyChanged(nameof(HasSelectedKeyMacro));
        OnPropertyChanged(nameof(MacroHint));
    }

    public static string TriggerText(Pro3MacroTrigger t) => t switch
    {
        Pro3MacroTrigger.P1 => "PR", Pro3MacroTrigger.P2 => "PL", Pro3MacroTrigger.P3 => "L4", Pro3MacroTrigger.P4 => "R4",
        _ => t.ToString(),
    };

    [RelayCommand]
    private void AssignMacro(MacroEditorViewModel? macro)
    {
        if (macro == null || SelectedTrigger is not { } t || macro.Trigger == t) return;
        // a trigger can start only one macro: the one already there takes the other's old button
        if (Macros.FirstOrDefault(m => m.Trigger == t) is { } other) other.Trigger = macro.Trigger;
        macro.Trigger = t;
        UpdateMacroChoices();
    }

    [RelayCommand]
    private void SetOutput(string output)
    {
        if (SelectedKey == null) return;
        SelectedKey.Output = output;
        UpdateChips();
    }

    // ------------------------------------------------------------- percent properties

    public int LeftStickDeadzone { get => P128(_lsStart); set => Set128(ref _lsStart, value); }
    public int LeftStickRange { get => P128(_lsEnd); set => Set128(ref _lsEnd, value); }
    public int RightStickDeadzone { get => P128(_rsStart); set => Set128(ref _rsStart, value); }
    public int RightStickRange { get => P128(_rsEnd); set => Set128(ref _rsEnd, value); }
    public int LeftTriggerStart { get => P255(_ltStart); set => Set255(ref _ltStart, value); }
    public int LeftTriggerEnd { get => P255(_ltEnd); set => Set255(ref _ltEnd, value); }
    public int RightTriggerStart { get => P255(_rtStart); set => Set255(ref _rtStart, value); }
    public int RightTriggerEnd { get => P255(_rtEnd); set => Set255(ref _rtEnd, value); }

    private static int P128(byte b) => (int)Math.Round(b * 100.0 / 128);
    private static int P255(byte b) => (int)Math.Round(b * 100.0 / 255);

    private void Set128(ref byte field, int pct, [System.Runtime.CompilerServices.CallerMemberName] string? prop = null)
    {
        if (P128(field) == pct) return;                    // keep exact raw value when unchanged
        field = (byte)(Math.Clamp(pct, 0, 100) * 128 / 100);
        OnPropertyChanged(prop);
    }

    private void Set255(ref byte field, int pct, [System.Runtime.CompilerServices.CallerMemberName] string? prop = null)
    {
        if (P255(field) == pct) return;
        field = (byte)(Math.Clamp(pct, 0, 100) * 255 / 100);
        OnPropertyChanged(prop);
    }

    // ------------------------------------------------------------- load / build

    public void Load(Pro3Profile? p, bool exists)
    {
        _loading = true;
        try { LoadCore(p, exists); }
        finally { _loading = false; }
        IsDirty = false;
    }

    public void Load(Pro3Profile? p) => Load(p, p != null);

    private void LoadCore(Pro3Profile? p, bool exists)
    {
        Exists = exists;
        p ??= IsUltimate
            ? new Pro3Profile { Name = $"Profil {Index + 1}", Mode = UltimateDefaults.Mode, Keys = UltimateDefaults.Keys(),
                                LeftTrigger = UltimateDefaults.Trigger, RightTrigger = UltimateDefaults.Trigger }
            : new Pro3Profile { Name = $"Profil {Index + 1}", Mode = GamepadMode.XInput, Keys = Pro3Defaults.Keys(GamepadMode.XInput) };
        Name = p.Name;
        Mode = p.Mode;
        (_lsStart, _lsEnd) = (p.LeftStick.Start, p.LeftStick.End);
        (_rsStart, _rsEnd) = (p.RightStick.Start, p.RightStick.End);
        var dt = IsUltimate ? UltimateDefaults.Trigger : Pro3Defaults.Trigger(p.Mode);
        (_ltStart, _ltEnd) = ((p.LeftTrigger ?? dt).Start, (p.LeftTrigger ?? dt).End);
        (_rtStart, _rtEnd) = ((p.RightTrigger ?? dt).Start, (p.RightTrigger ?? dt).End);
        (_xrL, _xrR) = (p.XRumbleLeft, p.XRumbleRight);
        RumbleLeft = Pro3Profile.RumbleToLevel(p.RumbleLeft);
        RumbleRight = Pro3Profile.RumbleToLevel(p.RumbleRight);
        foreach (var s in Specials) s.IsChecked = p.Special.HasFlag(s.Flag);

        var def = IsUltimate ? UltimateDefaults.Keys() : Pro3Defaults.Keys(p.Mode);
        if (Mapping.Count == 0)
            for (int i = 0; i < Pro3Layout.KeySlots; i++)
            {
                var row = new KeyMapRow((Pro3KeySlot)i, "", "") { Exists = !IsUltimate || (Pro3KeySlot)i is not (Pro3KeySlot.P3 or Pro3KeySlot.P4) };
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(KeyMapRow.Output)) Touch(); };
                Mapping.Add(row);
            }
        for (int i = 0; i < Pro3Layout.KeySlots; i++)
        {
            Mapping[i].Default = Pro3Text.FormatButtons(def[i]);
            Mapping[i].Output = Pro3Text.FormatButtons(p.Keys[i]);
        }
        SelectKey(Mapping[0]);

        foreach (var m in Macros) m.StopRecording();
        Macros.Clear();
        foreach (var m in p.Macros) Macros.Add(MacroEditorViewModel.From(m, IsUltimate));
        AddMacroCommand.NotifyCanExecuteChanged();

        foreach (var prop in new[] { nameof(LeftStickDeadzone), nameof(LeftStickRange), nameof(RightStickDeadzone),
                     nameof(RightStickRange), nameof(LeftTriggerStart), nameof(LeftTriggerEnd),
                     nameof(RightTriggerStart), nameof(RightTriggerEnd) })
            OnPropertyChanged(prop);
    }

    /// <summary>Builds the profile; throws FormatException with a readable message on invalid input.</summary>
    public Pro3Profile ToProfile()
    {
        // no name (e.g. created by the Ultimate Software V1, which has no name field): save as "Profil N"
        if (string.IsNullOrWhiteSpace(Name)) Name = Number;
        if (Name.Length > 16) throw new FormatException("Der Profilname darf höchstens 16 Zeichen haben");
        var keys = Mapping.Select(r => r.Exists ? Pro3Text.ParseButtons(r.Output) : 0u).ToArray();
        var special = Specials.Where(s => s.IsChecked).Aggregate(Pro3Special.None, (a, s) => a | s.Flag);
        if (special.HasFlag(Pro3Special.SwapSticks) && special.HasFlag(Pro3Special.SwapLeftStickDpad))
            throw new FormatException("„Sticks tauschen“ und „Linker Stick ↔ Steuerkreuz“ gehen nicht gleichzeitig");
        var triggers = Macros.Select(m => m.Trigger).ToList();
        if (triggers.Distinct().Count() != triggers.Count) throw new FormatException("Zwei Makros liegen auf derselben Taste");
        var macros = Macros.Select(m => m.ToMacro()).ToList();
        if (IsUltimate && UltimateMacros.Problem(macros) is { } problem) throw new FormatException(problem);
        return new Pro3Profile
        {
            Name = Name.Trim(), Mode = Mode, Keys = keys,
            LeftStick = new(_lsStart, _lsEnd), RightStick = new(_rsStart, _rsEnd),
            LeftTrigger = new(_ltStart, _ltEnd), RightTrigger = new(_rtStart, _rtEnd),
            RumbleLeft = Pro3Profile.RumbleLevel(RumbleLeft), RumbleRight = Pro3Profile.RumbleLevel(RumbleRight),
            XRumbleLeft = _xrL, XRumbleRight = _xrR,
            Special = special,
            Macros = macros,
        };
    }

    [RelayCommand]
    private void ResetMapping()
    {
        foreach (var r in Mapping) r.Output = r.Default;
        UpdateChips();
    }

    [RelayCommand(CanExecute = nameof(CanAddMacro))]
    private void AddMacro()
    {
        var used = Macros.Select(m => m.Trigger).ToHashSet();
        var free = (IsUltimate ? UltimateMacros.Triggers : Enum.GetValues<Pro3MacroTrigger>()).FirstOrDefault(t => !used.Contains(t), Pro3MacroTrigger.P1);
        Macros.Add(new MacroEditorViewModel { IsUltimate = IsUltimate, Name = $"Makro {Macros.Count + 1}", Trigger = free, StepsText = "A 100\n- 100\nB 100\n" });
        AddMacroCommand.NotifyCanExecuteChanged();
    }

    private bool CanAddMacro() => Macros.Count < MacroLimit;

    [RelayCommand]
    private void RemoveMacro(MacroEditorViewModel m)
    {
        m.StopRecording();
        Macros.Remove(m);
        AddMacroCommand.NotifyCanExecuteChanged();
    }

    private static readonly (Pro3Special, string)[] SpecialLabels =
    [
        (Pro3Special.InvertLeftX, "Linker Stick X invertieren"),
        (Pro3Special.InvertLeftY, "Linker Stick Y invertieren"),
        (Pro3Special.InvertRightX, "Rechter Stick X invertieren"),
        (Pro3Special.InvertRightY, "Rechter Stick Y invertieren"),
        (Pro3Special.SwapSticks, "Sticks links ↔ rechts tauschen"),
        (Pro3Special.SwapLeftStickDpad, "Linker Stick ↔ Steuerkreuz"),
        (Pro3Special.SwapTriggers, "L2 ↔ R2 tauschen"),
        (Pro3Special.FourWay, "4-Wege-Modus"),
        (Pro3Special.Deadzone, "Totzonen-Option"),
        (Pro3Special.RightStickAsTriggers, "Rechter Stick als Trigger"),
        (Pro3Special.TriggerAndroid, "Trigger im Android-Modus"),
        (Pro3Special.MotionEnhance, "Motion Enhance"),
        (Pro3Special.Vibration, "Vibrationsschalter"),
        (Pro3Special.Sleep, "Sleep"),
        (Pro3Special.SocdUpward, "SOCD: oben gewinnt"),
        (Pro3Special.SocdFront, "SOCD: erste gewinnt"),
        (Pro3Special.SocdAfter, "SOCD: letzte gewinnt"),
    ];
}

public partial class SpecialOption(Pro3Special flag, string label) : ObservableObject
{
    public Pro3Special Flag { get; } = flag;
    public string Label { get; } = label;
    [ObservableProperty] private bool _isChecked;
}

public partial class KeyMapRow(Pro3KeySlot slot, string output, string @default) : ObservableObject
{
    public Pro3KeySlot Slot { get; } = slot;

    /// <summary>Held on the controller right now (live button test).</summary>
    [ObservableProperty] private bool _isPressed;

    /// <summary>Live test running, but this key is never reported in live mode (top R4/L4): shown dimmed.</summary>
    [ObservableProperty] private bool _liveBlind;

    /// <summary>False for keys the connected controller does not have (L4/R4 on the Ultimate).</summary>
    [ObservableProperty] private bool _exists = true;

    /// <summary>The controller does not report these keys in live mode, even when they are mapped.</summary>
    public bool NotInLiveReport => Slot is Pro3KeySlot.P3 or Pro3KeySlot.P4;

    /// <summary>Long name (picker header).</summary>
    public string Label { get; } = slot switch
    {
        Pro3KeySlot.P1 => "PR – Paddle hinten rechts",
        Pro3KeySlot.P2 => "PL – Paddle hinten links",
        Pro3KeySlot.P3 => "L4 – kleine Taste oben links",
        Pro3KeySlot.P4 => "R4 – kleine Taste oben rechts",
        Pro3KeySlot.Menu => "Stern-Taste (links unten)",
        Pro3KeySlot.Home => "Home (rechts unten)",
        Pro3KeySlot.Up => "Steuerkreuz hoch",
        Pro3KeySlot.Down => "Steuerkreuz runter",
        Pro3KeySlot.Left => "Steuerkreuz links",
        Pro3KeySlot.Right => "Steuerkreuz rechts",
        _ => slot.ToString(),
    };

    /// <summary>Short label printed on the controller drawing.</summary>
    public string Short { get; } = slot switch
    {
        Pro3KeySlot.P1 => "PR", Pro3KeySlot.P2 => "PL", Pro3KeySlot.P3 => "L4", Pro3KeySlot.P4 => "R4",
        Pro3KeySlot.Menu => "★", Pro3KeySlot.Home => "⌂",
        Pro3KeySlot.Up => "↑", Pro3KeySlot.Down => "↓", Pro3KeySlot.Left => "←", Pro3KeySlot.Right => "→",
        Pro3KeySlot.Select => "−", Pro3KeySlot.Start => "+",
        _ => slot.ToString(),
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged))]
    private string _default = @default;

    public IReadOnlyList<string> Choices => ProfileEditorViewModel.Outputs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsChanged), nameof(Badge))]
    private string _output = output;

    [ObservableProperty] private bool _isSelected;

    public bool IsChanged => Output != Default;

    /// <summary>What the key sends, shown next to it on the drawing.</summary>
    public string Badge => Output == "-" ? "–" : Output;
}

public partial class MacroEditorViewModel : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private Pro3MacroTrigger _trigger = Pro3MacroTrigger.P1;
    [ObservableProperty] private bool _forever;
    [ObservableProperty] private int _cycles = 1;
    [ObservableProperty] private int _intervalMs;
    [ObservableProperty] private string _stepsText = "";

    public static IReadOnlyList<Pro3MacroTrigger> Triggers { get; } = Enum.GetValues<Pro3MacroTrigger>();

    /// <summary>Ultimate: only P1/P2, no name stored, no repeat; recording goes through the gamepad mode.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TriggerChoices))]
    private bool _isUltimate;

    public IReadOnlyList<Pro3MacroTrigger> TriggerChoices => IsUltimate ? UltimateMacros.Triggers : Triggers;

    public static string TriggerName(Pro3MacroTrigger t) => t switch
    {
        Pro3MacroTrigger.P1 => "PR", Pro3MacroTrigger.P2 => "PL",
        Pro3MacroTrigger.P3 => "L4", Pro3MacroTrigger.P4 => "R4", _ => t.ToString(),
    };

    public static MacroEditorViewModel From(Pro3Macro m, bool ultimate = false) => new()
    {
        IsUltimate = ultimate,
        Name = m.Name, Trigger = m.Trigger, Forever = m.Cycles == Pro3Macro.Forever,
        Cycles = m.Cycles == Pro3Macro.Forever ? 1 : (int)m.Cycles, IntervalMs = (int)m.IntervalMs,
        StepsText = Pro3Text.FormatSteps(m.Steps),
    };

    public Pro3Macro ToMacro()
    {
        var steps = Pro3Text.ParseSteps(StepsText);
        if (steps.Count == 0) throw new FormatException($"Makro „{Name}“ hat keine Schritte");
        if (Name.Length > 16) throw new FormatException($"Makroname „{Name}“ ist länger als 16 Zeichen");
        if (IsUltimate) return new Pro3Macro(Name, Trigger, steps);
        return new Pro3Macro(Name, Trigger, steps, Forever ? Pro3Macro.Forever : (uint)Math.Clamp(Cycles, 1, 99),
            (uint)Math.Clamp(IntervalMs, 0, 60000));
    }
}

public record OutputGroup(string Title, IReadOnlyList<OutputChip> Chips, int Columns, string? Hint)
{
    public OutputGroup(string title, string[] names, int columns, string? hint = null)
        : this(title, names.Select(n => new OutputChip(n)).ToList(), columns, hint) { }

    public bool HasHint => Hint != null;
}

public partial class OutputChip(string name) : ObservableObject
{
    public string Name { get; } = name;
    public string Text { get; } = name switch
    {
        "Up" => "↑", "Down" => "↓", "Left" => "←", "Right" => "→",
        "Menu" => "★ Stern", "Home" => "⌂ Home", "Screenshot" => "Screenshot", _ => name,
    };
    public string Tip { get; } = name switch
    {
        "Up" => "Steuerkreuz hoch", "Down" => "Steuerkreuz runter", "Left" => "Steuerkreuz links",
        "Right" => "Steuerkreuz rechts", "Menu" => "Stern-Taste", _ => name,
    };
    [ObservableProperty] private bool _isOn;
}

public record MacroChoice(MacroEditorViewModel Macro, bool IsOn, string Where)
{
    public string Name => Macro.Name;
}
