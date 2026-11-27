using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Curatarr.Engine.Data;

namespace Curatarr.Engine;

public record MovieMetadata(
    int TmdbId, string Title, int? Year, string? PosterUrl, string? Overview,
    List<int>? GenreIds = null,
    string? Provider = null,        // stable registry id ("tmdb"/"tvdb"); null = legacy TMDB
    string? ProviderItemId = null); // provider's external id, stored on matched rows

public record ShowMetadata(
    int TmdbId, string Title, string? PosterUrl, string? Overview,
    List<int>? GenreIds = null,
    string? Provider = null,
    string? ProviderItemId = null);

/// <summary>One candidate returned by the admin Match tooling. TVDB
/// candidates carry TmdbId 0 and their TVDB id in ProviderItemId.</summary>
public sealed record TitleSearchResult(
    string MediaType, int TmdbId, string Title, int? Year, string? PosterUrl, string? Overview,
    string? Provider = null,
    string? ProviderItemId = null);

/// <summary>
/// Everything the catalog filter UI needs beyond scan-time metadata:
/// genre ids plus the US certification and studio/network names, fetched
/// in a single TMDB round-trip per title (details + appended ratings).
/// Director (movies) / Creators (shows) and the top cast are included so
/// the free-text search can match people names.
/// </summary>
public record CatalogDetails(
    List<int> GenreIds,
    string? Rating,                    // US certification; null = TMDB has none
    List<string>? ProductionCompanies, // movies only
    List<string>? Networks,            // shows/anime only
    string? Director,                  // movies only
    List<string>? Creators,            // shows/anime only
    List<string>? Cast,                // both, top ~30 in billing order
    string RawJson,                    // full raw response, stashed in TmdbRawDetails
    string RequestedWith               // append_to_response set used for this fetch
);

public record TitleDetails(
    int TmdbId,
    string Title,
    string? Overview,
    string? PosterUrl,
    string? Director,
    List<string>? Creators,
    List<string> Cast,
    List<int>? GenreIds = null
);

public interface IMetadataProvider
{
    /// <summary>Stable registry id ("tmdb"/"tvdb") recorded on matched rows.</summary>
    string ProviderId { get; }

    Task<MovieMetadata?> SearchMovieAsync(string title, int? year, CancellationToken ct = default);
    Task<ShowMetadata?> SearchShowAsync(string title, CancellationToken ct = default);
    Task<IReadOnlyList<TitleSearchResult>> SearchTitlesAsync(string query, int? year, CancellationToken ct = default);
    Task<TitleDetails?> GetMovieDetailsAsync(int tmdbId, CancellationToken ct = default);
    Task<TitleDetails?> GetShowDetailsAsync(int tmdbId, CancellationToken ct = default);
    Task<CatalogDetails?> GetCatalogDetailsAsync(int tmdbId, MediaKind mediaType, CancellationToken ct = default);

    /// <summary>Discard cached search results at the start of one scan/reconcile run.</summary>
    void BeginSearchRun() { }
}

/// <summary>
/// Real TMDB implementation. Get a free API key (v3 auth) at
/// https://www.themoviedb.org/settings/api -- it must be exactly 32
/// hex characters; a truncated key (common copy-paste mistake) fails
/// every request with a 401.
/// </summary>
public class TmdbMetadataProvider : IMetadataProvider
{
    private const string ImageBase = "https://image.tmdb.org/t/p/w500";
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly Dictionary<string, IReadOnlyList<TitleSearchResult>> _searchCache = new();
    private readonly object _searchCacheLock = new();

