using System;
using System.IO;
using Avalonia.Media.Imaging;

namespace EightBitDo.Gui;

/// <summary>
/// Optional photo skin for the controller drawing on the mapping page.
/// Put your own cut-out photos (PNG with transparent background) into
/// <c>~/.local/share/8bitdo-linux/skins/pro3/front.png</c> and/or <c>back.png</c>;
/// if a file is missing, the built-in vector drawing is used for that side.
/// The photos must show the pad framed like the vendor product renders (front: straight on,
/// back: seen from behind, R4/PR on the left) – the clickable areas are placed for that framing.
/// Override the folder with the environment variable <c>EIGHTBITDO_SKIN_DIR</c>.
/// Images are never shipped with the app.
/// </summary>
public static class Skins
{
    public static string Dir { get; } =
        Environment.GetEnvironmentVariable("EIGHTBITDO_SKIN_DIR") is { Length: > 0 } d
            ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
                "8bitdo-linux", "skins", "pro3");

    public static Bitmap? FrontPhoto { get; } = Load("front.png");
    public static Bitmap? BackPhoto { get; } = Load("back.png");

    /// <summary>Own photos of the Ultimate Bluetooth: skins/ultimate next to skins/pro3.</summary>
    public static string UltimateDir { get; } = Path.Combine(Path.GetDirectoryName(Dir)!, "ultimate");
    public static Bitmap? UltimateFrontPhoto { get; } = Load(Path.Combine(UltimateDir, "front.png"));
    public static Bitmap? UltimateBackPhoto { get; } = Load(Path.Combine(UltimateDir, "back.png"));

    /// <summary>Own photo of the SF30 Pro for its button test: 800×380, pad filling the frame.</summary>
    public static Bitmap? Sf30ProPhoto { get; } = Load(Path.Combine(Path.GetDirectoryName(Dir)!, "sf30pro", "front.png"));

    public static bool HasFrontPhoto => FrontPhoto != null;
    public static bool NoFrontPhoto => FrontPhoto == null;
    public static bool HasBackPhoto => BackPhoto != null;
    public static bool NoBackPhoto => BackPhoto == null;

    private static Bitmap? Load(string name)
    {
        var path = Path.Combine(Dir, name);
        try
        {
            return File.Exists(path) ? new Bitmap(path) : null;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Skin-Bild {path} konnte nicht geladen werden: {e.Message}");
            return null;
        }
    }
}
