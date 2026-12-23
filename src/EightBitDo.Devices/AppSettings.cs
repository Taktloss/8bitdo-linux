using System.Text.Json;

namespace EightBitDo.Devices;

/// <summary>User settings shared by GUI and CLI. Anything unreadable counts as the safe default.</summary>
public sealed record AppSettings
{
    /// <summary>Writing controller firmware is experimental: off unless the user switches it on.</summary>
    public bool ExperimentalFlashing { get; init; }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "8bitdo-linux", "settings.json");

    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try { return File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".part", JsonSerializer.Serialize(this, Opts));
        File.Move(path + ".part", path, true);
    }
}
