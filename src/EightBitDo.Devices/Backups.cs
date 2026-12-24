using EightBitDo.Devices.Pro3;

namespace EightBitDo.Devices;

/// <summary>Automatic config backups before every write: ~/.local/share/8bitdo-linux/backups.</summary>
public static class Backups
{
    // DoNotVerify: without it the path is empty (= current folder) while ~/.local/share does not exist yet
    public static string Directory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
            "8bitdo-linux", "backups");

    /// <summary>Reads the complete state of the device (including macros) and stores it.</summary>
    public static string Save(Pro3Device dev) => Save(dev.ReadBackup().ToBytes(), dev.IsUltimate ? "ultimate" : "pro3");

    public static string Save(byte[] image, string device)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = Path.Combine(Directory, $"{device}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.bin");
        File.WriteAllBytes(path, image);
        return path;
    }
}
