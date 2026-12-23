using EightBitDo.Devices;
using EightBitDo.Devices.Pro3;
using EightBitDo.Hid;
using EightBitDo.Protocol;

namespace EightBitDo.Tests;

public class ReadOnlyPadTests
{
    public static IEnumerable<object[]> Keys => PadModel.All.Select(m => new object[] { m.Key });
    static PadModel Model(string key) => PadModel.All.Single(m => m.Key == key);

    [Theory]
    [MemberData(nameof(Keys))]
    public void Reads_and_decodes_every_model_with_read_commands_only(string key)
    {
        var m = Model(key);
        var sim = new SimulatedPad(m);
        var s = ReadOnlyPad.Read(sim, 0x310B)!;
        Assert.Same(m, s.Model);
        Assert.Equal(m.Size, s.Image.Length);
        Assert.Empty(s.Problems);
        Assert.Equal("Beispiel", s.Config.GetProfile(0)!.Name);
        Assert.Null(s.Config.GetProfile(1));
        Assert.Equal("Kombo", s.Config.MacroHeader(0, 0)!.Name);
        Assert.Contains(PadModel.Describe(s.Config, 0), l => l.Contains("Zusatztaste 1 → A") && l.Contains("L3 → L1+R1"));
        Assert.Equal([Cmd.Version, Cmd.ReadConfig], sim.Commands.Distinct().ToArray());
    }

    [Theory]
    [InlineData(Cmd.WriteConfig)]
    [InlineData(Cmd.Commit)]
    [InlineData(Cmd.ReportState)]
    [InlineData(Cmd.WriteMacro)]
    [InlineData(Cmd.EraseMacro)]
    [InlineData(Cmd.StartConfig)]
    public void Everything_but_reading_is_blocked(ushort cmd)
    {
        var sim = new SimulatedPad(PadModel.Ultimate2);
        Assert.Throws<InvalidOperationException>(() => new ReadOnlyTransport(sim).Write(Frame.Plain(cmd)));
        Assert.Throws<InvalidOperationException>(() => new ReadOnlyTransport(sim).Write(new byte[64]));
        Assert.Empty(sim.Commands);
    }

    [Fact]
    public void Unknown_pad_is_not_read()
    {
        var sim = new SimulatedPad(PadModel.Ultimate2 with { PadPid = 0x7777 });
        Assert.Null(ReadOnlyPad.Read(sim, 0x310B));
        Assert.DoesNotContain(Cmd.ReadConfig, sim.Commands);
    }

    [Fact]
    public void Layout_that_does_not_fit_is_noticed()
    {
        var img = SimulatedPad.DemoImage(PadModel.Ultimate2Bt);
        img[PadModel.Ultimate2Bt.RecMacro] = 0x42;
        Assert.Equal(["Makros 1"], PadModel.Ultimate2Bt.LayoutProblems(img));
    }

    [Fact]
    public void Pro3_ultimate_and_docks_are_no_candidates()
    {
        static HidrawInfo I(ushort pid, string name) => new("/dev/x", 0x2DC8, pid, name, []);
        var all = new[] { I(0x310B, "8BitDo 8BitDo Pro 3 Receiver"), I(0x6009, "8BitDo Pro 3"), I(0x3109, "8BitDo Ultimate Wireless Controller"),
            I(0x6007, "8BitDo Ultimate Controller"), I(0x310B, "8BitDo Ultimate 2 Wireless Controller"), I(0x600F, "8BitDo Ultimate 2") };
        Assert.Equal(all[4..], ReadOnlyPad.Candidates(all).ToArray());
    }

    [Fact]
    public void Report_holds_no_profile_names() =>
        Assert.DoesNotContain("Beispiel", Uri.UnescapeDataString(ReadOnlyPad.Demo().IssueUrl()));
}
