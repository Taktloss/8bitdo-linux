using EightBitDo.Devices.Pro3;
using EightBitDo.Hid;

namespace EightBitDo.Devices;

public enum PadKind
{
    /// <summary>Pro 3 behind its receiver or on the cable: fully configurable.</summary>
    Pro3,
    /// <summary>Ultimate on the cable, already in config mode.</summary>
    UltimateConfig,
    /// <summary>Ultimate as a normal gamepad: has to be switched into config mode first.</summary>
    UltimateGamepad,
    /// <summary>Known layout, display only (<see cref="ReadOnlyPad"/>).</summary>
    ReadOnly,
    /// <summary>Poses as an Xbox 360 controller: button test only.</summary>
    XboxMode,
    /// <summary>Seen, but there is nothing to open.</summary>
    Info,
}

/// <summary>One entry of the start menu.</summary>
/// <param name="Key">Stays the same when the device re-enumerates (pad switched on, config mode), unlike the node path.</param>
public sealed record ConnectedPad(string Key, PadKind Kind, string Title, string Detail, HidrawInfo? Hid = null, XboxModePad? Xbox = null)
{
    private const ushort PidReceiverIdle = 0x3109;

    public bool CanOpen => Kind != PadKind.Info;
    public string? Path => Hid?.DevicePath ?? Xbox?.EventPath;

    /// <summary>Has profiles that can be edited here.</summary>
    public bool IsConfigurable => Kind is PadKind.Pro3 or PadKind.UltimateConfig or PadKind.UltimateGamepad;

    public bool SameAs(ConnectedPad? o) =>
        o != null && (Key, Kind, Title, Detail, Path) == (o.Key, o.Kind, o.Title, o.Detail, o.Path);

    /// <summary>Everything that is plugged in right now (sysfs only, sends nothing).</summary>
    public static List<ConnectedPad> FindAll() =>
        List(HidrawEnumerator.Find8BitDoConfigInterfaces(), UltimateSwitch.FindXInput() != null, XboxModePad.FindAll());

    public static List<ConnectedPad> List(IEnumerable<HidrawInfo> config, bool ultimateGamepad, IEnumerable<XboxModePad> xbox)
    {
        var all = config.ToList();
        var readOnly = ReadOnlyPad.Candidates(all).ToHashSet();
        var list = new List<ConnectedPad>();
        foreach (var i in all)
            list.Add(i switch
            {
                _ when Pro3Device.IsUltimateCable(i) => new("ultimate", PadKind.UltimateConfig, "Ultimate Bluetooth",
                    "Im Einstellungsmodus – sendet gerade keine Eingaben", i),
                _ when Pro3Device.IsPro3(i) => Pro3Device.IsReceiver(i)
                    ? new("pro3-receiver", PadKind.Pro3, "Pro 3",
                        i.ProductId == PidReceiverIdle ? "Receiver · Controller aus oder am Kabel" : "Receiver · Controller an", i)
                    : new("pro3-kabel", PadKind.Pro3, "Pro 3", "Am USB-Kabel", i),
                _ when readOnly.Contains(i) => new("pad", PadKind.ReadOnly, PadModel.FromPid(i.ProductId)?.Name ?? Clean(i.Name),
                    "Nur Anzeige, ungetestet", i),
                { ProductId: PidReceiverIdle } when i.Name.Contains("Ultimate", StringComparison.OrdinalIgnoreCase) =>
                    new("dock", PadKind.Info, "Ultimate-Empfänger", "Zum Einstellen den Controller per USB-Kabel anschließen", i),
                _ => new("info", PadKind.Info, Clean(i.Name), "Wird noch nicht unterstützt – eine Diagnose-Datei hilft beim Einbauen", i),
            });
        if (ultimateGamepad && !list.Any(p => p.Kind == PadKind.UltimateConfig))
            list.Add(new("ultimate", PadKind.UltimateGamepad, "Ultimate Bluetooth", "Als Gamepad verbunden"));
        list.AddRange(xbox.Select(x => new ConnectedPad("xbox-" + x.Name, PadKind.XboxMode, x.Name, "Am USB-Kabel · nur Tastentest", Xbox: x)));

        // two of the same kind still need different keys
        var seen = new Dictionary<string, int>();
        return list.Select(p =>
        {
            int n = seen[p.Key] = seen.GetValueOrDefault(p.Key) + 1;
            return n == 1 ? p : p with { Key = $"{p.Key}#{n}", Title = $"{p.Title} ({n})" };
        }).OrderBy(p => p.CanOpen ? 0 : 1).ToList();
    }

    private static string Clean(string name)
    {
        name = name.Trim();
        while (name.StartsWith("8BitDo ", StringComparison.OrdinalIgnoreCase)) name = name[7..].Trim();
        return name == "" ? "8BitDo-Gerät" : name;
    }
}

/// <summary>Decides which controller is open: a single one opens by itself, with several the user picks.</summary>
public sealed class PadChooser
{
    /// <summary>A re-enumerating device may be missing this many checks in a row before its page closes.</summary>
    private const int Grace = 2;
    private static readonly TimeSpan ReturnWindow = TimeSpan.FromSeconds(30);

    private List<ConnectedPad> _last = [];
    /// <summary>Other devices that were already there when the open one vanished; they are not it coming back.</summary>
    private HashSet<string> _others = [];
    private int _openable, _missing;
    private string? _returnTo;
    private DateTime _returnUntil;

    /// <summary>null = start menu</summary>
    public ConnectedPad? Current { get; private set; }

    public void Open(ConnectedPad? pad) { Current = pad; _missing = 0; _returnTo = null; }

    public void Update(IReadOnlyList<ConnectedPad> pads, DateTime now)
    {
        int before = _openable;
        var open = pads.Where(p => p.CanOpen).ToList();
        var last = _last;
        _last = open;
        _openable = open.Count;
        if (Current is { } cur)
        {
            // of two identical pads the keys can change places when one is unplugged, so the node decides first
            if (_missing == 0) _others = last.Where(p => p.Path != null && p.Path != cur.Path).Select(p => p.Path!).ToHashSet();
            var again = open.FirstOrDefault(p => p.Path != null && p.Path == cur.Path && BaseKey(p.Key) == BaseKey(cur.Key)) ?? Returned(open, cur.Key);
            if (again != null)
            {
                _missing = 0;
                if (!again.SameAs(cur)) Current = again;
                return;
            }
            if (cur.Kind != PadKind.XboxMode && ++_missing < Grace) return;
            Open(null);
            _returnTo = cur.Key;
            _returnUntil = now + ReturnWindow;
            return;
        }
        if (_returnTo != null && now <= _returnUntil && Returned(open, _returnTo) is { } back) Open(back);
        else if (before == 0 && open.Count == 1) Open(open[0]);
    }

    private ConnectedPad? Returned(List<ConnectedPad> open, string key) =>
        open.FirstOrDefault(p => BaseKey(p.Key) == BaseKey(key) && (p.Path == null || !_others.Contains(p.Path)));

    private static string BaseKey(string key) => key.Split('#')[0];
}