    public TmdbMetadataProvider(string apiKey, HttpClient? httpClient = null)
    {
        _apiKey = apiKey;
        _http = httpClient ?? new HttpClient
        {
            BaseAddress = new Uri("https://api.themoviedb.org/3/"),
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    public string ProviderId => "tmdb";

    public void BeginSearchRun()
    {
        lock (_searchCacheLock)
        {
            _searchCache.Clear();
        }
    }

    // Manual GetAsync + explicit status check (instead of GetFromJsonAsync)
    // so a failure includes TMDB's actual error body -- "Invalid API key:
    // You must be granted a valid key" is a lot more actionable than a
    // bare "401 Unauthorized" with no context.
    private async Task<T?> GetJsonOrThrowAsync<T>(string url, CancellationToken ct)
    {
        var raw = await GetRawOrThrowAsync(url, ct);
        // JsonSerializerDefaults.Web keeps the same case-insensitive
        // matching ReadFromJsonAsync used (TMDB sends lowercase keys).
        return System.Text.Json.JsonSerializer.Deserialize<T>(
            raw, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
    }

    // Same error handling, but hands back the untouched response body so
    // callers that stash raw JSON (GetCatalogDetailsAsync -> TmdbRawDetails)
    // don't pay for a second round-trip.
    private async Task<string> GetRawOrThrowAsync(string url, CancellationToken ct)
    {
        var resp = await _http.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException(
                $"TMDB request failed ({(int)resp.StatusCode} {resp.StatusCode}): {body}");
        }
        return await resp.Content.ReadAsStringAsync(ct);
    }

    public async Task<MovieMetadata?> SearchMovieAsync(string title, int? year, CancellationToken ct = default)
    {
        var queries = TitleNormalizer.GenerateQueries(title);
        foreach (var (query, fallback) in SearchQueries(queries))
        {
            var candidates = await SearchMovieCandidatesAsync(query, year, ct);
            var match = fallback
                ? candidates.FirstOrDefault(candidate => TitleNormalizer.ContainsTokens(candidate.Title, query))
                : candidates.FirstOrDefault();
            if (match is null) continue;

            return new MovieMetadata(
                TmdbId: match.TmdbId,
                Title: match.Title,
                Year: match.Year,
                PosterUrl: match.PosterUrl,
                Overview: match.Overview,
                GenreIds: null, // Skip genre fetch to avoid doubling TMDB calls during scan
                Provider: ProviderId,
                ProviderItemId: match.ProviderItemId);
        }

        return null;
    }

    public async Task<ShowMetadata?> SearchShowAsync(string title, CancellationToken ct = default)
    {
        var queries = TitleNormalizer.GenerateQueries(title);
        foreach (var (query, fallback) in SearchQueries(queries))
        {
            var candidates = await SearchShowCandidatesAsync(query, null, ct);
            var match = fallback
                ? candidates.FirstOrDefault(candidate => TitleNormalizer.ContainsTokens(candidate.Title, query))
                : candidates.FirstOrDefault();
            if (match is null) continue;

            return new ShowMetadata(
                TmdbId: match.TmdbId,
                Title: match.Title,
                PosterUrl: match.PosterUrl,
                Overview: match.Overview,
                GenreIds: null, // Skip genre fetch to avoid doubling TMDB calls during scan
                Provider: ProviderId,
                ProviderItemId: match.ProviderItemId);
        }

        return null;
    }

    /// <summary>Candidate list for the admin Match modal (movies + TV, ~10 total).</summary>
    public async Task<IReadOnlyList<TitleSearchResult>> SearchTitlesAsync(string query, int? year, CancellationToken ct = default)
    {
        var queries = TitleNormalizer.GenerateQueries(query);
        var found = new Dictionary<string, (TitleSearchResult Result, int Rank)>(StringComparer.OrdinalIgnoreCase);

        var yearProbes = year is > 0
            ? new int?[] { year }
            : new int?[] { 2026, 2025, 2024, 2023, 2022, 2021, 2020, 2019, 2018, 2017, null };

        foreach (var searchYear in yearProbes)
        {
            var queriesForYear = searchYear is null || year is > 0
                ? SearchQueries(queries)
                : SearchQueries(queries).Where(entry => !entry.Fallback).Take(2);

            foreach (var (candidateQuery, fallback) in queriesForYear)
            {
                var candidates = await SearchAllCandidatesAsync(candidateQuery, searchYear, ct);
                foreach (var candidate in candidates)
                {
                    if (fallback && !TitleNormalizer.ContainsTokens(candidate.Title, candidateQuery))
                    {
                        continue;
                    }

                    var key = $"{candidate.MediaType}|{candidate.Provider ?? ProviderId}|{candidate.ProviderItemId}";
                    var rank = TitleNormalizer.Rank(candidate.Title, candidateQuery);
                    if (!found.TryGetValue(key, out var existing) || rank < existing.Rank)
                    {
                        found[key] = (candidate, rank);
                    }
                }
            }
        }

        return found.Values
            .OrderBy(entry => entry.Rank)
            .ThenBy(entry => entry.Result.MediaType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Result.TmdbId)
            .Select(entry => entry.Result)
            .Take(10)
            .ToList();
    }

    private static IEnumerable<(string Query, bool Fallback)> SearchQueries(TitleQuerySet queries)
    {
        foreach (var variant in queries.Variants.Take(4))
        {
            yield return (variant, false);
        }
        foreach (var fallback in queries.Fallbacks.Take(2))
        {
            yield return (fallback, true);
        }
    }

    private async Task<IReadOnlyList<TitleSearchResult>> SearchMovieCandidatesAsync(string query, int? year, CancellationToken ct)
    {
        var key = $"movie|{query}|{year}";
        var cached = ReadCache(key);
        if (cached is not null) return cached;

        var yearParam = year is not null ? $"&year={year}" : "";
        var url = $"search/movie?api_key={_apiKey}&query={Uri.EscapeDataString(query)}{yearParam}";
        var response = await GetJsonOrThrowAsync<TmdbMovieSearchResponse>(url, ct);
        var results = (response?.Results ?? [])
            .Select(m => new TitleSearchResult(
                "Movie", m.Id, m.Title ?? query, TryParseYear(m.ReleaseDate),
                m.PosterPath is not null ? ImageBase + m.PosterPath : null, m.Overview,
                Provider: ProviderId, ProviderItemId: m.Id.ToString()))
            .Cast<TitleSearchResult>()
            .ToList();
        WriteCache(key, results);
        return results;
    }

    private async Task<IReadOnlyList<TitleSearchResult>> SearchShowCandidatesAsync(string query, int? year, CancellationToken ct)
    {
        var key = $"show|{query}|{year}";
        var cached = ReadCache(key);
        if (cached is not null) return cached;

        var yearParam = year is > 0 ? $"&first_air_date_year={year}" : string.Empty;
        var url = $"search/tv?api_key={_apiKey}&query={Uri.EscapeDataString(query)}{yearParam}";
        var response = await GetJsonOrThrowAsync<TmdbTvSearchResponse>(url, ct);
        var results = (response?.Results ?? [])
            .Select(t => new TitleSearchResult(
                "Show", t.Id, t.Name ?? query, TryParseYear(t.FirstAirDate),
                t.PosterPath is not null ? ImageBase + t.PosterPath : null, t.Overview,
                Provider: ProviderId, ProviderItemId: t.Id.ToString()))
            .Cast<TitleSearchResult>()
            .ToList();
        WriteCache(key, results);
        return results;
    }

    private async Task<IReadOnlyList<TitleSearchResult>> SearchAllCandidatesAsync(string query, int? year, CancellationToken ct)
    {
        var key = $"all|{query}|{year}";
        var cached = ReadCache(key);
        if (cached is not null) return cached;

        var movieTask = SearchMovieCandidatesAsync(query, year, ct);
        var showTask = SearchShowCandidatesAsync(query, year, ct);
        await Task.WhenAll(movieTask, showTask);
        var results = (await movieTask).Concat(await showTask).ToList();
        WriteCache(key, results);
        return results;
    }

    private IReadOnlyList<TitleSearchResult>? ReadCache(string key)
    {
        lock (_searchCacheLock)
        {
            return _searchCache.TryGetValue(key, out var cached) ? cached : null;
        }
    }

    private void WriteCache(string key, IReadOnlyList<TitleSearchResult> results)
    {
        lock (_searchCacheLock)
        {
            _searchCache[key] = results;
        }
    }

    public async Task<TitleDetails?> GetMovieDetailsAsync(int tmdbId, CancellationToken ct = default)
    {
        var url = $"movie/{tmdbId}?api_key={_apiKey}&append_to_response=credits";
        var m = await GetJsonOrThrowAsync<TmdbMovieDetailsResponse>(url, ct);
        if (m is null) return null;

        var director = m.Credits?.Crew?.FirstOrDefault(c => c.Job == "Director")?.Name;
        var cast = m.Credits?.Cast?.Take(6).Select(c => c.Name).Where(n => n is not null).Select(n => n!).ToList() ?? new();

        return new TitleDetails(
            TmdbId: m.Id,
            Title: m.Title ?? "",
            Overview: m.Overview,
            PosterUrl: m.PosterPath is not null ? ImageBase + m.PosterPath : null,
            Director: director,
            Creators: null,
            Cast: cast
        );
    }

    public async Task<TitleDetails?> GetShowDetailsAsync(int tmdbId, CancellationToken ct = default)
    {
        var url = $"tv/{tmdbId}?api_key={_apiKey}&append_to_response=credits";
        var t = await GetJsonOrThrowAsync<TmdbTvDetailsResponse>(url, ct);
        if (t is null) return null;

        var creators = t.CreatedBy?.Select(c => c.Name).Where(n => n is not null).Select(n => n!).ToList() ?? new();
        var cast = t.Credits?.Cast?.Take(6).Select(c => c.Name).Where(n => n is not null).Select(n => n!).ToList() ?? new();

        return new TitleDetails(
            TmdbId: t.Id,
            Title: t.Name ?? "",
            Overview: t.Overview,
            PosterUrl: t.PosterPath is not null ? ImageBase + t.PosterPath : null,
            Director: null,
            Creators: creators,
            Cast: cast,
            GenreIds: t.Genres?.Select(g => g.Id).Where(id => id > 0).ToList()
        );
    }

    /// <summary>
    /// One round-trip for everything the catalog filters need: the details
    /// endpoint with release_dates/content_ratings AND credits appended
    /// (US cert, studios/networks, director/creators, top-30 cast). The
    /// raw response body rides along in CatalogDetails.RawJson so the
    /// backfill can stash it for future field expansions without a second
    /// TMDB call. Throws on TMDB failure -- the backfill's per-item catch
    /// leaves the DB columns NULL so the row retries on the next pass.
    /// </summary>
    public async Task<CatalogDetails?> GetCatalogDetailsAsync(int tmdbId, MediaKind mediaType, CancellationToken ct = default)
    {
        var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);

        if (mediaType == MediaKind.Movie)
        {
            const string requestedWith = "release_dates,credits";
            var url = $"movie/{tmdbId}?api_key={_apiKey}&append_to_response={requestedWith}";
            var raw = await GetRawOrThrowAsync(url, ct);
            var m = System.Text.Json.JsonSerializer.Deserialize<TmdbMovieDetailsResponse>(raw, web);
            if (m is null) return null;

            var usRating = m.ReleaseDates?.Results?
                .FirstOrDefault(c => c.Iso31661 == "US")?.ReleaseDates?
                .Select(r => r.Certification)
                .FirstOrDefault(c => !string.IsNullOrWhiteSpace(c));

            var director = m.Credits?.Crew?.FirstOrDefault(c => c.Job == "Director")?.Name;

            return new CatalogDetails(
                GenreIds: m.Genres?.Select(g => g.Id).Where(id => id > 0).ToList() ?? new(),
                Rating: NullIfBlank(usRating),
                ProductionCompanies: CleanNames(m.ProductionCompanies?.Select(c => c.Name)),
                Networks: null,
                Director: NullIfBlank(director),
                Creators: null,
                Cast: TakeCast(m.Credits?.Cast),
                RawJson: raw,
                RequestedWith: requestedWith);
        }
        else
        {
            const string requestedWith = "content_ratings,credits";
            var url = $"tv/{tmdbId}?api_key={_apiKey}&append_to_response={requestedWith}";
            var raw = await GetRawOrThrowAsync(url, ct);
            var t = System.Text.Json.JsonSerializer.Deserialize<TmdbTvDetailsResponse>(raw, web);
            if (t is null) return null;

            var usRating = t.ContentRatings?.Results?
                .FirstOrDefault(c => c.Iso31661 == "US")?.Rating;

            return new CatalogDetails(
                GenreIds: t.Genres?.Select(g => g.Id).Where(id => id > 0).ToList() ?? new(),
                Rating: NullIfBlank(usRating),
                ProductionCompanies: null,
                Networks: CleanNames(t.Networks?.Select(n => n.Name)),
                Director: null,
                Creators: CleanNames(t.CreatedBy?.Select(c => c.Name)),
                Cast: TakeCast(t.Credits?.Cast),
                RawJson: raw,
                RequestedWith: requestedWith);
        }
    }

    // Top cast in TMDB billing order -- 30 is enough to catch notable
    // supporting roles (the free-text search matches these names) without
    // bloating the stored row. The detail modal keeps its own live
    // top-6 fetch for display.
    private const int StoredCastSize = 30;

    private static List<string>? TakeCast(List<TmdbCastMember>? cast)
    {
        var names = cast?.Select(c => c.Name)
                         .Where(n => !string.IsNullOrWhiteSpace(n))
                         .Select(n => n!.Trim())
                         .Take(StoredCastSize)
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .ToList();
        return names is { Count: > 0 } ? names : null;
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static List<string>? CleanNames(IEnumerable<string?>? names) =>
        names?.Where(n => !string.IsNullOrWhiteSpace(n))
              .Select(n => n!.Trim())
              .Distinct(StringComparer.OrdinalIgnoreCase)
              .ToList();

    private static int? TryParseYear(string? releaseDate) =>
        DateTime.TryParse(releaseDate, out var d) ? d.Year : null;

    private record TmdbMovieSearchResponse(List<TmdbMovie>? Results);
    private record TmdbTvSearchResponse(List<TmdbTvShow>? Results);
    private record TmdbMovie(
        int Id,
        string? Title,
        [property: JsonPropertyName("release_date")] string? ReleaseDate,
        [property: JsonPropertyName("poster_path")] string? PosterPath,
        string? Overview);

    private record TmdbTvShow(
        int Id,
        string? Name,
        [property: JsonPropertyName("first_air_date")] string? FirstAirDate,
        [property: JsonPropertyName("poster_path")] string? PosterPath,
        string? Overview);

    private record TmdbMovieDetailsResponse(
        int Id,
        string? Title,
        string? Overview,
        [property: JsonPropertyName("poster_path")] string? PosterPath,
        [property: JsonPropertyName("genres")] List<TmdbGenre>? Genres,
        [property: JsonPropertyName("production_companies")] List<TmdbCompany>? ProductionCompanies,
        [property: JsonPropertyName("release_dates")] TmdbReleaseDatesResponse? ReleaseDates,
        TmdbCredits? Credits);

    private record TmdbTvDetailsResponse(
        int Id,
        string? Name,
        string? Overview,
        [property: JsonPropertyName("poster_path")] string? PosterPath,
        [property: JsonPropertyName("genres")] List<TmdbGenre>? Genres,
        [property: JsonPropertyName("networks")] List<TmdbNetwork>? Networks,
        [property: JsonPropertyName("content_ratings")] TmdbContentRatingsResponse? ContentRatings,
        TmdbCredits? Credits,
        [property: JsonPropertyName("created_by")] List<TmdbPerson>? CreatedBy);
    private record TmdbGenre(int Id, string? Name);
    private record TmdbCompany(string? Name);
    private record TmdbNetwork(string? Name);

    // /movie/{id}/release_dates (appended via append_to_response)
    private record TmdbReleaseDatesResponse(List<TmdbReleaseDateCountry>? Results);
    private record TmdbReleaseDateCountry(
        [property: JsonPropertyName("iso_3166_1")] string? Iso31661,
        [property: JsonPropertyName("release_dates")] List<TmdbReleaseDate>? ReleaseDates);
    private record TmdbReleaseDate(string? Certification);

    // /tv/{id}/content_ratings (appended via append_to_response)
    private record TmdbContentRatingsResponse(List<TmdbContentRatingCountry>? Results);
    private record TmdbContentRatingCountry(
        [property: JsonPropertyName("iso_3166_1")] string? Iso31661,
        string? Rating);

    private record TmdbCredits(List<TmdbCastMember>? Cast, List<TmdbCrewMember>? Crew);
    private record TmdbCastMember(string? Name);
    private record TmdbCrewMember(string? Name, string? Job);
    private record TmdbPerson(string? Name);
}

/// <summary>
/// Offline stand-in for tests/demos.
/// </summary>
public class FakeMetadataProvider : IMetadataProvider
{
    private readonly Dictionary<string, MovieMetadata> _movies;
    private readonly Dictionary<string, ShowMetadata> _shows;

    public FakeMetadataProvider(
        Dictionary<string, MovieMetadata> movies,
        Dictionary<string, ShowMetadata>? shows = null)
    {
        _movies = movies;
        _shows = shows ?? new Dictionary<string, ShowMetadata>();
    }

    public string ProviderId => "tmdb";

    public Task<MovieMetadata?> SearchMovieAsync(string title, int? year, CancellationToken ct = default)
    {
        _movies.TryGetValue(title, out var meta);
        return Task.FromResult(meta);
    }

    public Task<ShowMetadata?> SearchShowAsync(string title, CancellationToken ct = default)
    {
        _shows.TryGetValue(title, out var meta);
        return Task.FromResult(meta);
    }

    public Task<IReadOnlyList<TitleSearchResult>> SearchTitlesAsync(string query, int? year, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<TitleSearchResult>>(Array.Empty<TitleSearchResult>());

    public Task<TitleDetails?> GetMovieDetailsAsync(int tmdbId, CancellationToken ct = default) =>
        Task.FromResult<TitleDetails?>(null);

    public Task<TitleDetails?> GetShowDetailsAsync(int tmdbId, CancellationToken ct = default) =>
        Task.FromResult<TitleDetails?>(null);

    public Task<CatalogDetails?> GetCatalogDetailsAsync(int tmdbId, MediaKind mediaType, CancellationToken ct = default) =>
        Task.FromResult<CatalogDetails?>(null);
}

/// <summary>
/// TVDB v4 (https://api4.thetvdb.com/v4) fallback provider. Match-only:
/// it supplies title/year/poster/overview for movies and series, while all
/// detail and catalog methods return null -- genre/rating/cast enrichment
/// stays TMDB-only, and rows matched here keep TmdbId null so
/// DetailsBackfill naturally skips them.
///
/// Auth: POST /v4/login with { apikey, pin? } returns a bearer token that is
/// cached and reused; a 401 refreshes it once, and a 429 retries once after a
/// short backoff. The key and PIN are only ever sent in the login body --
/// never in URLs, exception messages or log lines.
/// </summary>
public class TvdbMetadataProvider : IMetadataProvider
{
    private const string DefaultBaseAddress = "https://api4.thetvdb.com/v4/";
    private const int MaxAttempts = 2; // first try + one retry on 401/429
    // TVDB v4 tokens are valid for about a month; refresh daily so expiry
    // is handled proactively instead of waiting for a 401.
    private static readonly TimeSpan TokenRefreshInterval = TimeSpan.FromHours(23);
    private static readonly TimeSpan RateLimitBackoff = TimeSpan.FromMilliseconds(750);
    private static readonly System.Text.Json.JsonSerializerOptions JsonWeb =
        new(System.Text.Json.JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string? _pin;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _token;
    private DateTimeOffset _tokenObtainedAt;

    public TvdbMetadataProvider(string apiKey, string? pin = null, HttpClient? httpClient = null)
    {
        // Fail fast and without echoing the (missing) value back.
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("TVDB API key is required.", nameof(apiKey));
        _apiKey = apiKey;
        _pin = string.IsNullOrWhiteSpace(pin) ? null : pin;
        _http = httpClient ?? new HttpClient
        {
            BaseAddress = new Uri(DefaultBaseAddress),
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    public string ProviderId => "tvdb";

    public async Task<MovieMetadata?> SearchMovieAsync(string title, int? year, CancellationToken ct = default)
    {
        var hit = (await SearchAsync(title, ct)).FirstOrDefault(h => MatchesKind(h, "movie") && YearMatches(h, year));
        return hit is null ? null : MapMovie(hit);
    }

    public async Task<ShowMetadata?> SearchShowAsync(string title, CancellationToken ct = default)
    {
        var hit = (await SearchAsync(title, ct)).FirstOrDefault(h => MatchesKind(h, "series"));
        return hit is null ? null : new ShowMetadata(
            TmdbId: 0, // TVDB match -- no TMDB id exists for this title
            Title: hit.Name ?? title,
            PosterUrl: AbsoluteArtwork(hit.PosterUrl ?? hit.ImageUrl),
            Overview: hit.Overview,
            GenreIds: null,
            Provider: ProviderId,
            ProviderItemId: hit.TvdbId);
    }

    /// <summary>
    /// One TVDB search round-trip; movie and series hits are returned in
    /// TVDB's relevance order with their media type preserved so the Match
    /// modal can label candidates. TmdbId stays 0 for TVDB candidates.
    /// </summary>
    public async Task<IReadOnlyList<TitleSearchResult>> SearchTitlesAsync(string query, int? year, CancellationToken ct = default)
    {
        var hits = await SearchAsync(query, ct);
        return hits
            .Where(h => MatchesKind(h, "movie") || MatchesKind(h, "series"))
            .Where(h => YearMatches(h, year))
            .Take(10)
            .Select(h => new TitleSearchResult(
                MediaType: MatchesKind(h, "movie") ? "Movie" : "Show",
                TmdbId: 0,
                Title: h.Name ?? query,
                Year: ParseYear(h.Year),
                PosterUrl: AbsoluteArtwork(h.PosterUrl ?? h.ImageUrl),
                Overview: h.Overview,
                Provider: ProviderId,
                ProviderItemId: h.TvdbId))
            .ToList();
    }

    // Match-only provider: details, credits and catalog enrichment are
    // TMDB-only by design, so every detail path returns null and the
    // callers (source-item details, DetailsBackfill) skip TVDB-only rows
    // because they carry no TmdbId.
    public Task<TitleDetails?> GetMovieDetailsAsync(int tmdbId, CancellationToken ct = default) =>
        Task.FromResult<TitleDetails?>(null);

    public Task<TitleDetails?> GetShowDetailsAsync(int tmdbId, CancellationToken ct = default) =>
        Task.FromResult<TitleDetails?>(null);

    public Task<CatalogDetails?> GetCatalogDetailsAsync(int tmdbId, MediaKind mediaType, CancellationToken ct = default) =>
        Task.FromResult<CatalogDetails?>(null);

    private async Task<List<TvdbSearchHit>> SearchAsync(string query, CancellationToken ct)
    {
        using var resp = await SendAsync(HttpMethod.Get, $"search?query={Uri.EscapeDataString(query)}", ct);
        var payload = await resp.Content.ReadFromJsonAsync<TvdbSearchEnvelope>(JsonWeb, ct);
        return payload?.Data ?? new List<TvdbSearchHit>();
    }

    // Sends an authenticated request with at most one retry: a 401 forces a
    // token refresh (expired/revoked token) and a 429 waits briefly before
    // the single retry. Anything else throws immediately.
    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, CancellationToken ct)
    {
        var token = await GetTokenAsync(ct);
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            var resp = await _http.SendAsync(request, ct);
            var code = (int)resp.StatusCode;

            if (resp.IsSuccessStatusCode) return resp;
            if (attempt < MaxAttempts - 1 && (code == 401 || code == 429))
            {
                resp.Dispose();
                if (code == 401)
                {
                    token = await LoginAsync(ct); // forced refresh, ignores the cached token
                }
                else
                {
                    await Task.Delay(RateLimitBackoff, ct);
                }
                continue;
            }

            // TVDB error bodies never contain our credentials, and the
            // request URL carries no key either -- the key only travels in
            // the login body, which is never echoed here.
            var body = (await resp.Content.ReadAsStringAsync(ct)).Trim();
            if (body.Length > 300) body = body[..300];
            throw new HttpRequestException(
                $"TVDB request failed ({code} {resp.StatusCode}){(body.Length > 0 ? $": {body}" : "")}.");
        }
    }

    // Returns a cached token when one is fresh enough; otherwise performs
    // the login POST. The double-checked pattern keeps concurrent scans from
    // logging in once per lookup.
    private async Task<string> GetTokenAsync(CancellationToken ct)
    {
        if (HasFreshToken()) return _token!;
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (HasFreshToken()) return _token!;
            return await LoginAsync(ct);
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private bool HasFreshToken() =>
        _token is not null && DateTimeOffset.UtcNow - _tokenObtainedAt < TokenRefreshInterval;

    private async Task<string> LoginAsync(CancellationToken ct)
    {
        var payload = new Dictionary<string, string> { ["apikey"] = _apiKey };
        if (_pin is not null) payload["pin"] = _pin;

        using var resp = await _http.PostAsJsonAsync("login", payload, ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"TVDB login failed ({(int)resp.StatusCode} {resp.StatusCode}). Check the TVDB API key and PIN configuration.");

        var result = await resp.Content.ReadFromJsonAsync<TvdbLoginResponse>(JsonWeb, ct);
        var token = result?.Data?.Token;
        if (string.IsNullOrWhiteSpace(token))
            throw new HttpRequestException("TVDB login succeeded but returned no bearer token.");

        _token = token;
        _tokenObtainedAt = DateTimeOffset.UtcNow;
        return token;
    }

    // TVDB search results mix movies, series, people and artworks; filter to
    // the requested entity type. A hit with no recognizable type is kept only
    // when we are not filtering (SearchTitlesAsync filters both ways itself).
    private static bool MatchesKind(TvdbSearchHit hit, string kind)
    {
        var type = hit.Type ?? hit.PrimaryType ?? hit.EntityType;
        return type is null || type.Contains(kind, StringComparison.OrdinalIgnoreCase);
    }

    private static bool YearMatches(TvdbSearchHit hit, int? year) =>
        year is null || ParseYear(hit.Year) is null || ParseYear(hit.Year) == year;

    private static MovieMetadata MapMovie(TvdbSearchHit hit) => new(
        TmdbId: 0,
        Title: hit.Name ?? "",
        Year: ParseYear(hit.Year),
        PosterUrl: AbsoluteArtwork(hit.PosterUrl ?? hit.ImageUrl),
        Overview: hit.Overview,
        GenreIds: null,
        Provider: "tvdb",
        ProviderItemId: hit.TvdbId);

    // TVDB search responses return absolute artwork URLs; older payloads
    // sometimes carry a bare path, so prefix the artwork host when needed.
    private static string? AbsoluteArtwork(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? url
            : "https://www.thetvdb.com" + (url.StartsWith('/') ? url : "/" + url);
    }

    private static int? ParseYear(string? year) =>
        int.TryParse(year?[..Math.Min(4, year.Length)], out var y) ? y : null;

    private record TvdbLoginResponse(TvdbLoginData? Data);
    private record TvdbLoginData(string? Token);

    private record TvdbSearchEnvelope(List<TvdbSearchHit>? Data);
    private record TvdbSearchHit(
        [property: JsonPropertyName("tvdb_id")] string? TvdbId,
        string? Name,
        string? Year,
        [property: JsonPropertyName("poster_url")] string? PosterUrl,
        [property: JsonPropertyName("image_url")] string? ImageUrl,
        string? Overview,
        string? Type,
        [property: JsonPropertyName("primary_type")] string? PrimaryType,
        [property: JsonPropertyName("entity_type")] string? EntityType);
}
