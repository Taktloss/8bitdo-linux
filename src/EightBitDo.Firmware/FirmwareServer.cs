using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace EightBitDo.Firmware;

/// <summary>One firmware entry of the 8BitDo server.</summary>
public sealed record FirmwareInfo(
    [property: JsonPropertyName("fileName")] string Name,
    [property: JsonPropertyName("file_version")] string Version,
    [property: JsonPropertyName("created_at")] string Date,
    [property: JsonPropertyName("fileSize")] long Size,
    [property: JsonPropertyName("fileURL")] string Url,
    [property: JsonPropertyName("readme_en")] string? Notes,
    [property: JsonPropertyName("beta")] int Beta);

/// <summary>
/// Read-only client for the firmware list the official software uses (POST, empty body, no user data).
/// Downloads are cached under ~/.local/share/8bitdo-linux/firmware and checked structurally by <see cref="FirmwareFile"/>.
/// </summary>
public sealed class FirmwareServer : IDisposable, IFirmwareSource
{
    public const string BaseUrl = "https://support.8bitdo.cn/restapi/link/v1/client";
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public FirmwareServer() => _http.DefaultRequestHeaders.UserAgent.ParseAdd("8bitdo-linux");

    private sealed record ListResponse([property: JsonPropertyName("code")] int Code,
                                       [property: JsonPropertyName("data")] List<FirmwareInfo>? Data);

    public async Task<IReadOnlyList<FirmwareInfo>> ListAsync(FirmwareTarget target, bool beta = false, CancellationToken ct = default)
    {
        using var content = new StringContent("", System.Text.Encoding.UTF8, "application/json");
        using var resp = await _http.PostAsync($"{BaseUrl}/firmware/select?firmware_type={(int)target}&beta={(beta ? 1 : 0)}", content, ct);
        resp.EnsureSuccessStatusCode();
        var list = await resp.Content.ReadFromJsonAsync<ListResponse>(cancellationToken: ct);
        return list?.Data ?? [];
    }

    public static string CacheDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "8bitdo-linux", "firmware");

    public static bool IsVendorHost(string host) =>
        host.Equals("8bitdo.cn", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".8bitdo.cn", StringComparison.OrdinalIgnoreCase);

    /// <summary>Downloads (or reuses) the file and returns its path after the size and structure check.</summary>
    public async Task<string> DownloadAsync(FirmwareTarget target, FirmwareInfo info, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(info.Url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !IsVendorHost(uri.Host))
            throw new InvalidDataException($"unerwartete Download-Adresse {info.Url}");
        Directory.CreateDirectory(CacheDir);
        var path = Path.Combine(CacheDir, $"{target}_{info.Version}.dat".Replace(' ', '_'));
        if (!File.Exists(path))
        {
            var bytes = await _http.GetByteArrayAsync(uri, ct);
            if (bytes.Length != info.Size) throw new InvalidDataException($"Download unvollständig ({bytes.Length} statt {info.Size} Byte)");
            FirmwareFile.Parse(bytes, target); // structure check before keeping it
            await File.WriteAllBytesAsync(path + ".part", bytes, ct);
            File.Move(path + ".part", path, true);
        }
        FirmwareFile.Parse(await File.ReadAllBytesAsync(path, ct), target);
        return path;
    }

    public void Dispose() => _http.Dispose();
}
