using OpenSSH_GUI.Services;
using Shouldly;
using Xunit;

namespace OpenSSH_GUI.Tests;

public sealed class ActivityLogTests
{
    private readonly ActivityLog _log = new();

    [Fact]
    public void Current_WhileAnActivityRuns_IsNotReplacedByAnotherResult()
    {
        using var upload = _log.Start("Uploading");
        _log.AddSuccess("Copied");
        _log.Current.ShouldBe(upload);

        upload.Fail("timeout");

        _log.Current.ShouldBe(upload);
        _log.Entries.Select(entry => entry.Text).ShouldBe(["Uploading: timeout", "Copied"]);
    }

    [Fact]
    public void Dispose_WithoutAResult_RemovesOnlyTheCancelledActivity()
    {
        _log.AddSuccess("Copied");
        using (_log.Start("Connecting"))
        using (var loading = _log.Start("Loading"))
        {
            loading.Succeed("Loaded");
        }

        _log.Entries.Select(entry => entry.Text).ShouldBe(["Loaded", "Copied"]);
        _log.Current!.Text.ShouldBe("Loaded");
    }

    [Fact]
    public void Entries_ManyActivities_KeepsTheNewest()
    {
        for (var i = 0; i < 500; i++) _log.AddSuccess($"{i}");

        _log.Entries.Count.ShouldBeLessThan(500);
        _log.Entries[0].Text.ShouldBe("499");
    }
}
