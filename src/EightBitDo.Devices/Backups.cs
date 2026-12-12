namespace EightBitDo.Devices;

/// <summary>Automatic config backups before every write: ~/.local/share/8bitdo-linux/backups.</summary>
public static class Backups
{
    public static string Directory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "8bitdo-linux", "backups");

    public static string Save(byte[] image, string device = "pro3")
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = Path.Combine(Directory, $"{device}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.bin");
        File.WriteAllBytes(path, image);
        return path;
    }
}
