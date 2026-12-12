namespace EightBitDo.Tests;

/// <summary>Local reference data (device dumps and Wine captures). They are not part of the repo, so tests skip without them.</summary>
internal static class Fixtures
{
    public static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "EightBitDo.sln"))) d = d.Parent;
        return d?.FullName ?? AppContext.BaseDirectory;
    }

    public static string? Path_(string rel)
    {
        var p = Path.Combine(Root, rel);
        return File.Exists(p) ? p : null;
    }

    public static byte[]? Bytes(string rel) => Path_(rel) is { } p ? File.ReadAllBytes(p) : null;
}

/// <summary>Fact that is skipped when a local fixture file is missing.</summary>
public sealed class FixtureFactAttribute : FactAttribute
{
    public FixtureFactAttribute(params string[] files)
    {
        var missing = files.Where(f => Fixtures.Path_(f) == null).ToList();
        if (missing.Count > 0) Skip = "Referenzdatei fehlt: " + string.Join(", ", missing);
    }
}
