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

/// <summary>Looks up the newest firmware per device at most once a day; result and time are cached as JSON.
/// Where the server did not answer, the last known version stays and the next search is due after an hour.</summary>
public sealed class UpdateCheck(IFirmwareSource source, string cachePath)
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);
    public static string DefaultCachePath => Path.Combine(FirmwareServer.CacheDir, "check.json");

    private sealed record CacheFile(DateTimeOffset CheckedAt, List<LatestFirmware> Results, DateTimeOffset? RetryAt = null);
    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    private CacheFile? Load()
    {
        try
        {
            var c = File.Exists(cachePath) ? JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(cachePath), Opts) : null;
            // a damaged entry must not stop the start
            return c?.Results == null || c.Results.Any(r => r == null || r.Latest is { } l && (l.Version == null || l.Date == null || l.Url == null)) ? null : c;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Last time the server answered.</summary>
    public DateTimeOffset? LastChecked => Load() is { } c && c.CheckedAt != default ? c.CheckedAt : null;

    public bool IsDue(DateTimeOffset now) => Load() is not { } c || now >= (c.RetryAt ?? c.CheckedAt + Interval);

    public IReadOnlyList<LatestFirmware> Cached() => Load()?.Results ?? [];

    public async Task<IReadOnlyList<LatestFirmware>> CheckAsync(IEnumerable<FirmwareTarget> targets, DateTimeOffset now, CancellationToken ct)
    {
        var old = Load();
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
                results.Add(new LatestFirmware(t, old?.Results.FirstOrDefault(r => r.Target == t)?.Latest, e.Message));
            }
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            File.WriteAllText(cachePath, JsonSerializer.Serialize(new CacheFile(
                results.Count > 0 && results.All(r => r.Error != null) ? old?.CheckedAt ?? default : now, results,
                results.Any(r => r.Error != null) ? now + RetryInterval : null), Opts));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* cache is optional */ }
        return results;
    }
}
