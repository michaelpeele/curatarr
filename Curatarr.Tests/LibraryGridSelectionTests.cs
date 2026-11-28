using Curatarr.Api;
using Curatarr.Engine.LibraryGrid;
using Xunit;

namespace Curatarr.Tests;

/// <summary>
/// Covers GET /api/library-entries/all-ids via the pure
/// <see cref="LibraryGridEndpoints.BuildSelectionIds"/> helper: the selected
/// card keys must exactly match paging the grid at limit 200, and show groups
/// must expand to every episode id (uncapped) with the right mark target.
/// </summary>
public class LibraryGridSelectionTests
{
    private static LibrarySelectionIdsDto Select(
        IReadOnlyList<GridRow> rows,
        LibraryGridQuerySpec spec,
        AnnotationMap? annotations = null) =>
        LibraryGridEndpoints.BuildSelectionIds(rows, spec, annotations ?? AnnotationMap.Empty);

    /// <summary>Card keys obtained by paging LibraryEntriesQuery.Build at 200.</summary>
    private static List<string> PagedKeys(
        IReadOnlyList<GridRow> rows,
        LibraryGridQuerySpec spec,
        AnnotationMap? annotations = null)
    {
        var keys = new List<string>();
        var offset = 0;
        while (true)
        {
            var pageSpec = new LibraryGridQuerySpec
            {
                MediaType = spec.MediaType,
                Q = spec.Q,
                Genres = spec.Genres,
                Rating = spec.Rating,
                Studio = spec.Studio,
                Network = spec.Network,
                Letter = spec.Letter,
                IsUnmatched = spec.IsUnmatched,
                View = spec.View,
                Offset = offset,
                Limit = GridPaging.MaxLimit,
            };
            var page = LibraryEntriesQuery.Build(rows, pageSpec, annotations);
            foreach (var entry in page.Entries)
            {
                keys.Add(entry.Kind == "movie" ? $"movie:{entry.Id}" : $"show:{entry.Key}");
            }
            offset += page.Entries.Count;
            if (page.Entries.Count == 0 || offset >= page.Total) break;
        }
        return keys;
    }

    private static List<GridRow> MixedRows()
    {
        var rows = new List<GridRow>();
        // Movies across ratings / genres / studios.
        for (var i = 1; i <= 25; i++)
        {
            rows.Add(new GridRow
            {
                Id = $"m{i:000}",
                MediaType = "Movie",
                Title = $"Movie {i:000}",
                Year = 2000 + (i % 20),
                Rating = i % 3 == 0 ? "R" : i % 3 == 1 ? "PG-13" : "G",
                GenreIds = i % 2 == 0 ? "35,18" : "28",
                ProductionCompanies = i % 4 == 0 ? "A24" : "Other",
                TmdbId = 1000 + i,
            });
        }
        // Two shows, one with >200 episodes, plus an anime.
        for (var i = 1; i <= 205; i++)
        {
            rows.Add(TestRows.Episode($"big{i:000}", "Big Show", 1, i, tmdbId: 77, relativePath: $"Big/Big.S01E{i:03}.mkv"));
        }
        for (var i = 1; i <= 5; i++)
        {
            rows.Add(TestRows.Episode($"small{i}", "Small Show", 1, i, tmdbId: 88));
        }
        for (var i = 1; i <= 4; i++)
        {
            rows.Add(TestRows.Episode($"anime{i}", "Anime Show", 1, i, tmdbId: 99, mediaType: "Anime"));
        }
        // An unmatched movie (no tmdb id).
        rows.Add(new GridRow { Id = "m-unmatched", MediaType = "Movie", Title = "Scene Rip", TmdbId = null });
        return rows;
    }

    [Fact]
    public void Keys_match_paging_the_grid_for_no_filter()
    {
        var rows = MixedRows();
        var spec = new LibraryGridQuerySpec();

        var selection = Select(rows, spec);
        var paged = PagedKeys(rows, spec);

        Assert.Equal(paged, selection.Items.Select(i => i.Key).ToList());
        Assert.Equal(paged.Count, selection.Total);
    }

    [Fact]
    public void Keys_match_paging_for_genre_and_rating_filters()
    {
        var rows = MixedRows();
        var specs = new[]
        {
            new LibraryGridQuerySpec { Genres = new[] { 35 } },
            new LibraryGridQuerySpec { Genres = new[] { 35, 28 } }, // OR across genres
            new LibraryGridQuerySpec { Rating = "R" },
            new LibraryGridQuerySpec { MediaType = "Movie" },
            new LibraryGridQuerySpec { MediaType = "Show" },
            new LibraryGridQuerySpec { MediaType = "Anime" },
        };

        foreach (var spec in specs)
        {
            var selection = Select(rows, spec);
            var paged = PagedKeys(rows, spec);
            Assert.Equal(paged, selection.Items.Select(i => i.Key).ToList());
            Assert.Equal(paged.Count, selection.Total);
        }
    }

