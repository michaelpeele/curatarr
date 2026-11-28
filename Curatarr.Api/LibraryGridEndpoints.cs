using Curatarr.Engine.Data;
using Curatarr.Engine.LibraryGrid;
using Microsoft.EntityFrameworkCore;

namespace Curatarr.Api;

/// <summary>
/// Paged library grid endpoints (Sprint 5 #8). Kept separate from
/// /api/source-items -- that endpoint stays untouched as the feature-flag
/// fallback. Both are readable by any authenticated user; annotations are
/// read-only metadata, so there is no new admin/membership write gate.
/// </summary>
public static class LibraryGridEndpoints
{
    private static readonly string[] AllowedViews = ["all", "library", "unmarked", "hidden"];

    public static void MapLibraryGridEndpoints(this WebApplication app)
    {
        app.MapGet("/api/library-entries", async (
            HttpContext http,
            CuratarrDbContext db,
            string? libraryId,
            string? mediaType,
            string? q,
            string? rating,
            string? studio,
            string? network,
            string? letter,
            string? view,
            bool? unmatched,
            int? offset,
            int? limit) =>
        {
            var data = await LoadGridQueryAsync(
                http, db, libraryId, mediaType, q, rating, studio, network, letter, view, unmatched, offset, limit);
            if (data.Error is not null) return data.Error;

            var page = LibraryEntriesQuery.Build(data.Rows, data.Spec, data.Annotations);
            return Results.Ok(page);
        }).RequireAuthorization();

        // Read-only "select all" companion to /api/library-entries. It applies
        // the exact same filters (minus offset/limit) and returns one identity
        // per matching card so a single Hide/Mark action covers the whole
        // filtered set instead of only the lazy-loaded pages. Kept read-only:
        // the existing write endpoints remain the only mutation path, so
        // Admin/Owner/Curator/Viewer and two-phase hide behaviour are unchanged.
        app.MapGet("/api/library-entries/all-ids", async (
            HttpContext http,
            CuratarrDbContext db,
            string? libraryId,
            string? mediaType,
            string? q,
            string? rating,
            string? studio,
            string? network,
            string? letter,
            string? view,
            bool? unmatched) =>
        {
            var data = await LoadGridQueryAsync(
                http, db, libraryId, mediaType, q, rating, studio, network, letter, view, unmatched, null, null);
            if (data.Error is not null) return data.Error;

            return Results.Ok(BuildSelectionIds(data.Rows, data.Spec, data.Annotations));
        }).RequireAuthorization();

        app.MapGet("/api/library-facets", async (
            HttpContext http,
            CuratarrDbContext db,
            string? libraryId,
            string? mediaType,
            string? view,
            bool? unmatched) =>
        {
            if (!TryParseMediaType(mediaType, out var kind, out var mediaError)) return Results.BadRequest(new { error = mediaError });
            if (!string.IsNullOrWhiteSpace(view) && !AllowedViews.Contains(view.Trim().ToLowerInvariant()))
                return Results.BadRequest(new { error = "view must be all, library, unmarked or hidden" });

            if (!string.IsNullOrWhiteSpace(libraryId) &&
                !await db.VirtualLibraries.AnyAsync(l => l.Id == libraryId))
                return Results.NotFound();

            var query = db.SourceItems.AsNoTracking();
            if (kind is not null)
            {
                var isMovie = kind == MediaKind.Movie;
                query = query.Where(i => i.MediaType == kind.Value &&
                    (isMovie
                        ? i.SeasonNumber == null && i.EpisodeNumber == null
                        : i.SeasonNumber != null || i.EpisodeNumber != null));
            }

            // "Unmatched" = no provider produced a match: legacy rows have no
            // TmdbId, while TVDB-only matches carry MetadataProvider instead
            // and must NOT reappear in this view.
            if (unmatched == true) query = query.Where(i => (i.TmdbId == null || i.TmdbId <= 0) && i.MetadataProvider == null);

            var raw = await query.Select(i => new
            {
                i.Id, i.MediaType, i.ShowTitle, i.SeasonNumber, i.EpisodeNumber,
                i.TmdbId, i.GenreIds, i.Rating, i.ProductionCompanies, i.Networks
            }).ToListAsync();

            var rows = raw.Select(i => new GridRow
            {
                Id = i.Id,
                MediaType = i.MediaType.ToString(),
                ShowTitle = i.ShowTitle,
                SeasonNumber = i.SeasonNumber,
                EpisodeNumber = i.EpisodeNumber,
                TmdbId = i.TmdbId,
                GenreIds = i.GenreIds,
                Rating = i.Rating,
                ProductionCompanies = i.ProductionCompanies,
                Networks = i.Networks,
            }).ToList();

            var annotations = await LoadAnnotationsAsync(db, libraryId);
            return Results.Ok(LibraryFacetsQuery.Build(rows, mediaType, annotations, view, unmatched == true));
        }).RequireAuthorization();
    }

