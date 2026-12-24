using EightBitDo.Hid;

namespace EightBitDo.Tests;

public sealed class XboxModePadTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("8bitdo-sys").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    /// <summary>Same shape as sysfs: class/input/eventN links into devices/usb/interface/input/inputN/eventN.</summary>
    private string Sys(string manufacturer, string vendor = "045e", string product = "028e", string usbProduct = "Controller")
    {
        var usb = Path.Combine(_root, "devices", "1-1");
        var input = Path.Combine(usb, "1-1:1.0", "input", "input27");
        Directory.CreateDirectory(Path.Combine(input, "event26"));
        Directory.CreateDirectory(Path.Combine(input, "id"));
        File.WriteAllText(Path.Combine(input, "id", "vendor"), vendor + "\n");
        File.WriteAllText(Path.Combine(input, "id", "product"), product + "\n");
        File.WriteAllText(Path.Combine(usb, "idVendor"), vendor + "\n");
        File.WriteAllText(Path.Combine(usb, "manufacturer"), manufacturer + "\n");
        File.WriteAllText(Path.Combine(usb, "product"), usbProduct + "\n");
        File.WriteAllText(Path.Combine(usb, "bcdDevice"), "0114\n");
        var cls = Path.Combine(_root, "class", "input");
        Directory.CreateDirectory(cls);
        Directory.CreateSymbolicLink(Path.Combine(cls, "event26"), "../../devices/1-1/1-1:1.0/input/input27/event26");
        return cls;
    }

    [Fact]
    public void Finds_the_SF30_Pro_by_its_manufacturer_string()
    {
        var pad = XboxModePad.Find(Sys("8Bitdo SF30 Pro  "));
        Assert.Equal(new XboxModePad("/dev/input/event26", "SF30 Pro", "1.14"), pad);
        Assert.True(pad!.NintendoLetters);
    }

    [Fact]
    public void Falls_back_to_the_product_name()
    {
        var pad = XboxModePad.Find(Sys("8BitDo", usbProduct: "Arcade Stick"));
        Assert.Equal("Arcade Stick", pad!.Name);
        Assert.False(pad.NintendoLetters);
    }

    [Fact]
    public void Ignores_a_real_Xbox_controller() => Assert.Null(XboxModePad.Find(Sys("©Microsoft Corporation")));

    [Fact]
    public void Ignores_pads_with_their_own_id() => Assert.Null(XboxModePad.Find(Sys("8BitDo", "2dc8", "3106")));

    private static GamepadOutputState State(string[] buttons, double lx = 0, double ly = 0, double rx = 0, double ry = 0) =>
        new(buttons, lx, ly, rx, ry, 0, 0);

    [Fact]
    public void Check_is_complete_after_every_button_and_both_sticks()
    {
        var c = new ButtonCheck();
        foreach (var b in ButtonCheck.Buttons) c.Feed(State([b]));
        Assert.Equal(c.Total - 2, c.Done);
        c.Feed(State([], -1, -1, -1, -1));
        c.Feed(State([], 0.8, 0.8, 1, 1));   // left stick does not get all the way
        Assert.False(c.LeftStickDone);
        Assert.True(c.RightStickDone);
        c.Feed(State([], 1, 1));
        Assert.Equal(c.Total, c.Done);
        c.Reset();
        Assert.Equal(0, c.Done);
    }
}
