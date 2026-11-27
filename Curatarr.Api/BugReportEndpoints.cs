using System.Globalization;
using System.Text.Json;
using Curatarr.Engine.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Curatarr.Api;

public static class BugReportEndpoints
{
    public const string RateLimitPolicy = "bug-reports";
    public const int MaxDetailsLength = 4000;
    public const int MaxScreenshotBytes = 1_000_000;

    private const string ScreenshotPrefix = "data:image/jpeg;base64,";
    private const int MaxBase64Characters = 1_400_000;

    // Keep in sync with PAGE_LABELS in Curatarr.Web/src/components/Sidebar.tsx (source of truth).
    private static readonly string[] AllowedPages =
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

    public static void MapBugReportEndpoints(this WebApplication app)
    {
        app.MapPost("/api/bug-reports", async (HttpContext context, IActivityRecorder recorder) =>
        {
            BugReportPayload? payload;
            try
            {
                payload = await context.Request.ReadFromJsonAsync<BugReportPayload>();
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "Invalid JSON." });
            }

            if (payload is null)
                return Results.BadRequest(new { error = "A report body is required." });

            var submission = new BugReportSubmission(
                payload.Page,
                payload.Details,
                payload.Screenshot,
                payload.CapturedAt,
                ActivityRecorder.ActorFrom(context.User));

            try
            {
                if (!TrySubmit(
                        submission,
                        recorder,
                        prepared => Persist(app.Environment.ContentRootPath, prepared),
                        out var prepared,
                        out var error))
                {
                    return Results.BadRequest(new { error });
                }

                return Results.Ok(new { ok = true, id = prepared!.Report.Id });
            }
            catch (Exception ex)
            {
                app.Logger.LogError(ex, "Failed to store bug report");
                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            }
        })
        .RequireAuthorization()
        .RequireRateLimiting(RateLimitPolicy);
    }

    public static bool IsValidPage(string? page) =>
        page is not null && Array.Exists(AllowedPages, allowed => string.Equals(allowed, page, StringComparison.Ordinal));

    public static bool AreValidDetails(string? details) =>
        !string.IsNullOrWhiteSpace(details) && details.Length <= MaxDetailsLength;

    public static bool TryDecodeScreenshot(string? screenshot, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(screenshot)) return true;
        if (!screenshot.StartsWith(ScreenshotPrefix, StringComparison.Ordinal)) return false;

        var base64 = screenshot[ScreenshotPrefix.Length..];
        if (base64.Length == 0 || base64.Length > MaxBase64Characters) return false;

        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return false;
        }

        return bytes.Length <= MaxScreenshotBytes;
    }

    public static DateTimeOffset? ParseCapturedAt(string? capturedAt) =>
        DateTimeOffset.TryParse(
            capturedAt,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var parsed)
            ? parsed
            : null;

    public static bool TryPrepare(
        BugReportSubmission submission,
        out BugReportPrepared? prepared,
        out string? error)
    {
        prepared = null;
        error = null;

        if (!IsValidPage(submission.Page))
        {
            error = "Unknown page label.";
            return false;
        }

        if (!AreValidDetails(submission.Details))
        {
            error = string.IsNullOrWhiteSpace(submission.Details)
                ? "Details are required."
                : $"Details must be at most {MaxDetailsLength} characters.";
            return false;
        }

        if (!TryDecodeScreenshot(submission.Screenshot, out var screenshotBytes))
        {
            error = "Screenshot must be a JPEG data URL of at most 1 MB.";
            return false;
        }

        var id = Guid.NewGuid().ToString("N");
        var submittedAt = DateTimeOffset.UtcNow;
        var report = new BugReportRecord(
            id,
            submission.Page!,
            submission.Details!.Trim(),
            submission.Actor,
            submittedAt,
            ParseCapturedAt(submission.CapturedAt),
            null,
            screenshotBytes.Length > 0 ? $"{id}.jpg" : null);

        prepared = new BugReportPrepared(report, screenshotBytes);
        return true;
    }

    public static void RecordActivity(IActivityRecorder recorder, BugReportRecord report)
    {
        var detail = report.Details.Length <= 200 ? report.Details : report.Details[..200];
        recorder.Record(ActivityCategory.User, "BugReportSubmitted", report.Actor, $"{report.Page}: {detail}");
    }

    public static bool TrySubmit(
        BugReportSubmission submission,
        IActivityRecorder recorder,
        Action<BugReportPrepared> persist,
        out BugReportPrepared? prepared,
        out string? error)
    {
        if (!TryPrepare(submission, out prepared, out error)) return false;

        var accepted = prepared!;
        persist(accepted);
        RecordActivity(recorder, accepted.Report);
        error = null;
        return true;
    }

    private static void Persist(string contentRoot, BugReportPrepared prepared)
    {
        var directory = Path.Combine(contentRoot, "bug-reports");
        Directory.CreateDirectory(directory);

        var report = prepared.Report;
        var metadata = new
        {
            id = report.Id,
            page = report.Page,
            details = report.Details,
            submittedBy = report.Actor,
            submittedAt = report.SubmittedAt,
            capturedAt = report.CapturedAt,
            captureNote = report.CaptureNote,
            screenshot = report.ScreenshotFileName,
        };
        var json = JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true });
        var jsonPath = Path.Combine(directory, $"{report.SubmittedAt:yyyyMMdd-HHmmss}-{report.Id}.json");
        File.WriteAllText(jsonPath, json);

        if (prepared.ScreenshotBytes.Length > 0)
            File.WriteAllBytes(Path.Combine(directory, report.ScreenshotFileName!), prepared.ScreenshotBytes);
    }
}

public sealed record BugReportPayload(string? Page, string? Details, string? Screenshot, string? CapturedAt);

public sealed record BugReportSubmission(
    string? Page,
    string? Details,
    string? Screenshot,
    string? CapturedAt,
    string Actor);

public sealed record BugReportRecord(
    string Id,
    string Page,
    string Details,
    string Actor,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? CapturedAt,
    string? CaptureNote,
    string? ScreenshotFileName);

public sealed record BugReportPrepared(BugReportRecord Report, byte[] ScreenshotBytes);