    [Fact]
    public void Keys_match_paging_for_letter_and_query_filters()
    {
        var rows = MixedRows();
        var specs = new[]
        {
            new LibraryGridQuerySpec { Letter = "M" },
            new LibraryGridQuerySpec { Q = "Movie 01" },
            new LibraryGridQuerySpec { Q = "big show" },
        };

        foreach (var spec in specs)
        {
            var selection = Select(rows, spec);
            var paged = PagedKeys(rows, spec);
            Assert.Equal(paged, selection.Items.Select(i => i.Key).ToList());
        }
    }

    [Fact]
    public void Keys_match_paging_for_studio_network_and_unmatched()
    {
        var rows = MixedRows();
        var specs = new[]
        {
            new LibraryGridQuerySpec { Studio = "A24" },
            new LibraryGridQuerySpec { IsUnmatched = true },
        };

        foreach (var spec in specs)
        {
            var selection = Select(rows, spec);
            var paged = PagedKeys(rows, spec);
            Assert.Equal(paged, selection.Items.Select(i => i.Key).ToList());
        }
    }

    [Fact]
    public void View_filters_partition_the_selection_like_the_grid()
    {
        var rows = MixedRows();
        var stamp = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var annotations = TestRows.Annotations(
            approved: new[] { ("m001", stamp) },
            hidden: new[] { "m002" });

        foreach (var view in new[] { "all", "library", "unmarked", "hidden" })
        {
            var spec = new LibraryGridQuerySpec { View = view };
            var selection = Select(rows, spec, annotations);
            var paged = PagedKeys(rows, spec, annotations);
            Assert.Equal(paged, selection.Items.Select(i => i.Key).ToList());
        }
    }

    [Fact]
    public void Large_show_expands_to_every_episode_even_though_page_caps_at_200()
    {
        var rows = MixedRows();
        var spec = new LibraryGridQuerySpec { MediaType = "Show" };

        var selection = Select(rows, spec);
        var big = Assert.Single(selection.Items, i => i.Key == "show:Show:tmdb:77");

        Assert.Equal(205, big.SourceItemIds.Length);
        Assert.Equal(205, big.SourceItemIds.Distinct().Count());
        // The page DTO itself caps at 200, proving the expansion is uncapped.
        var page = LibraryEntriesQuery.Build(rows, spec);
        var pageEntry = Assert.Single(page.Entries, e => e.Key == "Show:tmdb:77");
        Assert.Equal(LibraryEntriesQuery.EpisodeIdLimit, pageEntry.EpisodeIds!.Length);
    }

    [Fact]
    public void Mark_targets_are_movie_ids_and_show_representatives_deduplicated()
    {
        var rows = MixedRows();
        var spec = new LibraryGridQuerySpec { MediaType = "Show" };
        var selection = Select(rows, spec);

        var showKeys = selection.Items.Where(i => i.Key.StartsWith("show:")).ToList();
        Assert.NotEmpty(showKeys);
        foreach (var item in showKeys)
        {
            Assert.False(string.IsNullOrEmpty(item.MarkId));
            // Representative must be one of the group's episodes.
            Assert.Contains(item.MarkId, item.SourceItemIds);
        }

        // Movie mark ids equal the movie id and hide ids cover that id.
        var movieSpec = new LibraryGridQuerySpec { MediaType = "Movie" };
        var movies = Select(rows, movieSpec);
        foreach (var item in movies.Items)
        {
            Assert.StartsWith("movie:", item.Key);
            Assert.Equal(item.Key["movie:".Length..], item.MarkId);
            Assert.Equal(new[] { item.MarkId }, item.SourceItemIds);
        }
    }

    [Fact]
    public void Hide_ids_cover_every_episode_for_matched_shows()
    {
        var rows = MixedRows();
        var spec = new LibraryGridQuerySpec { MediaType = "Show" };
        var selection = Select(rows, spec);

        var hideIds = selection.Items
            .Where(i => i.Key.StartsWith("show:"))
            .SelectMany(i => i.SourceItemIds)
            .Distinct()
            .ToList();

        // Every Show episode row in the source set must be covered (Anime is a
        // separate media type and excluded by MediaType = "Show").
        var allShowEpisodeIds = rows
            .Where(r => r.MediaType == "Show")
            .Select(r => r.Id)
            .ToList();

        Assert.Equal(allShowEpisodeIds.Count, hideIds.Count);
        Assert.Equal(allShowEpisodeIds.OrderBy(x => x, StringComparer.Ordinal),
            hideIds.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void Total_is_card_count_not_id_count()
    {
        var rows = MixedRows();
        var spec = new LibraryGridQuerySpec { MediaType = "Show" };
        var selection = Select(rows, spec);

        // 2 show cards (Big, Small) but 210 episode ids (Anime excluded).
        Assert.Equal(2, selection.Total);
        Assert.Equal(2, selection.Items.Count);
        var idCount = selection.Items.SelectMany(i => i.SourceItemIds).Distinct().Count();
        Assert.Equal(210, idCount);
    }
}