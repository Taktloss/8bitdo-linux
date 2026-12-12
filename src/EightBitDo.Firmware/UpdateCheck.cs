using System.Text.Json;

namespace EightBitDo.Firmware;

public static class FirmwareVersion
{
    /// <summary>"1.11" → 111, "2.02" → 202, "1.9" → 109 (minor is the hundredths part, as 8BitDo counts).</summary>
    public static int ToNumber(string v)
    {
        var parts = v.Trim().Split('.', ',');
        int major = int.TryParse(parts[0], out var m) ? m : 0;
        int minor = parts.Length > 1 && int.TryParse(parts[1], out var n) ? n : 0;
        return major * 100 + minor;
    }

    public static string FromNumber(int n) => $"{n / 100}.{n % 100:00}";
}

public interface IFirmwareSource
{
    Task<IReadOnlyList<FirmwareInfo>> ListAsync(FirmwareTarget target, bool beta = false, CancellationToken ct = default);
}

public sealed record LatestFirmware(FirmwareTarget Target, FirmwareInfo? Latest, string? Error);

/// <summary>Looks up the newest firmware per device at most once a day; result and time are cached as JSON.</summary>
public sealed class UpdateCheck(IFirmwareSource source, string cachePath)
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    public static string DefaultCachePath => Path.Combine(FirmwareServer.CacheDir, "check.json");

    private sealed record CacheFile(DateTimeOffset CheckedAt, List<LatestFirmware> Results);
    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    private CacheFile? Load()
    {
        try { return File.Exists(cachePath) ? JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(cachePath), Opts) : null; }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    public DateTimeOffset? LastChecked => Load()?.CheckedAt;

    public bool IsDue(DateTimeOffset now) => Load() is not { } c || now - c.CheckedAt >= Interval;

    public IReadOnlyList<LatestFirmware> Cached() => Load()?.Results ?? [];

    public async Task<IReadOnlyList<LatestFirmware>> CheckAsync(IEnumerable<FirmwareTarget> targets, DateTimeOffset now, CancellationToken ct)
    {
        var results = new List<LatestFirmware>();
        foreach (var t in targets)
        {
            try
            {
                var list = await source.ListAsync(t, false, ct);
                results.Add(new LatestFirmware(t, list.MaxBy(f => FirmwareVersion.ToNumber(f.Version)), null));
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                results.Add(new LatestFirmware(t, null, e.Message));
            }
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            File.WriteAllText(cachePath, JsonSerializer.Serialize(new CacheFile(now, results), Opts));
        }
        catch (IOException) { /* cache is optional */ }
        return results;
    }
}