    /// <summary>
    /// Shared validation, coarse SQL prefiltering, row projection, annotation
    /// loading and <see cref="LibraryGridQuerySpec"/> construction for both
    /// /api/library-entries and /api/library-entries/all-ids. Filter semantics
    /// are identical to the original inline endpoint; only the paging fields
    /// (offset/limit) differ between the two callers.
    /// </summary>
    private static async Task<GridQueryData> LoadGridQueryAsync(
        HttpContext http,
        CuratarrDbContext db,
        string? libraryId,
        string? mediaType,
        string? q,
        string? rating,
        string? studio,
        string? network,
        string? letter,
        string? view,
        bool? unmatched,
        int? offset,
        int? limit)
    {
        if (!TryParseMediaType(mediaType, out var kind, out var mediaError))
            return new GridQueryData { Error = Results.BadRequest(new { error = mediaError }) };
        if (!string.IsNullOrWhiteSpace(view) && !AllowedViews.Contains(view.Trim().ToLowerInvariant()))
            return new GridQueryData { Error = Results.BadRequest(new { error = "view must be all, library, unmarked or hidden" }) };

        // Unknown library ids are a client error, never a 500 from the
        // annotation lookups below (research §8.6 #40).
        if (!string.IsNullOrWhiteSpace(libraryId) &&
            !await db.VirtualLibraries.AnyAsync(l => l.Id == libraryId))
            return new GridQueryData { Error = Results.NotFound() };

        var query = db.SourceItems.AsNoTracking();
        if (kind is not null)
        {
            var isMovie = kind == MediaKind.Movie;
            query = query.Where(i => i.MediaType == kind.Value &&
                (isMovie
                    ? i.SeasonNumber == null && i.EpisodeNumber == null
                    : i.SeasonNumber != null || i.EpisodeNumber != null));
        }
        // Coarse SQL prefilters; the exact delimiter-aware predicates are
        // re-applied by LibraryEntriesQuery so semantics stay identical to
        // the unit-tested pure helpers.
        if (!string.IsNullOrWhiteSpace(rating)) query = query.Where(i => i.Rating == rating);
        if (!string.IsNullOrWhiteSpace(studio)) query = query.Where(i => i.ProductionCompanies != null && i.ProductionCompanies.Contains(studio));
        if (!string.IsNullOrWhiteSpace(network)) query = query.Where(i => i.Networks != null && i.Networks.Contains(network));
        // "Unmatched" = no provider produced a match: legacy rows have no
        // TmdbId, while TVDB-only matches carry MetadataProvider instead
        // and must NOT reappear in this view.
        if (unmatched == true) query = query.Where(i => (i.TmdbId == null || i.TmdbId <= 0) && i.MetadataProvider == null);

        var genres = ParseGenres(http);
        if (genres.Count > 0)
        {
            // Coarse prefilter only: the exact delimiter-aware, OR-across-
            // repeated-genre check lives in LibraryEntriesQuery.
            query = query.Where(i => i.GenreIds != null && i.GenreIds != "");
        }

        // 18-field projection -- the same columns the old /source-items
        // call transferred for every row, but here only the page is sent.
        var raw = await query.Select(i => new
        {
            i.Id, i.MediaType, i.Title, i.Year,
            i.ShowTitle, i.SeasonNumber, i.EpisodeNumber,
            i.TmdbId, i.PosterUrl, i.Overview, i.RelativePath,
            i.GenreIds, i.Rating, i.ProductionCompanies, i.Networks,
            i.Director, i.Creators, i.Cast
        }).ToListAsync();

        var rows = raw.Select(i => new GridRow
        {
            Id = i.Id,
            MediaType = i.MediaType.ToString(),
            Title = i.Title,
            Year = i.Year,
            ShowTitle = i.ShowTitle,
            SeasonNumber = i.SeasonNumber,
            EpisodeNumber = i.EpisodeNumber,
            TmdbId = i.TmdbId,
            PosterUrl = i.PosterUrl,
            Overview = i.Overview,
            RelativePath = i.RelativePath,
            GenreIds = i.GenreIds,
            Rating = i.Rating,
            ProductionCompanies = i.ProductionCompanies,
            Networks = i.Networks,
            Director = i.Director,
            Creators = i.Creators,
            Cast = i.Cast,
        }).ToList();

        var annotations = await LoadAnnotationsAsync(db, libraryId);
        var spec = new LibraryGridQuerySpec
        {
            MediaType = mediaType,
            Q = q,
            Genres = genres,
            Rating = rating,
            Studio = studio,
            Network = network,
            Letter = letter,
            IsUnmatched = unmatched == true,
            View = view ?? "all",
            Offset = offset,
            Limit = limit,
        };

        return new GridQueryData { Rows = rows, Annotations = annotations, Spec = spec };
    }

