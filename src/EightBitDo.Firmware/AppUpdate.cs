using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EightBitDo.Firmware;

/// <summary>A published release of this tool on GitHub.</summary>
public sealed record AppRelease(
    [property: JsonPropertyName("tag_name")] string Tag,
    [property: JsonPropertyName("html_url")] string Url,
    [property: JsonPropertyName("published_at")] DateTimeOffset Published,
    [property: JsonPropertyName("body")] string? Notes)
{
    /// <summary>"v1.4.1" → 1.4.1; null for tags that are not a version.</summary>
    [JsonIgnore]
    public Version? Version => System.Version.TryParse(Tag.TrimStart('v', 'V'), out var v)
        ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
}

/// <summary>
/// Looks for a newer version of this tool. Only reads GitHub's public "latest release" (nothing about the user or the
/// controllers is sent) and never installs anything itself. The last answer is cached; a failed search is not, so the next start retries.
/// </summary>
public sealed class AppUpdateCheck(Func<CancellationToken, Task<AppRelease?>> source, string cachePath)
{
    public const string RepoUrl = "https://github.com/Taktloss/8bitdo-linux";
    public const string HowTo = "git pull && ./install.sh";
    private const string ApiUrl = "https://api.github.com/repos/Taktloss/8bitdo-linux/releases/latest";

    private sealed record CacheFile(DateTimeOffset CheckedAt, AppRelease Release);

    /// <summary>Version of the running tool (Directory.Build.props).</summary>
    public static Version Current { get; } = Normalize(typeof(AppUpdateCheck).Assembly.GetName().Version);

    public static AppUpdateCheck Default() => new(FetchAsync, Path.Combine(FirmwareServer.CacheDir, "app-check.json"));

    private static Version Normalize(Version? v) => v == null ? new Version(0, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));

    public static bool IsNewer(AppRelease? r, Version current) => r?.Version is { } v && v > current;

    private CacheFile? Load()
    {
        try
        {
            var c = File.Exists(cachePath) ? JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(cachePath)) : null;
            return c?.Release is { Tag: not null, Url: not null } ? c : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public AppRelease? Cached => Load()?.Release;

    public bool IsDue(DateTimeOffset now) => Load() is not { } c || now - c.CheckedAt >= UpdateCheck.Interval;

    /// <summary>Asks GitHub now; throws when it cannot be reached.</summary>
    public async Task<AppRelease> CheckAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var r = await source(ct) ?? throw new InvalidDataException("GitHub hat keine Version genannt");
        if (r.Tag == null || r.Url == null || r.Version == null || !r.Url.StartsWith(RepoUrl + "/", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("unerwartete Antwort von GitHub");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
            await File.WriteAllTextAsync(cachePath, JsonSerializer.Serialize(new CacheFile(now, r)), ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* cache is optional */ }
        return r;
    }

    private static async Task<AppRelease?> FetchAsync(CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("8bitdo-linux"); // GitHub refuses requests without one
        return await http.GetFromJsonAsync<AppRelease>(ApiUrl, ct);
    }
}
