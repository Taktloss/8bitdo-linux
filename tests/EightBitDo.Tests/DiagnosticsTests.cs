using EightBitDo.Devices;
using EightBitDo.Hid;
using EightBitDo.Protocol;

namespace EightBitDo.Tests;

public class DiagnosticsTests
{
    static readonly byte[] ConfigDescriptor = [0x85, 0x81];
    static HidrawInfo Info(ushort pid, string name = "8BitDo Test") => new("/dev/hidraw99", 0x2DC8, pid, name, ConfigDescriptor);

    /// <summary>Pad that expects the length byte: strips it before the simulated pad sees the frame.</summary>
    sealed class LengthPad(SimulatedPad inner) : IReportTransport
    {
        public List<byte[]> Raw { get; } = [];
        public void Write(ReadOnlySpan<byte> f)
        {
            Raw.Add(f.ToArray());
            Assert.Equal(0x04, f[2]);
            var p = new byte[64];
            p[0] = f[0];
            f[2..].CopyTo(p.AsSpan(1));
            inner.Write(p);
        }
        public int Read(Span<byte> b, int t) => inner.Read(b, t);
        public void Dispose() { }
    }

    [Fact]
    public void Collects_reads_only_and_survives_the_file()
    {
        var sim = new SimulatedPad(PadModel.Ultimate2);
        var d = Diagnostics.FromJson(Diagnostics.Collect([Info(0x310B)], _ => sim).ToJson());
        var dev = Assert.Single(d.Devices);
        Assert.Equal("6012", dev.PadPid);
        Assert.Equal(Convert.ToHexString(SimulatedPad.DemoImage(PadModel.Ultimate2)), Assert.Single(dev.Reads).Data);
        Assert.Equal([Cmd.Version, Cmd.ReadConfig], sim.Commands.Distinct().ToArray());
        Assert.DoesNotContain("hidraw99", d.ToJson());
        var text = string.Join("\n", d.Analyse());
        Assert.Contains("Aufbau Ultimate 2 Wireless: passt", text);
        Assert.Contains("Text bei 0x14: „Beispiel“", text);
    }

    [Fact]
    public void Old_pro2_gets_length_byte_and_u32_length()
    {
        var pad = new LengthPad(new SimulatedPad(new PadModel("Pro 2", "pro2", 0x6003, 0x914, 0x674, 0x8FC)));
        var dev = Assert.Single(Diagnostics.Collect([Info(0x6003)], _ => pad).Devices);
        Assert.Equal([0x674, 0x914], dev.Reads.Select(r => r.Total).ToArray());
        Assert.All(dev.Reads, r => Assert.Equal(r.Total * 2, r.Data.Length));
        Assert.All(pad.Raw, f => Assert.Equal(0, f[9] | f[10]));   // upper half of the u32 length
    }

    [Fact]
    public void Ultimate_sized_record_is_decoded_as_a_guess()
    {
        var img = EightBitDo.Devices.Pro3.UltimateLayout.Compress(SimulatedPad.DemoImage(PadModel.Arcade));
        var d = new Diagnostics(1, "t", [new DiagDevice("2dc8:6006", "Pro 2", "", true, "", null, "6006", [new DiagRead(0x914, Convert.ToHexString(img), null)], [], null)]);
        var text = string.Join("\n", d.Analyse());
        Assert.Contains("Vermutung): passt", text);
        Assert.Contains("Profil 1: Beispiel", text);
    }

    [Fact]
    public void Other_devices_are_listed_but_never_opened()
    {
        HidrawInfo[] all = [Info(0x3109, "8BitDo Ultimate Wireless Controller"), Info(0x6007), Info(0x5200, "8BitDo Keyboard"),
            Info(0x6012) with { ReportDescriptor = [] }];
        var d = Diagnostics.Collect(all, _ => throw new Xunit.Sdk.XunitException("geöffnet"));
        Assert.Equal(4, d.Devices.Count);
        Assert.All(d.Devices, x => Assert.Empty(x.Frames));
    }

    [Fact]
    public void Usb_only_devices_are_listed_without_serial()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            foreach (var (dir, vid, pid) in new[] { ("1-1", "2dc8", "6100"), ("1-2", "2dc8", "3109"), ("1-3", "046d", "c548") })
            {
                var d = root.CreateSubdirectory(dir).FullName;
                foreach (var (n, v) in new[] { ("idVendor", vid), ("idProduct", pid), ("product", "SF30 Pro"), ("bcdDevice", "0100"), ("serial", "GEHEIM") })
                    File.WriteAllText(Path.Combine(d, n), v + "\n");
            }
            root.CreateSubdirectory("1-1:1.0");
            var found = Assert.Single(Diagnostics.UsbOnly(new HashSet<ushort> { 0x3109 }, root.FullName));
            Assert.Equal("2dc8:6100", found.Usb);
            Assert.DoesNotContain("GEHEIM", found.ToString());
        }
        finally { root.Delete(true); }
    }

    sealed class Silent : IReportTransport
    {
        public void Write(ReadOnlySpan<byte> f) { }
        public int Read(Span<byte> b, int t) => 0;
        public void Dispose() { }
    }

    [Fact]
    public void Silent_or_blocked_pad_still_gives_a_file()
    {
        var quiet = Assert.Single(Diagnostics.Collect([Info(0x6012)], _ => new Silent()).Devices);
        Assert.Null(quiet.Version);
        Assert.Contains("keine Antwort", Assert.Single(quiet.Reads).Error);
        var blocked = Assert.Single(Diagnostics.Collect([Info(0x6012)], _ => throw new IOException("/dev/hidraw99 kaputt")).Devices);
        Assert.DoesNotContain("hidraw", blocked.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"format":1,"program":"x","devices":[null]}""")]
    [InlineData("""{"format":1,"program":"x","devices":[{"usb":"a"}]}""")]
    public void Broken_files_are_refused(string json) => Assert.Throws<FormatException>(() => Diagnostics.FromJson(json));

    [Fact]
    public void Foreign_text_cannot_control_the_terminal()
    {
        var d = Diagnostics.Collect([Info(0x5200, "a\u001b[31mb")], _ => new Silent());
        Assert.DoesNotContain(d.Analyse(), l => l.Contains('\u001b'));
    }
}
