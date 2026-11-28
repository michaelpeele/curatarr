using Curatarr.Api;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Curatarr.Tests;

public class SpaStaticFilesTests
{
    [Theory]
    [InlineData("GET", "/", "")]
    [InlineData("HEAD", "/", "")]
    [InlineData("GET", "/library", "")]
    [InlineData("HEAD", "/library", "")]
    [InlineData("GET", "/library/123", "")]
    [InlineData("HEAD", "/library/123", "")]
    [InlineData("GET", "/library/", "")]
    [InlineData("HEAD", "/library/", "")]
    [InlineData("GET", "/library", "?view=grid")]
    [InlineData("HEAD", "/library", "?view=grid")]
    public void IsFallbackEligible_allows_get_and_head_for_client_routes(
        string method, string path, string queryString)
    {
        var request = CreateRequest(method, path, queryString);

        Assert.True(SpaStaticFiles.IsFallbackEligible(request));
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public void IsFallbackEligible_rejects_non_read_methods(string method)
    {
        var request = CreateRequest(method, "/library");

        Assert.False(SpaStaticFiles.IsFallbackEligible(request));
    }

    [Fact]
    public void IsFallbackEligible_rejects_null_request()
    {
        Assert.False(SpaStaticFiles.IsFallbackEligible(null!));
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/api/status")]
    [InlineData("/API/status")]
    [InlineData("/hubs")]
    [InlineData("/hubs/scan")]
    [InlineData("/HUBS/scan")]
    [InlineData("/health")]
    [InlineData("/Health/live")]
    [InlineData("/healthz")]
    [InlineData("/HEALTHZ")]
    [InlineData("/swagger")]
    [InlineData("/Swagger/index.html")]
    public void IsFallbackEligible_rejects_reserved_first_segments(string path)
    {
        var request = CreateRequest("GET", path);

        Assert.False(SpaStaticFiles.IsFallbackEligible(request));
    }

    [Theory]
    [InlineData("/swagger.json")]
    [InlineData("/swagger-ui.html")]
    [InlineData("/Swagger.json")]
    [InlineData("/SWAGGER-UI.HTML")]
    [InlineData("/swagger-ui/index.html")]
    public void IsFallbackEligible_rejects_swagger_style_first_segments(string path)
    {
        var request = CreateRequest("GET", path);

        Assert.False(SpaStaticFiles.IsFallbackEligible(request));
    }

    [Theory]
    [InlineData("/swaggerish")]
    [InlineData("/Swaggerish123")]
    [InlineData("/swaggerish/details")]
    public void IsFallbackEligible_allows_non_reserved_swagger_prefixed_segments(string path)
    {
        var request = CreateRequest("GET", path);

        Assert.True(SpaStaticFiles.IsFallbackEligible(request));
    }

    [Theory]
    [InlineData("/assets/app.js")]
    [InlineData("/images/poster.jpg")]
    [InlineData("/library/movie.mkv")]
    [InlineData("/.well-known/app.json")]
    public void IsFallbackEligible_rejects_missing_assets_with_file_extensions(string path)
    {
        var request = CreateRequest("GET", path);

        Assert.False(SpaStaticFiles.IsFallbackEligible(request));
    }

    [Theory]
    [InlineData("/library/123/details")]
    [InlineData("/library/123/season/2")]
    [InlineData("/watch/movie")]
    public void IsFallbackEligible_allows_extensionless_multi_segment_routes(string path)
    {
        var request = CreateRequest("GET", path);

        Assert.True(SpaStaticFiles.IsFallbackEligible(request));
    }

    [Fact]
    public void GetIndexPath_uses_explicit_web_root()
    {
        WithTempWebRoot(writeIndex: true, root =>
        {
            Assert.Equal(Path.Combine(root, "index.html"), SpaStaticFiles.GetIndexPath(root));
        });
    }

    [Fact]
    public void GetIndexPath_without_root_uses_web_root_path()
    {
        Assert.Equal(
            Path.Combine(SpaStaticFiles.WebRootPath, "index.html"),
            SpaStaticFiles.GetIndexPath());
    }

    [Fact]
    public void IsEnabled_true_when_index_file_exists()
    {
        WithTempWebRoot(writeIndex: true, root =>
        {
            Assert.True(SpaStaticFiles.IsEnabled(root));
        });
    }

    [Fact]
    public void IsEnabled_false_when_index_file_is_missing()
    {
        WithTempWebRoot(writeIndex: false, root =>
        {
            Assert.False(SpaStaticFiles.IsEnabled(root));
        });
    }

    [Fact]
    public void IsEnabled_false_when_index_html_is_a_directory()
    {
        WithTempWebRoot(writeIndex: false, root =>
        {
            Directory.CreateDirectory(Path.Combine(root, "index.html"));

            Assert.False(SpaStaticFiles.IsEnabled(root));
        });
    }

    private static HttpRequest CreateRequest(string method, string path, string queryString = "")
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        if (!string.IsNullOrEmpty(queryString))
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        return context.Request;
    }

    private static void WithTempWebRoot(bool writeIndex, Action<string> test)
    {
        var root = Path.Combine(
            Path.GetTempPath(), "curatarr-spa-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        try
        {
            if (writeIndex)
            {
                File.WriteAllText(
                    Path.Combine(root, "index.html"),
                    "<html><body>Curatarr</body></html>");
            }

            test(root);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
