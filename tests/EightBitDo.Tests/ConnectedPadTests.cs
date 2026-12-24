using EightBitDo.Devices;
using EightBitDo.Hid;

namespace EightBitDo.Tests;

public class ConnectedPadTests
{
    private static HidrawInfo Hid(ushort pid, string name, string path = "/dev/hidraw1") => new(path, 0x2DC8, pid, name, []);
    private static readonly HidrawInfo Receiver = Hid(0x3109, "8BitDo 8BitDo Pro 3 Receiver", "/dev/hidraw10");
    private static readonly HidrawInfo Dock = Hid(0x3109, "8BitDo Ultimate Wireless Controller");
    private static readonly XboxModePad Sf30 = new("/dev/input/event26", "SF30 Pro");
    private static readonly DateTime T = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private static List<ConnectedPad> List(HidrawInfo[] hid, bool ultimate = false, params XboxModePad[] xbox) => ConnectedPad.List(hid, ultimate, xbox);

    [Fact]
    public void Lists_what_is_plugged_in_with_the_dock_last_and_not_openable()
    {
        var l = List([Dock, Receiver], true, Sf30);
        Assert.Equal([PadKind.Pro3, PadKind.UltimateGamepad, PadKind.XboxMode, PadKind.Info], l.Select(p => p.Kind));
        Assert.False(l[^1].CanOpen);
    }

    [Fact]
    public void Known_and_unknown_pads_are_told_apart()
    {
        var l = List([Hid(0x6012, "8BitDo Ultimate 2"), Hid(0x9999, "8BitDo Neu"), Hid(0x6007, "8BitDo Ultimate Bluetooth")], true);
        Assert.Equal([PadKind.ReadOnly, PadKind.UltimateConfig, PadKind.Info], l.Select(p => p.Kind));   // no second entry for the Ultimate
        Assert.Equal("Neu", l[^1].Title);
    }

    [Fact]
    public void Two_of_a_kind_get_their_own_key()
    {
        var l = List([], false, Sf30, new XboxModePad("/dev/input/event30", "SF30 Pro"));
        Assert.Equal(2, l.Select(p => p.Key).Distinct().Count());
        Assert.Equal("SF30 Pro (2)", l[1].Title);
    }

    [Fact]
    public void A_single_controller_opens_by_itself()
    {
        var c = new PadChooser();
        c.Update(List([Dock]), T);
        Assert.Null(c.Current);
        c.Update(List([Dock, Receiver]), T);
        Assert.Equal(PadKind.Pro3, c.Current!.Kind);
        c.Update(List([Dock, Receiver], false, Sf30), T);   // a second one does not take over
        Assert.Equal(PadKind.Pro3, c.Current!.Kind);
    }

    [Fact]
    public void Several_controllers_show_the_menu_and_going_back_stays_there()
    {
        var c = new PadChooser();
        var both = List([Receiver], false, Sf30);
        c.Update(both, T);
        Assert.Null(c.Current);
        c.Open(both[1]);
        c.Update(both, T);
        Assert.Equal(PadKind.XboxMode, c.Current!.Kind);
        c.Open(null);
        c.Update(both, T);
        c.Update(List([Receiver]), T);   // one left: still the user's choice
        Assert.Null(c.Current);
    }

    [Fact]
    public void Reopens_the_same_controller_after_it_re_enumerated()
    {
        var c = new PadChooser();
        var gamepad = List([Receiver], true);
        c.Update(gamepad, T);
        c.Open(gamepad.Single(p => p.Kind == PadKind.UltimateGamepad));
        c.Update(List([Receiver]), T);
        Assert.NotNull(c.Current);       // short gap
        c.Update(List([Receiver]), T);
        Assert.Null(c.Current);          // gone
        c.Update(List([Receiver, Hid(0x6007, "8BitDo Ultimate Bluetooth")]), T.AddSeconds(5));
        Assert.Equal(PadKind.UltimateConfig, c.Current!.Kind);
    }

    [Fact]
    public void Does_not_jump_back_much_later()
    {
        var c = new PadChooser();
        var both = List([Receiver], false, Sf30);
        c.Update(both, T);
        c.Open(both[1]);
        c.Update(List([Receiver]), T);
        c.Update(both, T.AddMinutes(5));
        Assert.Null(c.Current);
    }
}
