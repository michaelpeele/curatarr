using Curatarr.Api;
using Curatarr.Engine.Data;
using Xunit;

namespace Curatarr.Tests;

public class BugReportValidationTests
{
    private static readonly string[] FriendlyLabels =
    [
        "Library",
        "Calendar",
        "Account",
        "Sources",
        "Libraries",
        "Rules",
        "Users",
        "Path Mappings",
        "Server",
        "Plex",
        "Activity",
        "Logs",
        "Metadata Providers",
    ];

    private sealed class FakeActivityRecorder : IActivityRecorder
    {
        public List<ActivityEvent> Events { get; } = [];

        public void Record(
            ActivityCategory category,
            string type,
            string actor,
            string detail,
            string? metadata = null) => Events.Add(new ActivityEvent
            {
                Id = Guid.NewGuid().ToString(),
                OccurredAt = DateTimeOffset.UtcNow,
                Category = category,
                Type = type,
                Actor = actor,
                Detail = detail,
                Metadata = metadata,
            });
    }

    private static BugReportSubmission Submission(
        string? page = "Library",
        string? details = "Something went wrong.",
        string? screenshot = null,
        string? capturedAt = null,
        string actor = "viewer@example.com") =>
        new(page, details, screenshot, capturedAt, actor);

    [Theory]
    [InlineData("Library")]
    [InlineData("Calendar")]
    [InlineData("Account")]
    [InlineData("Sources")]
    [InlineData("Libraries")]
    [InlineData("Rules")]
    [InlineData("Users")]
    [InlineData("Path Mappings")]
    [InlineData("Server")]
    [InlineData("Plex")]
    [InlineData("Activity")]
    [InlineData("Logs")]
    [InlineData("Metadata Providers")]
    public void IsValidPage_accepts_every_friendly_label(string page) =>
        Assert.True(BugReportEndpoints.IsValidPage(page));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("library")]
    [InlineData("LIBRARY")]
    [InlineData("metadata providers")]
    [InlineData("Settings")]
    [InlineData("Library.tsx")]
    public void IsValidPage_rejects_unknown_empty_and_case_variations(string? page) =>
        Assert.False(BugReportEndpoints.IsValidPage(page));

    [Fact]
    public void FriendlyLabels_are_exactly_the_thirteen_expected_values() =>
        Assert.Equal(FriendlyLabels.Length, FriendlyLabels.Count(BugReportEndpoints.IsValidPage));

    [Fact]
    public void Details_accept_a_normal_report() =>
        Assert.True(BugReportEndpoints.AreValidDetails("Something went wrong."));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Details_reject_empty_or_whitespace(string? details) =>
        Assert.False(BugReportEndpoints.AreValidDetails(details));

    [Fact]
    public void Details_reject_more_than_4000_characters()
    {
        Assert.True(BugReportEndpoints.AreValidDetails(new string('x', BugReportEndpoints.MaxDetailsLength)));
        Assert.False(BugReportEndpoints.AreValidDetails(new string('x', BugReportEndpoints.MaxDetailsLength + 1)));
    }

    [Fact]
    public void Screenshot_accepts_a_small_jpeg_data_url()
    {
        var dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xD9]);

        Assert.True(BugReportEndpoints.TryDecodeScreenshot(dataUrl, out var bytes));
        Assert.Equal(4, bytes.Length);
    }

    [Fact]
    public void Screenshot_treats_missing_value_as_optional()
    {
        Assert.True(BugReportEndpoints.TryDecodeScreenshot(null, out var nullBytes));
        Assert.Empty(nullBytes);

        Assert.True(BugReportEndpoints.TryDecodeScreenshot("  ", out var blankBytes));
        Assert.Empty(blankBytes);
    }

    [Theory]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    [InlineData("/app/data/bug-reports/one.jpg")]
    [InlineData("data:image/jpeg;base64,not-base64!!")]
    public void Screenshot_rejects_non_jpeg_and_malformed_values(string screenshot) =>
        Assert.False(BugReportEndpoints.TryDecodeScreenshot(screenshot, out _));

    [Fact]
    public void Screenshot_rejects_more_than_one_megabyte_decoded()
    {
        var bytes = new byte[BugReportEndpoints.MaxScreenshotBytes + 1];
        var dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String(bytes);

        Assert.False(BugReportEndpoints.TryDecodeScreenshot(dataUrl, out _));
    }

    [Fact]
    public void CapturedAt_ignores_malformed_values()
    {
        Assert.Null(BugReportEndpoints.ParseCapturedAt("not a timestamp"));
        Assert.Null(BugReportEndpoints.ParseCapturedAt(null));
        Assert.NotNull(BugReportEndpoints.ParseCapturedAt("2026-11-27T10:15:00Z"));
    }

    [Fact]
    public void Valid_submission_persists_once_and_records_exactly_one_user_event()
    {
        var recorder = new FakeActivityRecorder();
        var persistCalls = 0;

        var accepted = BugReportEndpoints.TrySubmit(
            Submission(),
            recorder,
            _ => persistCalls++,
            out var prepared,
            out var error);

        Assert.True(accepted);
        Assert.Null(error);
        Assert.Equal(1, persistCalls);
        Assert.NotNull(prepared);
        Assert.Equal("Library", prepared!.Report.Page);
        Assert.Null(prepared.Report.ScreenshotFileName);

        var evt = Assert.Single(recorder.Events);
        Assert.Equal(ActivityCategory.User, evt.Category);
        Assert.Equal("BugReportSubmitted", evt.Type);
        Assert.Equal("viewer@example.com", evt.Actor);
        Assert.Equal("Library: Something went wrong.", evt.Detail);
    }

    [Fact]
    public void Valid_submission_with_screenshot_names_the_separate_jpeg_file()
    {
        var recorder = new FakeActivityRecorder();
        var dataUrl = "data:image/jpeg;base64," + Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xD9]);

        var accepted = BugReportEndpoints.TrySubmit(
            Submission(screenshot: dataUrl),
            recorder,
            _ => { },
            out var prepared,
            out _);

        Assert.True(accepted);
        Assert.Equal($"{prepared!.Report.Id}.jpg", prepared.Report.ScreenshotFileName);
        Assert.Equal(4, prepared.ScreenshotBytes.Length);
        Assert.Single(recorder.Events);
    }

    [Theory]
    [InlineData("library", "Something went wrong.")]
    [InlineData("Library", "   ")]
    [InlineData("Library", null)]
    public void Invalid_submission_does_not_persist_or_record_activity(string page, string? details)
    {
        var recorder = new FakeActivityRecorder();
        var persistCalls = 0;

        var accepted = BugReportEndpoints.TrySubmit(
            Submission(page, details),
            recorder,
            _ => persistCalls++,
            out _,
            out var error);

        Assert.False(accepted);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Equal(0, persistCalls);
        Assert.Empty(recorder.Events);
    }
}
