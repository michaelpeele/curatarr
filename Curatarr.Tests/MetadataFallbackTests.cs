using Curatarr.Api;
using Curatarr.Engine;
using Curatarr.Engine.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Curatarr.Tests;

/// <summary>
/// Fallback-chain behaviour: providers are tried in the saved priority
/// order, the first usable match wins, a failing/empty provider lets the
/// next one answer, and rows record which provider matched. Uses stub
/// providers and the real scanner/merge logic against temp directories and
/// an in-memory SQLite database.
/// </summary>
public sealed class MetadataFallbackTests
{
    private sealed class StubProvider : IMetadataProvider
    {
        private readonly MovieMetadata? _movie;
        private readonly ShowMetadata? _show;
        private readonly Exception? _movieError;
        private readonly Exception? _showError;

        public StubProvider(
            string id,
            MovieMetadata? movie = null,
            ShowMetadata? show = null,
            Exception? movieError = null,
            Exception? showError = null)
        {
            ProviderId = id;
            _movie = movie;
            _show = show;
            _movieError = movieError;
            _showError = showError;
        }

        public string ProviderId { get; }
        public int MovieCalls { get; private set; }
        public int ShowCalls { get; private set; }

        public Task<MovieMetadata?> SearchMovieAsync(string title, int? year, CancellationToken ct = default)
        {
            MovieCalls++;
            return _movieError is not null ? Task.FromException<MovieMetadata?>(_movieError) : Task.FromResult(_movie);
        }

