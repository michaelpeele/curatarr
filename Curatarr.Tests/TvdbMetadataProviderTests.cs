using System.Net;
using System.Text;
using Curatarr.Engine;
using Xunit;

namespace Curatarr.Tests;

/// <summary>
/// Unit tests for the TVDB v4 fallback provider, using a fake
/// HttpMessageHandler so no network is involved. Covers the login/token
/// flow, search mapping to provider-aware records, the 401 token refresh,
/// the 429 single retry, and construction without credentials.
/// </summary>
public sealed class TvdbMetadataProviderTests
{
    private const string ApiKey = "tvdb-test-api-key";

    private static HttpResponseMessage Response(int status, string body) => new((HttpStatusCode)status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class FakeTvdbHandler : HttpMessageHandler
    {
        public List<string> Calls { get; } = new();
        public string LoginBody { get; set; } = "{\"data\":{\"token\":\"tok-1\"}}";
        public int LoginCount { get; private set; }
        public int LoginStatus { get; set; } = 200;
        public string SearchBody { get; set; } = "{\"data\":[]}";
        public Queue<int> SearchStatuses { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.PathAndQuery;
            Calls.Add($"{request.Method} {path}");

            if (path.EndsWith("/login", StringComparison.Ordinal))
            {
                LoginCount++;
                return Task.FromResult(LoginStatus == 200
                    ? Response(200, LoginBody)
                    : Response(LoginStatus, "{}"));
            }

            if (SearchStatuses.Count > 0 && SearchStatuses.Peek() != 200)
                return Task.FromResult(Response(SearchStatuses.Dequeue(), ""));

            return Task.FromResult(Response(200, SearchBody));
        }
    }

    private static TvdbMetadataProvider Provider(FakeTvdbHandler handler) =>
        new(ApiKey, null, httpClient: new HttpClient(handler)
        {
            BaseAddress = new Uri("http://tvdb.test/v4/")
        });

    private const string SeriesBody = """
        {"status":"success","data":[
          {"tvdb_id":"34567","name":"The Backrooms","year":"2022",
           "poster_url":"https://artworks.thetvdb.com/banners/posters/backrooms.jpg",
           "overview":"Found footage from the liminal maze.","type":"series"},
          {"tvdb_id":"99999","name":"Someone Famous","year":"1990","type":"person"}
        ]}
        """;

    private const string MovieBody = """
        {"status":"success","data":[
          {"tvdb_id":"12345","name":"Test Movie","year":"2020",
           "poster_url":"https://artworks.thetvdb.com/banners/posters/movie.jpg",
           "overview":"A test film.","type":"movie"}
        ]}
        """;

    [Fact]
    public async Task Login_is_sent_once_then_search_maps_series_hit()
    {
        var handler = new FakeTvdbHandler { SearchBody = SeriesBody };
        var provider = Provider(handler);

        var match = await provider.SearchShowAsync("The Backrooms");

        Assert.NotNull(match);
        Assert.Equal(0, match!.TmdbId); // TVDB match: no TMDB id
        Assert.Equal("The Backrooms", match.Title);
        Assert.Equal("https://artworks.thetvdb.com/banners/posters/backrooms.jpg", match.PosterUrl);
        Assert.Equal("Found footage from the liminal maze.", match.Overview);
        Assert.Equal("tvdb", match.Provider);
        Assert.Equal("34567", match.ProviderItemId);
        Assert.Equal(1, handler.LoginCount);
        Assert.Equal(2, handler.Calls.Count); // login + search
        Assert.EndsWith("/login", handler.Calls[0]);
        Assert.Contains("/v4/search?query=", handler.Calls[1]);
    }

    [Fact]
    public async Task SearchMovieAsync_maps_movie_hit_with_provider_fields()
    {
        var handler = new FakeTvdbHandler { SearchBody = MovieBody };
        var provider = Provider(handler);

        var match = await provider.SearchMovieAsync("Test Movie", 2020);

        Assert.NotNull(match);
        Assert.Equal(0, match!.TmdbId);
        Assert.Equal("Test Movie", match.Title);
        Assert.Equal(2020, match.Year);
        Assert.Equal("tvdb", match.Provider);
        Assert.Equal("12345", match.ProviderItemId);
    }

    [Fact]
    public async Task SearchTitlesAsync_labels_movie_and_series_hits_and_skips_other_types()
    {
        var handler = new FakeTvdbHandler { SearchBody = SeriesBody };
        var provider = Provider(handler);

        var results = await provider.SearchTitlesAsync("The Backrooms", null);

        // The person hit must be filtered out.
        Assert.Single(results);
        Assert.Equal("Show", results[0].MediaType);
        Assert.Equal("tvdb", results[0].Provider);
        Assert.Equal("34567", results[0].ProviderItemId);
        Assert.Equal(0, results[0].TmdbId);
    }

    [Fact]
    public async Task Empty_search_result_returns_null_match()
    {
        var handler = new FakeTvdbHandler { SearchBody = "{\"data\":[]}" };
        var provider = Provider(handler);

        Assert.Null(await provider.SearchShowAsync("Nothing"));
        Assert.Null(await provider.SearchMovieAsync("Nothing", 2020));
    }

    [Fact]
    public async Task Unauthorized_response_refreshes_token_and_retries_once()
    {
        var handler = new FakeTvdbHandler { SearchBody = SeriesBody };
        handler.SearchStatuses.Enqueue(401); // first search attempt: stale token
        var provider = Provider(handler);

        var match = await provider.SearchShowAsync("The Backrooms");

        Assert.NotNull(match);
        Assert.Equal(2, handler.LoginCount); // initial login + forced refresh
        Assert.Equal(4, handler.Calls.Count); // login, search(401), login, search retry
    }

    [Fact]
    public async Task TooManyRequests_retries_once_and_succeeds()
    {
        var handler = new FakeTvdbHandler { SearchBody = SeriesBody };
        handler.SearchStatuses.Enqueue(429);
        var provider = Provider(handler);

        var match = await provider.SearchShowAsync("The Backrooms");

        Assert.NotNull(match);
        Assert.Equal(1, handler.LoginCount); // no re-login on 429
        Assert.Equal(3, handler.Calls.Count); // login, search(429), search retry
    }

    [Fact]
    public async Task TooManyRequests_twice_fails_with_no_credential_material()
    {
        var handler = new FakeTvdbHandler { SearchBody = SeriesBody };
        handler.SearchStatuses.Enqueue(429);
        handler.SearchStatuses.Enqueue(429);
        var provider = Provider(handler);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => provider.SearchShowAsync("The Backrooms"));

        Assert.Contains("TVDB request failed", ex.Message);
        Assert.DoesNotContain(ApiKey, ex.Message);
    }

