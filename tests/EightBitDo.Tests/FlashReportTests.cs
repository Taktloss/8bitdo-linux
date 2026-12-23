using EightBitDo.Devices;
using EightBitDo.Firmware;

namespace EightBitDo.Tests;

public class FlashReportTests
{
    static FlashOutcome Eval(params InstalledDevice[] found) => FlashReport.Evaluate(FirmwareTarget.Pro3, "2.02", found).Outcome;

    [Fact]
    public void Outcome_follows_what_the_controller_reports()
    {
        Assert.Equal(FlashOutcome.Confirmed, Eval(new InstalledDevice(FirmwareTarget.Pro3, "2.02", "")));
        Assert.Equal(FlashOutcome.OtherVersion, Eval(new InstalledDevice(FirmwareTarget.Pro3, "2.00", "")));
        Assert.Equal(FlashOutcome.Restarted, Eval(new InstalledDevice(FirmwareTarget.Pro3, null, "")));
        Assert.Equal(FlashOutcome.NotSeen, Eval());
        // the receiver answering says nothing about the pad
        Assert.Equal(FlashOutcome.NotSeen, Eval(new InstalledDevice(FirmwareTarget.Pro3Adapter, "2.02", "")));
    }

    [Fact]
    public void Report_hides_the_home_directory_and_stays_in_the_repository()
    {
        var r = new FlashReport(FirmwareTarget.UltimateBt, null, "1.11", FlashOutcome.Failed, Error: "Kaputt: /home/anna/x.dat & mehr", Percent: 42);
        var body = r.Body("/home/anna");
        Assert.DoesNotContain("anna", body);
        Assert.Contains("~/x.dat & mehr", body);
        Assert.Contains("42 %", body);
        var url = new Uri(r.IssueUrl("/home/anna"));
        Assert.StartsWith(AppUpdateCheck.RepoUrl + "/issues/new?", url.AbsoluteUri);
        Assert.Equal(2, url.Query.Split('&').Length); // title and body only, "&" in the text is escaped
        Assert.DoesNotContain("anna", url.AbsoluteUri);
    }

    [Fact]
    public void Long_errors_are_cut() =>
        Assert.True(new FlashReport(FirmwareTarget.Pro3, "2.00", "2.02", FlashOutcome.Failed, Error: new string('x', 9000)).IssueUrl("/h").Length < 4000);
}
