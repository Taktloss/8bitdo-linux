using System.Buffers.Binary;
using EightBitDo.Devices.Pro3;
using EightBitDo.Firmware;
using EightBitDo.Hid;
using EightBitDo.Protocol;

namespace EightBitDo.Devices;

/// <summary>Lets only the two read commands through; everything else throws before it reaches the device.</summary>
public sealed class ReadOnlyTransport(IReportTransport inner) : IReportTransport
{
    public void Write(ReadOnlySpan<byte> frame)
    {
        ushort cmd = frame.Length >= 4 && frame[0] == Frame.OutReportId && frame[1] == Frame.Marker
            ? BinaryPrimitives.ReadUInt16LittleEndian(frame[2..]) : (ushort)0;
        if (cmd is not (Cmd.ReadConfig or Cmd.Version))
            throw new InvalidOperationException("Dieser Controller wird nur gelesen – Schreibbefehl blockiert");
        inner.Write(frame);
    }

    public int Read(Span<byte> buffer, int timeoutMs) => inner.Read(buffer, timeoutMs);
    public void Dispose() => inner.Dispose();
}

/// <summary>What was read from one of the <see cref="PadModel"/> controllers.</summary>
public sealed record PadSnapshot(PadModel Model, ushort UsbPid, double? Firmware, byte[] Image, bool Simulated)
{
    public Pro3Config Config { get; } = Model.ToPro3(Image);
    public IReadOnlyList<string> Problems { get; } = Model.LayoutProblems(Image);

    /// <summary>Backups carry the model in the name; they are never written to a device by this tool.</summary>
    public string Save() => Backups.Save(Image, Model.Key);

    /// <summary>Prefilled GitHub issue (opened in the browser, sent by the user). Holds no names or settings.</summary>
    public string IssueUrl()
    {
        int used = Enumerable.Range(0, Pro3Layout.ProfileCount).Count(Config.IsEnabled);
        var body = $"""
            **Controller:** {Model.Name} (USB 2dc8:{UsbPid:x4}, Pad 0x{Model.PadPid:X4})
            **Firmware:** {(Firmware is { } f ? f.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) : "unbekannt")}
            **Programmversion:** {AppUpdateCheck.Current}
            **Gelesen:** {Image.Length} Byte, {used} Profile belegt
            **Aufbau:** {(Problems.Count == 0 ? "passt" : "passt nicht: " + string.Join(", ", Problems))}

            **Stimmt die Anzeige mit der 8BitDo-Software überein?**
            - [ ] Profilnamen
            - [ ] Belegung (welche Taste ist „Zusatztaste 1–4“?)
            - [ ] Sticks und Trigger
            - [ ] Vibration
            - [ ] Makros
            """;
        return $"{AppUpdateCheck.RepoUrl}/issues/new?title={Uri.EscapeDataString($"Controller-Test: {Model.Name}")}&body={Uri.EscapeDataString(body)}";
    }
}

/// <summary>Finds and reads controllers other than the Pro 3 and the Ultimate Bluetooth. Never writes.</summary>
public static class ReadOnlyPad
{
    /// <summary>Shared by several pads behind a receiver; only the version answer tells which one it is.</summary>
    private const ushort PidXInput = 0x310B;

    /// <summary>Interfaces that may belong to such a pad (sysfs only, sends nothing).</summary>
    public static IEnumerable<HidrawInfo> Candidates() => Candidates(HidrawEnumerator.Find8BitDoConfigInterfaces());

    public static IEnumerable<HidrawInfo> Candidates(IEnumerable<HidrawInfo> all) => all.Where(i =>
        !Pro3Device.IsPro3(i) && !Pro3Device.IsUltimateCable(i) && (i.ProductId == PidXInput || PadModel.FromPid(i.ProductId) != null));

    /// <summary>Asks for the version, then reads the config; null when it is none of the known pads.</summary>
    public static PadSnapshot? Read(HidrawInfo info) => Read(new HidrawDevice(info.DevicePath), info.ProductId);

