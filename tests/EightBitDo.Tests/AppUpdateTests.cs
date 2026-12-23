using EightBitDo.Firmware;

namespace EightBitDo.Tests;

public class AppUpdateTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    static AppRelease Rel(string tag, string url = AppUpdateCheck.RepoUrl + "/releases/tag/x") => new(tag, url, T0, "Notizen");
    static string TempCache() => Path.Combine(Path.GetTempPath(), $"app-{Guid.NewGuid():N}.json");

    [Theory]
    [InlineData("v1.4.2", true)]
    [InlineData("v1.10.0", true)] // not a text comparison
    [InlineData("v1.5", true)]
    [InlineData("v1.4.1", false)]
    [InlineData("v1.4", false)]
    [InlineData("v1.3.9", false)]
    [InlineData("nightly", false)]
    public void Only_a_higher_version_is_an_update(string tag, bool newer) =>
        Assert.Equal(newer, AppUpdateCheck.IsNewer(Rel(tag), new Version(1, 4, 1)));

    [Fact]
    public void The_build_carries_a_real_version() => Assert.True(AppUpdateCheck.Current > new Version(1, 4, 1));

    [Fact]
    public async Task Result_is_cached_for_a_day()
    {
        var path = TempCache();
        await new AppUpdateCheck(_ => Task.FromResult<AppRelease?>(Rel("v2.0.0")), path).CheckAsync(T0);
        var again = new AppUpdateCheck(_ => throw new InvalidOperationException(), path);
        Assert.Equal(new Version(2, 0, 0), again.Cached!.Version);
        Assert.False(again.IsDue(T0.AddHours(23)));
        Assert.True(again.IsDue(T0.AddHours(25)));
    }

    [Fact]
    public async Task Failed_search_is_retried_on_the_next_start()
    {
        var c = new AppUpdateCheck(_ => throw new HttpRequestException("offline"), TempCache());
        await Assert.ThrowsAsync<HttpRequestException>(() => c.CheckAsync(T0));
        Assert.True(c.IsDue(T0));
    }

    [Fact]
    public async Task Links_to_other_sites_are_refused()
    {
        var c = new AppUpdateCheck(_ => Task.FromResult<AppRelease?>(Rel("v9.0.0", "https://example.com/x")), TempCache());
        await Assert.ThrowsAsync<InvalidDataException>(() => c.CheckAsync(T0));
        Assert.Null(c.Cached);
    }
}