    /// <summary>
    /// Pure "select all" projection over the whole filtered set. Reuses
    /// <see cref="LibraryEntriesQuery.Build"/> (never re-implements filters) by
    /// paging at <see cref="GridPaging.MaxLimit"/> until every matching card is
    /// seen. Show episode ids come from a full <see cref="ShowGrouping.BuildGroups"/>
    /// map so large shows are not truncated by the 200-cap on the page DTO.
    /// Deterministic (ordinal) de-duplication; <c>Total</c> is the card count.
    /// </summary>
    public static LibrarySelectionIdsDto BuildSelectionIds(
        IReadOnlyList<GridRow> rows,
        LibraryGridQuerySpec spec,
        AnnotationMap annotations)
    {
        // Full grouping map (uncapped) keyed by show group key.
        var fullGroups = ShowGrouping.BuildGroups(rows)
            .GroupBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var orderedKeys = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var itemsByKey = new Dictionary<string, LibrarySelectionItemDto>(StringComparer.Ordinal);

        var offset = 0;
        var total = 0;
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
            total = page.Total;

            foreach (var entry in page.Entries)
            {
                string key;
                string markId;
                string[] sourceItemIds;
                if (string.Equals(entry.Kind, "movie", StringComparison.Ordinal))
                {
                    var id = entry.Id ?? "";
                    key = $"movie:{id}";
                    markId = id;
                    sourceItemIds = new[] { id };
                }
                else
                {
                    var groupKey = entry.Key ?? "";
                    key = $"show:{groupKey}";
                    var group = fullGroups.TryGetValue(groupKey, out var g) ? g : null;
                    markId = group?.RepresentativeId is { Length: > 0 } rep
                        ? rep
                        : entry.RepresentativeId ?? "";
                    sourceItemIds = group is not null
                        ? group.EpisodeIds.ToArray()
                        : (entry.EpisodeIds ?? Array.Empty<string>());
                }

                if (!seen.Add(key)) continue;
                orderedKeys.Add(key);
                itemsByKey[key] = new LibrarySelectionItemDto
                {
                    Key = key,
                    MarkId = markId,
                    SourceItemIds = sourceItemIds,
                };
            }

            offset += page.Entries.Count;
            if (page.Entries.Count == 0 || offset >= total) break;
        }