    public static PadSnapshot? Read(IReportTransport transport, ushort usbPid, bool simulated = false)
    {
        using var client = new AdvanceClient(new ReadOnlyTransport(transport));
        var version = client.ReadVersion();
        // what the pad says about itself wins; without an answer only an unambiguous USB PID counts
        var model = version != null ? PadModel.FromPid(version.PadProductId) : PadModel.FromPid(usbPid);
        return model == null ? null : new PadSnapshot(model, usbPid, version?.Firmware, client.ReadConfig(model.Size), simulated);
    }

    /// <summary>A made-up Ultimate 2 for trying the display without the hardware.</summary>
    public static PadSnapshot Demo() => Read(new SimulatedPad(PadModel.Ultimate2), 0x310B, simulated: true)!;
}

/// <summary>Answers the read commands like the pads are expected to (re/PROTOCOL.md), for tests and the demo.</summary>
public sealed class SimulatedPad : IReportTransport
{
    private readonly PadModel _model;
    private readonly byte[] _image;
    private readonly Queue<byte[]> _answers = new();
    public List<ushort> Commands { get; } = [];

    public SimulatedPad(PadModel model, byte[]? image = null)
    {
        _model = model;
        _image = image ?? DemoImage(model);
    }

    public static byte[] DemoImage(PadModel m)
    {
        var pro = Pro3Config.Factory();
        var keys = Pro3Defaults.Keys(GamepadMode.XInput).ToArray();
        keys[(int)Pro3KeySlot.P1] = (uint)Pro3Button.A;
        keys[(int)Pro3KeySlot.L3] = (uint)(Pro3Button.L1 | Pro3Button.R1);
        pro.SetProfile(0, new Pro3Profile { Name = "Beispiel", Mode = GamepadMode.XInput, Keys = keys,
            Macros = [new Pro3Macro("Kombo", Pro3MacroTrigger.P2, [new MacroStep(100, 1, 0, MacroStep.Centre, MacroStep.Centre)], 1, 0)] });
        var src = pro.ToArray();
        var img = new byte[m.Size];
        Array.Fill(img, (byte)0xFF);
        src.AsSpan(0, Pro3Layout.Macro).CopyTo(img);
        src.AsSpan(Pro3Layout.RecMacro, Pro3Layout.ProfileCount * Pro3Layout.RecMacroSize).CopyTo(img.AsSpan(m.RecMacro));
        src.AsSpan(Pro3Layout.XRumble, Pro3Layout.ProfileCount * Pro3Layout.XRumbleSize).CopyTo(img.AsSpan(m.XRumble));
        return img;
    }

    public void Write(ReadOnlySpan<byte> frame)
    {
        ushort cmd = BinaryPrimitives.ReadUInt16LittleEndian(frame[2..]);
        Commands.Add(cmd);
        if (cmd == Cmd.Version) Answer(cmd, [100, 0, 0, 0, (byte)_model.PadPid, (byte)(_model.PadPid >> 8)], 6, 0);
        if (cmd != Cmd.ReadConfig) return;
        int len = BinaryPrimitives.ReadUInt16LittleEndian(frame[6..]), off = (int)BinaryPrimitives.ReadUInt32LittleEndian(frame[14..]);
        Answer(cmd, _image.AsSpan(off, Math.Min(len, _image.Length - off)), BinaryPrimitives.ReadUInt32LittleEndian(frame[10..]), (uint)off);
    }

    private void Answer(ushort cmd, ReadOnlySpan<byte> data, uint total, uint offset)
    {
        var r = new byte[Frame.ReportSize];
        r[0] = Frame.InReportId; r[1] = Frame.Marker; r[2] = 4;
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), cmd);
        BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(6), (ushort)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(10), total);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(14), offset);
        data.CopyTo(r.AsSpan(Frame.HeaderSize));
        _answers.Enqueue(r);
    }

    public int Read(Span<byte> buffer, int timeoutMs)
    {
        if (!_answers.TryDequeue(out var r)) return 0;
        r.CopyTo(buffer);
        return r.Length;
    }

    public void Dispose() { }
}
