using EightBitDo.Firmware;

namespace EightBitDo.Tests;

sealed class FakeSource(Func<FirmwareTarget, IReadOnlyList<FirmwareInfo>> list) : IFirmwareSource
{
    public Task<IReadOnlyList<FirmwareInfo>> ListAsync(FirmwareTarget t, bool beta = false, CancellationToken ct = default) =>
        Task.FromResult(list(t));
}

public class UpdateCheckTests
{
    static FirmwareInfo Fw(string v) => new($"fw{v}", v, "2025-06-06", 1, "u", "notes", 0);
    static string TempCache() => Path.Combine(Path.GetTempPath(), $"check-{Guid.NewGuid():N}.json");
    static readonly DateTimeOffset T0 = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Version_numbers_compare_numerically()
    {
        Assert.True(FirmwareVersion.ToNumber("1.10") > FirmwareVersion.ToNumber("1.9"));
        Assert.Equal(111, FirmwareVersion.ToNumber("1.11"));
        Assert.Equal(202, FirmwareVersion.ToNumber("2.02"));
        Assert.Equal(109, FirmwareVersion.ToNumber("1.9"));
    }

    [Fact]
    public async Task Due_after_24h_only()
    {
        var c = new UpdateCheck(new FakeSource(_ => [Fw("1.0")]), TempCache());
        Assert.True(c.IsDue(T0));
        await c.CheckAsync([FirmwareTarget.Pro3], T0, default);
        Assert.False(c.IsDue(T0.AddHours(23)));
        Assert.True(c.IsDue(T0.AddHours(25)));
    }

    [Fact]
    public async Task Server_error_is_reported_per_target()
    {
        var c = new UpdateCheck(new FakeSource(t => t == FirmwareTarget.UltimateBt ? throw new HttpRequestException("offline") : [Fw("2.02")]), TempCache());
        var r = await c.CheckAsync([FirmwareTarget.Pro3, FirmwareTarget.UltimateBt], T0, default);
        Assert.Equal("2.02", r.Single(x => x.Target == FirmwareTarget.Pro3).Latest!.Version);
        var u = r.Single(x => x.Target == FirmwareTarget.UltimateBt);
        Assert.Null(u.Latest);
        Assert.NotNull(u.Error);
    }

    [Fact]
    public async Task Latest_is_highest_version()
    {
        var c = new UpdateCheck(new FakeSource(_ => [Fw("1.09"), Fw("1.11"), Fw("1.10")]), TempCache());
        var r = await c.CheckAsync([FirmwareTarget.UltimateBt], T0, default);
        Assert.Equal("1.11", r[0].Latest!.Version);
    }

    [Fact]
    public async Task Cache_roundtrip()
    {
        var path = TempCache();
        await new UpdateCheck(new FakeSource(_ => [Fw("1.04")]), path).CheckAsync([FirmwareTarget.UltimateBtDock], T0, default);
        var again = new UpdateCheck(new FakeSource(_ => throw new InvalidOperationException()), path);
        Assert.Equal("1.04", again.Cached().Single().Latest!.Version);
        Assert.False(again.IsDue(T0.AddHours(1)));
    }

    [Fact]
    public async Task Server_timeout_is_reported_not_thrown()
    {
        var c = new UpdateCheck(new FakeSource(t => t == FirmwareTarget.Pro3 ? throw new TaskCanceledException("timeout") : [Fw("1.04")]), TempCache());
        var r = await c.CheckAsync([FirmwareTarget.Pro3, FirmwareTarget.UltimateBtDock], T0, default);
        Assert.NotNull(r.Single(x => x.Target == FirmwareTarget.Pro3).Error);
        Assert.Equal("1.04", r.Single(x => x.Target == FirmwareTarget.UltimateBtDock).Latest!.Version);
    }
}