        return new LibrarySelectionIdsDto
        {
            Total = total,
            Items = orderedKeys.Select(k => itemsByKey[k]).ToList(),
        };
    }

    private sealed class GridQueryData
    {
        public IResult? Error { get; init; }
        public List<GridRow> Rows { get; init; } = new();
        public AnnotationMap Annotations { get; init; } = AnnotationMap.Empty;
        public LibraryGridQuerySpec Spec { get; init; } = new();
    }

    private static bool TryParseMediaType(string? value, out MediaKind? kind, out string error)
    {
        kind = null;
        error = "";
        if (string.IsNullOrWhiteSpace(value)) return true;

        var text = value.Trim();
        if (!string.Equals(text, nameof(MediaKind.Movie), StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(text, nameof(MediaKind.Show), StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(text, nameof(MediaKind.Anime), StringComparison.OrdinalIgnoreCase))
        {
            error = "mediaType must be Movie, Show or Anime";
            return false;
        }
        kind = Enum.Parse<MediaKind>(text, ignoreCase: true);
        return true;
    }

    private static List<int> ParseGenres(HttpContext http)
    {
        var result = new List<int>();
        foreach (var value in http.Request.Query["genre"])
        {
            foreach (var part in (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (int.TryParse(part, out var id) && !result.Contains(id)) result.Add(id);
            }
        }
        return result;
    }

    private static async Task<AnnotationMap> LoadAnnotationsAsync(CuratarrDbContext db, string? libraryId)
    {
        if (string.IsNullOrWhiteSpace(libraryId)) return AnnotationMap.Empty;

        var approvals = await db.VirtualLibraryItems
            .Where(v => v.VirtualLibraryId == libraryId)
            .Select(v => new { v.SourceItemId, v.ApprovedAt })
            .ToListAsync();
        var approvedAtByItem = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        foreach (var approval in approvals)
        {
            if (!approvedAtByItem.TryGetValue(approval.SourceItemId, out var existing) || approval.ApprovedAt > existing)
                approvedAtByItem[approval.SourceItemId] = approval.ApprovedAt;
        }

        // Hides are two-phase (Bug #4). Only hides already applied by a Sync,
        // plus unhide requests still waiting for one, are hidden in the grid.
        // HiddenAt always carries the current request stamp so the eye can show
        // yellow until that Sync and green/gray afterwards.
        var lastReconciledAt = await db.VirtualLibraries
            .Where(l => l.Id == libraryId)
            .Select(l => (DateTime?)l.LastReconciledAt)
            .FirstOrDefaultAsync();
        var hiddenRows = await db.HiddenItems
            .Where(h => h.VirtualLibraryId == libraryId)
            .Select(h => new { h.SourceItemId, h.CreatedAt, h.UnhideRequestedAt })
            .ToListAsync();
        var hiddenAtByItem = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        var hiddenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in hiddenRows)
        {
            var stamp = HiddenItemState.StateStamp(row.CreatedAt, row.UnhideRequestedAt);
            if (!hiddenAtByItem.TryGetValue(row.SourceItemId, out var existing) || stamp > existing)
                hiddenAtByItem[row.SourceItemId] = stamp;
            if (HiddenItemState.IsEffectiveHidden(row.CreatedAt, row.UnhideRequestedAt, lastReconciledAt))
                hiddenIds.Add(row.SourceItemId);
        }

        return new AnnotationMap(approvedAtByItem, hiddenIds, hiddenAtByItem);
    }
}
