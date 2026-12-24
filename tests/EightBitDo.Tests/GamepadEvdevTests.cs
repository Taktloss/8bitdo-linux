using EightBitDo.Hid;

namespace EightBitDo.Tests;

public sealed class GamepadEvdevTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("8bitdo-ev").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    private void Node(int n, string product)
    {
        var dev = Path.Combine(_root, $"event{n}", "device");
        Directory.CreateDirectory(Path.Combine(dev, "id"));
        Directory.CreateDirectory(Path.Combine(dev, "capabilities"));
        File.WriteAllText(Path.Combine(dev, "id", "vendor"), "2dc8\n");
        File.WriteAllText(Path.Combine(dev, "id", "product"), product + "\n");
        File.WriteAllText(Path.Combine(dev, "capabilities", "key"), "7cdb000000000000 0 0 0 0\n");
    }

    [Theory]
    [InlineData("3106")]
    [InlineData("6007")]
    public void An_Ultimate_does_not_answer_for_the_Pro_3(string ultimate)
    {
        Node(5, ultimate);
        Assert.Equal("/dev/input/event5", GamepadEvdev.Find(_root));
        Assert.Null(GamepadEvdev.Find(_root, skipUltimate: true));
        Node(9, "310b");
        Assert.Equal("/dev/input/event9", GamepadEvdev.Find(_root, skipUltimate: true));
    }
}
