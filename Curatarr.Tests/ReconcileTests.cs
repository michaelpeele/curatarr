using Curatarr.Api;
using Curatarr.Engine;
using Curatarr.Engine.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Curatarr.Tests;

public sealed class ReconcileTests
{
    private static DbContextOptions<CuratarrDbContext> SqliteOptions(SqliteConnection connection) =>
        new DbContextOptionsBuilder<CuratarrDbContext>()
            .UseSqlite(connection)
            .Options;

    private sealed class FakeProvider : IMetadataProvider
    {
        public FakeProvider(
            IReadOnlyList<TitleSearchResult>? searchResults = null,
            CatalogDetails? catalog = null)
        {
            SearchResults = searchResults ?? [];
            Catalog = catalog;
        }

        public string ProviderId => "tmdb";
        public IReadOnlyList<TitleSearchResult> SearchResults { get; }
        public CatalogDetails? Catalog { get; }
        public int BeginCalls { get; private set; }
        public List<string> Queries { get; } = [];

        public void BeginSearchRun() => BeginCalls++;

        public Task<MovieMetadata?> SearchMovieAsync(string title, int? year, CancellationToken ct = default) =>
            Task.FromResult<MovieMetadata?>(null);

        public Task<ShowMetadata?> SearchShowAsync(string title, CancellationToken ct = default) =>
            Task.FromResult<ShowMetadata?>(null);

        public Task<IReadOnlyList<TitleSearchResult>> SearchTitlesAsync(string query, int? year, CancellationToken ct = default)
        {
            Queries.Add(query);
            return Task.FromResult(SearchResults);
        }

        public Task<TitleDetails?> GetMovieDetailsAsync(int tmdbId, CancellationToken ct = default) =>
            Task.FromResult<TitleDetails?>(null);

        public Task<TitleDetails?> GetShowDetailsAsync(int tmdbId, CancellationToken ct = default) =>
            Task.FromResult<TitleDetails?>(null);

        public Task<CatalogDetails?> GetCatalogDetailsAsync(int tmdbId, MediaKind mediaType, CancellationToken ct = default) =>
            Task.FromResult(Catalog);
    }

    private static async Task<CuratarrDbContext> OpenDbAsync(SqliteConnection connection)
    {
        await connection.OpenAsync();
        var db = new CuratarrDbContext(SqliteOptions(connection));
        await db.Database.EnsureCreatedAsync();
        db.SourceRoots.Add(new SourceRoot { Id = "root", Name = "root", Path = "/tmp/root", MediaType = MediaKind.Show });
        await db.SaveChangesAsync();
        return db;
    }

    private static SourceItem Show(string id, string title, bool manual = false) => new()
    {
        Id = id,
        SourceRootId = "root",
        RelativePath = $"{title}/{id}.mkv",
        MediaType = MediaKind.Show,
        ShowTitle = title,
        SeasonNumber = 1,
        EpisodeNumber = 1,
        ManuallyMatched = manual,
    };

    [Fact]
    public async Task Reconcile_auto_matches_high_confidence_and_protects_manual_rows()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var db = await OpenDbAsync(connection);
        var high = Show("high", "Hunted (US)");
        var manual = Show("manual", "Hunted (US)", manual: true);
        db.SourceItems.AddRange(high, manual);
        await db.SaveChangesAsync();

        var provider = new FakeProvider([
            new TitleSearchResult("Show", 69828, "Hunted", null, "poster.jpg", "overview", "tmdb", "69828"),
        ]);
        var scanner = new LibraryScanner(provider, NullLogger<LibraryScanner>.Instance);

        var result = await scanner.ReconcileAsync(db, [provider], NullLogger.Instance);

        Assert.Equal(1, result.MatchedRows);
        Assert.Equal(1, result.DistinctTitles);
        Assert.Equal(1, provider.BeginCalls);
        Assert.Equal(["hunted"], provider.Queries);

        await db.Entry(high).ReloadAsync();
        await db.Entry(manual).ReloadAsync();
        Assert.Equal(69828, high.TmdbId);
        Assert.Equal("Hunted", high.ShowTitle);
        Assert.Equal("poster.jpg", high.PosterUrl);
        Assert.Equal("overview", high.Overview);
        Assert.False(high.ManuallyMatched);
        Assert.Null(manual.TmdbId);
        Assert.Equal("Hunted (US)", manual.ShowTitle);
        Assert.True(manual.ManuallyMatched);
    }

    [Fact]
    public async Task Reconcile_leaves_low_confidence_candidates_unmatched()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var db = await OpenDbAsync(connection);
        var row = Show("low", "Hunted (US)");
        db.SourceItems.Add(row);
        await db.SaveChangesAsync();

        var provider = new FakeProvider([
            new TitleSearchResult("Show", 1, "Hunters", null, null, null, "tmdb", "1"),
        ]);
        var scanner = new LibraryScanner(provider, NullLogger<LibraryScanner>.Instance);

        var result = await scanner.ReconcileAsync(db, [provider], NullLogger.Instance);

        Assert.Equal(0, result.MatchedRows);
        await db.Entry(row).ReloadAsync();
        Assert.Null(row.TmdbId);
    }

    [Fact]
    public async Task Details_backfill_fills_missing_fields_and_skips_manual_rows()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await using var db = await OpenDbAsync(connection);
        var row = Show("auto", "Hunted");
        row.TmdbId = 69828;
        var manual = Show("manual", "Hunted", manual: true);
        manual.TmdbId = 69828;
        db.SourceItems.AddRange(row, manual);
        await db.SaveChangesAsync();

        var provider = new FakeProvider(catalog: new CatalogDetails(
            [1, 2],
            "TV-MA",
            [],
            ["CBS"],
            null,
            ["Creator"],
            ["Actor"],
            "{}",
            "tmdb"));

        var result = await DetailsBackfill.RunBatchAsync(db, provider, NullLogger.Instance, 50);

        Assert.Equal(1, result.Processed);
        Assert.Equal(1, result.Updated);
        Assert.Equal(0, result.Failed);
        await db.Entry(row).ReloadAsync();
        await db.Entry(manual).ReloadAsync();
        Assert.Equal("1,2", row.GenreIds);
        Assert.Equal("TV-MA", row.Rating);
        Assert.Equal("CBS", row.Networks);
        Assert.Equal("Creator", row.Creators);
        Assert.Equal("Actor", row.Cast);
        Assert.Null(manual.Rating);
        Assert.Null(manual.Cast);
    }
}
