using System.Buffers.Binary;
using EightBitDo.Devices;
using EightBitDo.Devices.Pro3;
using EightBitDo.Firmware;
using EightBitDo.Hid;
using EightBitDo.Protocol;

namespace EightBitDo.Tests;

/// <summary>Regression tests for the findings of the 1.7.0 review.</summary>
public class SafetyTests
{
    /// <summary>Device memory behind the protocol; can answer a chosen request too late or leave out the echo.</summary>
    sealed class Memory(byte[] data, bool echo = true) : IReportTransport
    {
        private readonly Queue<byte[]?> _queue = new();
        private byte[]? _late;
        public int LateAt { get; init; } = -1;
        private bool _wasLate;

        public void Write(ReadOnlySpan<byte> f)
        {
            ushort cmd = BinaryPrimitives.ReadUInt16LittleEndian(f[2..]), len = BinaryPrimitives.ReadUInt16LittleEndian(f[6..]);
            uint total = BinaryPrimitives.ReadUInt32LittleEndian(f[10..]), off = BinaryPrimitives.ReadUInt32LittleEndian(f[14..]);
            if (_late != null) { _queue.Enqueue(_late); _late = null; }
            if (cmd == Cmd.WriteConfig) f.Slice(Frame.HeaderSize, len).CopyTo(data.AsSpan((int)off));
            var r = new byte[64];
            r[0] = 2; r[1] = 4; r[2] = 4;
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(4), cmd);
            BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(6), len);
            if (echo)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(10), total);
                BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(14), off);
            }
            if (cmd is Cmd.ReadConfig or Cmd.ReadMacro) data.AsSpan((int)off, len).CopyTo(r.AsSpan(Frame.HeaderSize));
            if (off == LateAt && !_wasLate) { _wasLate = true; _late = r; }   // timeout now, arrives with the next answer
            else _queue.Enqueue(r);
        }

        public int Read(Span<byte> b, int t)
        {
            if (!_queue.TryDequeue(out var r) || r == null) return 0;
            r.CopyTo(b);
            return r.Length;
        }
        public void Dispose() { }
    }

    private static byte[] Pattern(int n) => Enumerable.Range(0, n).Select(i => (byte)(i * 7 + i / 45)).ToArray();

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(450)]
    public void A_late_answer_does_not_shift_the_record(int at)
    {
        var data = Pattern(1000);
        Assert.Equal(data, new AdvanceClient(new Memory((byte[])data.Clone()) { LateAt = at }).ReadConfig(1000));
        Assert.Equal(data[..320], new AdvanceClient(new Memory((byte[])data.Clone()) { LateAt = 64 }).ReadMacro(0, 0, 320));
    }

    [Fact]
    public void Late_acknowledgement_does_not_skip_a_chunk()
    {
        var target = new byte[500];
        new AdvanceClient(new Memory(target) { LateAt = 45 }).WriteConfig(0, Pattern(500), 500);
        Assert.Equal(Pattern(500), target);
    }

    [Fact]
    public void A_device_without_echo_can_still_be_read() =>
        Assert.Equal(Pattern(300), new AdvanceClient(new Memory(Pattern(300), echo: false)).ReadConfig(300));

    [Theory]
    [InlineData((ushort)0)]
    [InlineData((ushort)0xFFFF)]
    public void Length_byte_counts_data_whose_checksum_looks_like_no_data(ushort crc)
    {
        var cap = new Capture();
        new LengthPrefixTransport(cap).Write(Frame.Request(Cmd.WriteConfig, 0, new byte[] { 1, 2, 3 }, 100, 0, crcField: crc));
        Assert.Equal(0x11 + 3, cap.Last![1]);
        Assert.Equal(new byte[] { 1, 2, 3 }, cap.Last[19..22]);
        new LengthPrefixTransport(cap).Write(Frame.Request(Cmd.ReadConfig, 0, default, 100, 0, lengthField: 45, crcField: crc));
        Assert.Equal(0x11, cap.Last![1]);
    }

    sealed class Capture : IReportTransport
    {
        public byte[]? Last;
        public void Write(ReadOnlySpan<byte> r) => Last = r.ToArray();
        public int Read(Span<byte> b, int t) => 0;
        public void Dispose() { }
    }

    // ------------------------------------------------------------------ backups

    private static readonly Pro3Macro Combo = new("Combo", Pro3MacroTrigger.P1, [MacroStep.Press(Pro3Button.A, 100), MacroStep.Pause(50)]);

    private static byte[] Pro3Image(bool macro = true)
    {
        var c = Pro3Config.Factory();
        c.SetProfile(1, new Pro3Profile { Name = "Test", Macros = macro ? [Combo] : [] });
        return c.ToArray();
    }

    [Fact]
    public void Backup_with_macros_survives_the_file()
    {
        var steps = Pro3Config.EncodeSteps(Combo.Steps);
        var b = ConfigBackup.Parse(new ConfigBackup(Pro3Image(), [new MacroData(1, 0, steps)]).ToBytes());
        Assert.False(b.IsUltimate);
        Assert.Empty(b.MissingMacros);
        Assert.Equal(Pro3Image(), b.Image);
        Assert.Equal(steps, Assert.Single(b.Macros).Steps);
    }

    [Fact]
    public void Old_backup_names_the_macros_it_lacks()
    {
        Assert.Equal(["Profil 2 „Combo“"], ConfigBackup.Parse(Pro3Image()).MissingMacros);
        Assert.Empty(ConfigBackup.Parse(Pro3Image(false)).MissingMacros);
    }

    [Fact]
    public void Ultimate_backup_keeps_its_macros_and_is_recognised()
    {
        var cable = Enumerable.Repeat((byte)0xFF, UltimateLayout.CableSize).ToArray();
        UltimateLayout.CompressCable(Pro3Image(false), cable).CopyTo(cable, 0);
        UltimateMacros.Write(cable, 1, [Combo]);
        var b = ConfigBackup.Parse(new ConfigBackup(cable).ToBytes());
        Assert.True(b is { IsUltimate: true, IsOldUltimate: false });
        Assert.Equal(cable, b.Image);
        Assert.Single(UltimateMacros.Read(b.Image, 1));

        var old = ConfigBackup.Parse(UltimateLayout.ExpandCable(cable));
        Assert.True(old is { IsUltimate: true, IsOldUltimate: true });
    }

    [Fact]
    public void Refuses_files_that_are_no_backup()
    {
        var random = new byte[Pro3Layout.Size];
        new Random(1).NextBytes(random);
        Assert.Throws<InvalidDataException>(() => ConfigBackup.Parse(random));
        Assert.Throws<InvalidDataException>(() => ConfigBackup.Parse(new byte[Pro3Layout.Size]));
        Assert.Throws<InvalidDataException>(() => ConfigBackup.Parse(new byte[100]));
        var cut = new ConfigBackup(Pro3Image(), [new MacroData(1, 0, new byte[20])]).ToBytes()[..^3];
        Assert.Throws<InvalidDataException>(() => ConfigBackup.Parse(cut));
    }

    [Fact]
    public void Real_dumps_are_accepted()
    {
        var dir = Path.Combine(Fixtures.Root, "dumps");   // local only; after_restore.bin is a half-written record from the first attempts
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.GetFiles(dir, "*.bin").Where(f => new FileInfo(f).Length == Pro3Layout.Size))
            if (Path.GetFileName(f) == "after_restore.bin") Assert.Throws<InvalidDataException>(() => ConfigBackup.Parse(File.ReadAllBytes(f)));
            else Assert.False(ConfigBackup.Parse(File.ReadAllBytes(f)).IsUltimate, f);
    }

    [Fact]
    public void Saving_one_profile_does_not_switch_the_mode_of_the_others()
    {
        var c = new Pro3Config(Pro3Image());
        var other = new Pro3Profile { Mode = GamepadMode.Mode1 };
        Assert.Equal(GamepadMode.XInput, c.WithDeviceMode(0, other).Mode);
        Assert.Equal(GamepadMode.Mode1, c.WithDeviceMode(1, other).Mode);                      // the only one: free to change
        Assert.Equal(GamepadMode.Mode1, Pro3Config.Factory().WithDeviceMode(0, other).Mode);
    }

    // ------------------------------------------------------------------ choosing a device

    private static HidrawInfo Hid(ushort pid, string name, string path) => new(path, 0x2DC8, pid, name, []);
    private static readonly HidrawInfo Receiver = Hid(0x310B, "8BitDo Pro 3 Receiver", "/dev/hidraw1");
    private static readonly HidrawInfo Cable = Hid(0x6009, "8BitDo Pro 3", "/dev/hidraw2");
    private static readonly HidrawInfo Ultimate = Hid(0x6007, "8BitDo Ultimate Wireless Controller", "/dev/hidraw3");

    [Fact]
    public void Never_guesses_between_two_controllers()
    {
        HidrawInfo[] all = [Receiver, Cable, Ultimate];
        Assert.Throws<InvalidOperationException>(() => Pro3Device.Pick(all, null));
        Assert.Throws<InvalidOperationException>(() => Pro3Device.Pick(all, "kabel"));
        Assert.Equal(Receiver, Pro3Device.Pick(all, "receiver"));
        Assert.Equal(Ultimate, Pro3Device.Pick(all, "ultimate"));
        Assert.Equal(Cable, Pro3Device.Pick(all, "/dev/hidraw2"));
        Assert.Equal(Cable, Pro3Device.Pick([Receiver, Cable], "kabel"));
        Assert.Equal(Cable, Pro3Device.Pick([Cable], null));
        Assert.Throws<IOException>(() => Pro3Device.Pick([], null));
        Assert.False(Pro3Update.IsSamePad(Cable, Ultimate with { DevicePath = Cable.DevicePath }));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void Unplugging_one_of_two_identical_pads_does_not_open_the_other(int opened, int stays)
    {
        XboxModePad[] two = [new("/dev/input/event26", "SF30 Pro"), new("/dev/input/event30", "SF30 Pro")];
        var t = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        var both = ConnectedPad.List([], false, two);
        var c = new PadChooser();
        c.Update(both, t);
        c.Open(both[opened]);
        c.Update(both, t);
        for (int i = 0; i < 4; i++) c.Update(ConnectedPad.List([], false, [two[stays]]), t.AddSeconds(2 * i));
        Assert.Null(c.Current);

        c.Open(ConnectedPad.List([], false, two)[stays]);          // the open one stays open when the other goes
        c.Update(ConnectedPad.List([], false, two), t);
        c.Update(ConnectedPad.List([], false, [two[stays]]), t);
        Assert.Equal(two[stays].EventPath, c.Current!.Path);
    }

    // ------------------------------------------------------------------ JSON

    [Theory]
    [InlineData("""{"mapping":{"25":"A"}}""")]
    [InlineData("""{"mapping":{"A":null}}""")]
    [InlineData("""{"mapping":{"A":"0xfffffffff"}}""")]
    [InlineData("""{"mapping":{"A":"8192"}}""")]
    [InlineData("""{"macros":[null]}""")]
    [InlineData("""{"macros":[{"trigger":"12345","steps":["A 100"]}]}""")]
    [InlineData("""{"macros":[{"trigger":"PR","steps":["A 100"]},{"trigger":"PR","steps":["B 100"]}]}""")]
    [InlineData("""{"macros":[{"trigger":"PR","steps":[null]}]}""")]
    [InlineData("""{"mode":"77"}""")]
    [InlineData("""{"special":["4294967295"]}""")]
    [InlineData("""{"special":[null]}""")]
    [InlineData("""{"leftStick":{"start":255,"end":2}}""")]
    [InlineData("""{"leftStick":{"start":0,"end":200}}""")]
    [InlineData("""{"leftStick":{"start":0,"end":300}}""")]
    [InlineData("not json")]
    [InlineData("null")]
    public void Bad_profile_files_give_a_readable_error(string json) =>
        Assert.Throws<FormatException>(() => Pro3ProfileJson.Deserialize(json));

    [Fact]
    public void Missing_keys_get_the_defaults_of_the_controller()
    {
        var u = Pro3ProfileJson.Deserialize("""{"mapping":{"A":"X"}}""", ultimate: true);
        Assert.Equal((uint)Pro3Button.X, u.Keys[(int)Pro3KeySlot.A]);
        Assert.Equal(UltimateDefaults.Keys()[1..], u.Keys[1..]);
        Assert.Equal(UltimateDefaults.Trigger, u.LeftTrigger);
        Assert.Equal(Pro3Defaults.Keys(GamepadMode.XInput)[1..], Pro3ProfileJson.Deserialize("""{"mapping":{"A":"X"}}""").Keys[1..]);
    }

    [Fact]
    public void Only_the_chosen_parts_are_taken_for_an_empty_slot()
    {
        var p = Pro3ProfileJson.Deserialize("""{"name":"Neu","mapping":{"A":"X"}}""", parts: Pro3Parts.Name);
        Assert.Equal("Neu", p.Name);
        Assert.Equal(Pro3Defaults.Keys(GamepadMode.XInput), p.Keys);
    }

    // ------------------------------------------------------------------ updates

    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private static FirmwareInfo Fw(string v) => new($"fw{v}", v, "2025-06-06", 1, "u", "notes", 0);

    [Fact]
    public async Task An_offline_start_keeps_the_known_version_and_tries_again_soon()
    {
        var path = Path.Combine(Path.GetTempPath(), $"check-{Guid.NewGuid():N}.json");
        await new UpdateCheck(new FakeSource(_ => [Fw("2.05")]), path).CheckAsync([FirmwareTarget.Pro3], T0, default);
        var off = new UpdateCheck(new FakeSource(_ => throw new HttpRequestException("offline")), path);
        var r = await off.CheckAsync([FirmwareTarget.Pro3], T0.AddHours(25), default);
        Assert.Equal("2.05", r.Single().Latest!.Version);
        Assert.NotNull(r.Single().Error);
        Assert.Equal(T0, off.LastChecked);
        Assert.False(off.IsDue(T0.AddHours(25.5)));
        Assert.True(off.IsDue(T0.AddHours(26.1)));
    }

    [Fact]
    public async Task Unusable_cache_folder_or_entry_does_not_stop_the_search()
    {
        var dir = Directory.CreateTempSubdirectory("check").FullName;
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        var c = new UpdateCheck(new FakeSource(_ => [Fw("1.0")]), Path.Combine(dir, "check.json"));
        Assert.Single(await c.CheckAsync([FirmwareTarget.Pro3], T0, default));

        var path = Path.Combine(Path.GetTempPath(), $"check-{Guid.NewGuid():N}.json");
        await new UpdateCheck(new FakeSource(_ => [Fw("1.0") with { Date = null! }]), path).CheckAsync([FirmwareTarget.Pro3], T0, default);
        Assert.Empty(new UpdateCheck(new FakeSource(_ => []), path).Cached());
    }

    [Theory]
    [InlineData("8bitdo.cn", true)]
    [InlineData("support.8bitdo.cn", true)]
    [InlineData("evil8bitdo.cn", false)]
    [InlineData("8bitdo.cn.example.com", false)]
    public void Downloads_come_from_the_vendor_only(string host, bool ok) => Assert.Equal(ok, FirmwareServer.IsVendorHost(host));
}