    [Fact]
    public async Task Login_failure_throws_without_exposing_the_api_key_or_pin()
    {
        var handler = new FakeTvdbHandler { LoginStatus = 401 };
        var provider = new TvdbMetadataProvider(ApiKey, "secret-pin", new HttpClient(handler)
        {
            BaseAddress = new Uri("http://tvdb.test/v4/")
        });

        var ex = await Assert.ThrowsAsync<HttpRequestException>(
            () => provider.SearchShowAsync("Anything"));

        Assert.Contains("TVDB login failed", ex.Message);
        Assert.DoesNotContain(ApiKey, ex.Message);
        Assert.DoesNotContain("secret-pin", ex.Message);
    }

    [Fact]
    public void Construction_without_a_key_throws()
    {
        Assert.Throws<ArgumentException>(() => new TvdbMetadataProvider(""));
        Assert.Throws<ArgumentException>(() => new TvdbMetadataProvider("   "));
    }

    [Fact]
    public async Task Detail_and_catalog_methods_return_null_match_only()
    {
        var handler = new FakeTvdbHandler();
        var provider = Provider(handler);

        Assert.Null(await provider.GetMovieDetailsAsync(1));
        Assert.Null(await provider.GetShowDetailsAsync(1));
        Assert.Null(await provider.GetCatalogDetailsAsync(1, Curatarr.Engine.Data.MediaKind.Movie));
        Assert.Equal("tvdb", provider.ProviderId);
    }

    [Fact]
    public async Task Relative_poster_paths_get_the_artwork_host_prefix()
    {
        var handler = new FakeTvdbHandler
        {
            SearchBody = """
                {"data":[{"tvdb_id":"1","name":"Old Payload","year":"2001","poster_url":"/banners/posters/old.jpg","type":"series"}]}
                """
        };
        var provider = Provider(handler);

        var match = await provider.SearchShowAsync("Old Payload");

        Assert.Equal("https://www.thetvdb.com/banners/posters/old.jpg", match!.PosterUrl);
    }
}
