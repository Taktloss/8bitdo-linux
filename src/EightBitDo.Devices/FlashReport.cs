using EightBitDo.Firmware;

namespace EightBitDo.Devices;

public enum FlashOutcome
{
    /// <summary>The controller reports the new version.</summary>
    Confirmed,
    /// <summary>The controller is back but cannot be asked for its version in this state (Ultimate as a gamepad).</summary>
    Restarted,
    /// <summary>The controller is back and still reports another version.</summary>
    OtherVersion,
    /// <summary>Everything was written, but the controller did not show up again in time.</summary>
    NotSeen,
    /// <summary>Writing stopped with an error.</summary>
    Failed,
}

/// <summary>
/// Result of one firmware update and the report a user may send about it. Nothing is ever sent from here: the report
/// is a prefilled GitHub issue that the user reads, edits and submits (or not) in the browser.
/// It deliberately holds no serial numbers, no profile data and no paths below the home directory.
/// </summary>
public sealed record FlashReport(FirmwareTarget Target, string? Before, string Wanted, FlashOutcome Outcome,
                                 string? Seen = null, string? Error = null, int Percent = 100)
{
    /// <summary>What the devices found after an update say about it.</summary>
    public static (FlashOutcome Outcome, string? Seen) Evaluate(FirmwareTarget target, string wanted, IEnumerable<InstalledDevice> found)
    {
        if (found.FirstOrDefault(d => d.Target == target) is not { } dev) return (FlashOutcome.NotSeen, null);
        if (dev.Version is not { } v) return (FlashOutcome.Restarted, null);
        return (FirmwareVersion.ToNumber(v) == FirmwareVersion.ToNumber(wanted) ? FlashOutcome.Confirmed : FlashOutcome.OtherVersion, v);
    }

    public string Summary => Outcome switch
    {
        FlashOutcome.Confirmed => $"✅ Bestätigt: Der Controller meldet Version {Seen}.",
        FlashOutcome.Restarted => "✅ Geschrieben, der Controller startet wieder. Die Version ist erst nach „Ultimate einstellen“ bestätigt.",
        FlashOutcome.OtherVersion => $"⚠ Der Controller startet, meldet aber weiter Version {Seen} statt {Wanted}.",
        FlashOutcome.NotSeen => "⚠ Alles geschrieben, aber der Controller hat sich nicht wieder gemeldet. Bitte ab- und anstecken.",
        _ => $"❌ {Error}",
    };

    public string Body(string? home = null)
    {
        home ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var error = Error;
        if (error != null && home.Length > 1) error = error.Replace(home, "~");
        if (error?.Length > 600) error = error[..600] + " …";
        var result = Outcome switch
        {
            FlashOutcome.Confirmed => "erfolgreich, neue Version vom Controller bestätigt",
            FlashOutcome.Restarted => "geschrieben, Controller startet wieder, Version nicht ausgelesen",
            FlashOutcome.OtherVersion => $"geschrieben, Controller meldet aber {Seen}",
            FlashOutcome.NotSeen => "geschrieben, Controller nicht wieder erschienen",
            _ => $"abgebrochen bei {Percent} %",
        };
        return $"""
            **Gerät:** {Target}
            **Firmware:** {Before ?? "unbekannt"} → {Wanted}
            **Ergebnis:** {result}
            **Programmversion:** {AppUpdateCheck.Current}
            {(error == null ? "" : $"**Fehler:** {error}\n")}
            <!-- Optional: Funktioniert der Controller danach normal? Was ist dir aufgefallen? -->
            """;
    }

    public string IssueUrl(string? home = null) =>
        $"{AppUpdateCheck.RepoUrl}/issues/new?title={Uri.EscapeDataString($"Firmware-Update {Target} {Wanted}: {Outcome}")}&body={Uri.EscapeDataString(Body(home))}";
}
