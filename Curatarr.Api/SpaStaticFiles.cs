namespace Curatarr.Api;

public static class SpaStaticFiles
{
    private const string IndexFileName = "index.html";

    private static readonly HashSet<string> ReservedFirstSegments =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "api",
            "hubs",
            "health",
            "healthz",
            "swagger"
        };

    // Single-container hosting places the SPA next to the API assembly. The
    // content root stays on /app/data and must not affect web root discovery.
    public static string WebRootPath => Path.Combine(AppContext.BaseDirectory, "wwwroot");

    public static string GetIndexPath(string? webRootPath = null) =>
        Path.Combine(webRootPath ?? WebRootPath, IndexFileName);

    public static bool IsEnabled(string? webRootPath = null) =>
        File.Exists(GetIndexPath(webRootPath));

    public static bool IsFallbackEligible(HttpRequest request)
    {
        if (request is null) return false;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)) return false;

        var segments = (request.Path.Value ?? string.Empty)
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return true; // "/"

        var first = segments[0];
        if (ReservedFirstSegments.Contains(first)) return false;

        // Also cover Swagger UI endpoints such as /swagger-ui.html and
        // /swagger.json without widening the reserved "swagger" segment.
        const string swagger = "swagger";
        if (first.StartsWith(swagger, StringComparison.OrdinalIgnoreCase))
        {
            var suffixIndex = swagger.Length;
            if (first.Length == suffixIndex || !char.IsLetterOrDigit(first[suffixIndex]))
                return false;
        }

        // Static files are served earlier. A path with a file extension that
        // reaches the fallback is a missing asset, so let it 404.
        return Path.GetExtension(segments[^1]).Length == 0;
    }
}