        public Task<ShowMetadata?> SearchShowAsync(string title, CancellationToken ct = default)
        {
            ShowCalls++;
            return _showError is not null ? Task.FromException<ShowMetadata?>(_showError) : Task.FromResult(_show);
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

    private sealed class StubResolver(params IMetadataProvider[] providers) : IMetadataProviderResolver
    {
        public Task<IReadOnlyList<string>> GetOrderAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>(providers.Select(p => p.ProviderId).ToList());

        public Task<IReadOnlyList<IMetadataProvider>> ResolveAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<IMetadataProvider>>(providers);

        public Task SaveOrderAsync(IEnumerable<string> order, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static readonly MovieMetadata TmdbMovie =
        new(101, "TMDB Title", 2020, "poster.jpg", "tmdb overview", Provider: "tmdb", ProviderItemId: "101");

    private static readonly MovieMetadata TvdbMovie =
        new(0, "TVDB Title", 2020, "poster-tvdb.jpg", "tvdb overview", Provider: "tvdb", ProviderItemId: "34567");

    // Movie folder layout: "<root>/Title (Year)/file.mkv"
    private static (SourceRoot Root, string Dir) TempMovieRoot(string name)
    {
        var dir = Directory.CreateTempSubdirectory("curatarr-fallback-").FullName;
        Directory.CreateDirectory(Path.Combine(dir, "Test Movie (2020)"));
        File.WriteAllText(Path.Combine(dir, "Test Movie (2020)", "file.mkv"), "x");
        return (new SourceRoot { Id = name, Name = name, Path = dir, MediaType = MediaKind.Movie }, dir);
    }

    private static async Task<SourceItem> ScanSingleMovieAsync(params IMetadataProvider[] providers)
    {
        var (root, dir) = TempMovieRoot(providers[0].ProviderId);
        try
        {
            var scanner = new LibraryScanner(new StubResolver(providers), NullLogger<LibraryScanner>.Instance);
            var items = await scanner.ScanAsync([root]);
            var item = Assert.Single(items);
            return item;
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Tmdb_first_wins_when_it_has_a_usable_match()
    {
        var tmdb = new StubProvider("tmdb", movie: TmdbMovie);
        var tvdb = new StubProvider("tvdb", movie: TvdbMovie);

        var item = await ScanSingleMovieAsync(tmdb, tvdb);

        Assert.Equal(101, item.TmdbId);
        Assert.Equal("tmdb", item.MetadataProvider);
        Assert.Equal("101", item.ProviderItemId);
        Assert.Equal("TMDB Title", item.Title);
        Assert.Equal(1, tmdb.MovieCalls);
        Assert.Equal(0, tvdb.MovieCalls); // never consulted
    }

    [Fact]
    public async Task Tmdb_empty_result_falls_back_to_tvdb()
    {
        var tmdb = new StubProvider("tmdb"); // null = no usable match
        var tvdb = new StubProvider("tvdb", movie: TvdbMovie);

        var item = await ScanSingleMovieAsync(tmdb, tvdb);

        Assert.Null(item.TmdbId); // TVDB-only rows keep TmdbId null
        Assert.Equal("tvdb", item.MetadataProvider);
        Assert.Equal("34567", item.ProviderItemId);
        Assert.Equal("TVDB Title", item.Title);
        Assert.Equal("tvdb overview", item.Overview);
    }

    [Fact]
    public async Task Tmdb_api_error_falls_back_to_tvdb()
    {
        var tmdb = new StubProvider("tmdb", movieError: new HttpRequestException("TMDB request failed (401)"));
        var tvdb = new StubProvider("tvdb", movie: TvdbMovie);

        var item = await ScanSingleMovieAsync(tmdb, tvdb);

        Assert.Equal("tvdb", item.MetadataProvider);
        Assert.Equal("34567", item.ProviderItemId);
        Assert.Null(item.TmdbId);
    }

    [Fact]
    public async Task Both_providers_failing_leaves_the_row_unmatched()
    {
        var tmdb = new StubProvider("tmdb", movieError: new HttpRequestException("down"));
        var tvdb = new StubProvider("tvdb", movie: null);

        var item = await ScanSingleMovieAsync(tmdb, tvdb);

        Assert.Null(item.TmdbId);
        Assert.Null(item.MetadataProvider);
        Assert.Null(item.ProviderItemId);
        Assert.Equal("Test Movie", item.Title); // folder-name fallback
    }

    [Fact]
    public async Task Unconfigured_tvdb_is_skipped_by_the_registry_chain()
    {
        // Registry knows both ids but only TMDB has an implementation.
        var tmdb = new StubProvider("tmdb", movie: TmdbMovie);
        var registry = MetadataProviderRegistry.CreateDefault(tmdb);

        var resolved = registry.Resolve(["tvdb", "tmdb"]); // tvdb listed first, but unconfigured

        var single = Assert.Single(resolved);
        Assert.Same(tmdb, single);

        // The scanner only ever sees registry-resolved providers.
        var tvdb = new StubProvider("tvdb", movie: TvdbMovie);
        var scanner = new LibraryScanner(new StubResolver(resolved.ToArray()), NullLogger<LibraryScanner>.Instance);
        var (root, dir) = TempMovieRoot("r");
        try
        {
            var items = await scanner.ScanAsync([root]);
            var item = Assert.Single(items);
            Assert.Equal("tmdb", item.MetadataProvider);
            Assert.Equal(0, tvdb.MovieCalls);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Show_scan_records_the_matching_provider_on_episode_rows()
    {
        var dir = Directory.CreateTempSubdirectory("curatarr-fallback-show-").FullName;
        Directory.CreateDirectory(Path.Combine(dir, "Backrooms Series", "Season 1"));
        File.WriteAllText(Path.Combine(dir, "Backrooms Series", "Season 1", "Show - S01E01 - Pilot.mkv"), "x");
        var root = new SourceRoot { Id = "s", Name = "s", Path = dir, MediaType = MediaKind.Show };
        try
        {
            var tvdb = new StubProvider("tvdb", show: new ShowMetadata(0, "The Backrooms", "p.jpg", "ov", Provider: "tvdb", ProviderItemId: "777"));
            var scanner = new LibraryScanner(new StubResolver(tvdb), NullLogger<LibraryScanner>.Instance);

            var items = await scanner.ScanAsync([root]);
            var episode = Assert.Single(items);
            Assert.Null(episode.TmdbId);
            Assert.Equal("tvdb", episode.MetadataProvider);
            Assert.Equal("777", episode.ProviderItemId);
            Assert.Equal("The Backrooms", episode.ShowTitle);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static DbContextOptions<CuratarrDbContext> SqliteOptions(SqliteConnection connection) =>
        new DbContextOptionsBuilder<CuratarrDbContext>()
            .UseSqlite(connection)
            .Options;

    [Fact]
    public async Task Rescan_of_a_tvdb_only_manual_match_survives_with_tmdbid_null_and_details_null()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = SqliteOptions(connection);

        var stored = new SourceItem
        {
            Id = "r:file.mkv",
            SourceRootId = "r",
            RelativePath = "file.mkv",
            MediaType = MediaKind.Movie,
            Title = "TVDB Title",
            ShowTitle = "TVDB Title",
            Year = 2020,
            TmdbId = null,
            MetadataProvider = "tvdb",
            ProviderItemId = "34567",
            PosterUrl = "poster-tvdb.jpg",
            Overview = "tvdb overview",
            ManuallyMatched = true
        };

        await using (var db = new CuratarrDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.SourceRoots.Add(new SourceRoot { Id = "r", Name = "r", Path = "/media/r", MediaType = MediaKind.Movie });
            db.SourceItems.Add(stored);
            await db.SaveChangesAsync();
        }

        // Next scan runs while TVDB still matches; the merge must freeze the
        // manually matched row, including its null TmdbId and empty details.
        var rescan = new SourceItem
        {
            Id = "r:file.mkv",
            SourceRootId = "r",
            RelativePath = "file.mkv",
            MediaType = MediaKind.Movie,
            Title = "Fresh Scan Title",
            Year = 2020,
            TmdbId = 555,
            MetadataProvider = "tmdb",
            ProviderItemId = "555",
            PosterUrl = "new.jpg",
            Overview = "new overview"
        };

        await using (var db = new CuratarrDbContext(options))
        {
            var (created, updated) = await ScanMerge.ApplyAsync(db, [rescan]);
            Assert.Equal(0, created);
            Assert.Equal(1, updated);
        }

        await using (var db = new CuratarrDbContext(options))
        {
            var row = await db.SourceItems.AsNoTracking().SingleAsync(i => i.Id == "r:file.mkv");
            Assert.True(row.ManuallyMatched);
            Assert.Null(row.TmdbId);
            Assert.Equal("tvdb", row.MetadataProvider);
            Assert.Equal("34567", row.ProviderItemId);
            Assert.Equal("TVDB Title", row.Title);
            Assert.Equal("poster-tvdb.jpg", row.PosterUrl);
            Assert.Equal("tvdb overview", row.Overview);
            // TMDB-only detail columns stay null on TVDB-only rows.
            Assert.Null(row.GenreIds);
            Assert.Null(row.Rating);
            Assert.Null(row.Cast);
        }
    }

    [Fact]
    public async Task Rescan_overwrites_provider_fields_on_non_manual_rows()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = SqliteOptions(connection);

        await using (var db = new CuratarrDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.SourceRoots.Add(new SourceRoot { Id = "r", Name = "r", Path = "/media/r", MediaType = MediaKind.Movie });
            db.SourceItems.Add(new SourceItem
            {
                Id = "r:file.mkv",
                SourceRootId = "r",
                RelativePath = "file.mkv",
                MediaType = MediaKind.Movie,
                Title = "Old TMDB Title",
                TmdbId = 999,
                MetadataProvider = "tmdb",
                ProviderItemId = "999"
            });
            await db.SaveChangesAsync();
        }

        var rescan = new SourceItem
        {
            Id = "r:file.mkv",
            SourceRootId = "r",
            RelativePath = "file.mkv",
            MediaType = MediaKind.Movie,
            Title = "TVDB Title",
            Year = 2020,
            TmdbId = null,
            MetadataProvider = "tvdb",
            ProviderItemId = "34567",
            PosterUrl = "poster-tvdb.jpg",
            Overview = "tvdb overview"
        };

        await using (var db = new CuratarrDbContext(options))
        {
            await ScanMerge.ApplyAsync(db, [rescan]);
        }

        await using (var db = new CuratarrDbContext(options))
        {
            var row = await db.SourceItems.AsNoTracking().SingleAsync(i => i.Id == "r:file.mkv");
            Assert.Null(row.TmdbId); // TVDB-only rows leave TmdbId null
            Assert.Equal("tvdb", row.MetadataProvider);
            Assert.Equal("34567", row.ProviderItemId);
            Assert.Equal("TVDB Title", row.Title);
        }
    }
}
