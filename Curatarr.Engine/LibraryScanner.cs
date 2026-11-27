using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Curatarr.Engine.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Curatarr.Engine;

/// <summary>
/// One item's worth of live scan progress, pushed to the UI via SignalR
/// as each title is processed. "Status" is "Found" (metadata matched),
/// "PartialMatch" (kept the item but the TMDB lookup failed), or "Skipped"
/// (no video file in the folder).
/// </summary>
public record ScanProgressEvent(string Id, string Title, string? PosterUrl, int? Year, string MediaType, int Completed, int Total, string Status);

/// <summary>
/// Walks each configured SourceRoot. Movie roots: one folder per movie
/// ("Title (Year)/Title (Year).mkv"). Show roots: "ShowName/Season NN/
/// ShowName - SxxEyy - Episode Title.mkv" -- the standard Sonarr/Plex
/// season-folder layout. Handles any number of roots, so adding a new
/// NAS expansion array later is just registering another SourceRoot.
///
/// Metadata lookups run with bounded concurrency (8 at a time). Progress
/// is logged/reported periodically so a long scan doesn't look hung.
/// Supports cooperative pause (via waitIfPaused) and stop (via the
/// CancellationToken) -- on stop, whatever items already finished are
/// kept rather than the whole scan being thrown away.
/// </summary>
public partial class LibraryScanner
{
    private readonly IMetadataProviderResolver _providerResolver;
    private readonly ILogger<LibraryScanner> _logger;
    private static readonly string[] VideoExtensions = [".mkv", ".mp4", ".avi", ".m4v"];
    private const int MaxConcurrency = 8;
    private const int LogEveryN = 50;

    public LibraryScanner(IMetadataProviderResolver providerResolver, ILogger<LibraryScanner>? logger = null)
    {
        _providerResolver = providerResolver;
        _logger = logger ?? NullLogger<LibraryScanner>.Instance;
    }

    // Kept for demo/unit callers that construct a scanner directly with one
    // provider. API DI uses the resolver constructor above.
    public LibraryScanner(IMetadataProvider metadata, ILogger<LibraryScanner>? logger = null)
        : this(new SingleMetadataProviderResolver(metadata), logger)
    {
    }

    public async Task<List<SourceItem>> ScanAsync(
        IEnumerable<SourceRoot> roots,
        Func<ScanProgressEvent, Task>? onProgress = null,
        Func<CancellationToken, Task>? waitIfPaused = null,
        CancellationToken ct = default)
    {
        var rootList = roots.ToList();
        _logger.LogInformation("Starting scan of {Count} source root(s)", rootList.Count);
        var sw = Stopwatch.StartNew();

        // Resolve once per scan: the registry-ordered, configured providers
        // are shared by every concurrent lookup in this scan.
        var providers = await _providerResolver.ResolveAsync(ct);
        _logger.LogInformation("Metadata lookup order: {Providers}",
            string.Join(" -> ", providers.Select(p => p.GetType().Name)));

        var items = new List<SourceItem>();
        foreach (var root in rootList)
        {
            if (ct.IsCancellationRequested)
            {
                _logger.LogInformation("Scan stopped before root '{Root}'", root.Name);
                break;
            }

            var rootDir = new DirectoryInfo(root.Path);
            if (!rootDir.Exists)
            {
                _logger.LogWarning("Source root '{Root}' path does not exist, skipping: {Path}", root.Name, root.Path);
                continue;
            }

            items.AddRange(root.MediaType == MediaKind.Movie
                ? await ScanMoviesAsync(root, rootDir, providers, onProgress, waitIfPaused, ct)
                : await ScanShowsAsync(root, rootDir, root.MediaType, providers, onProgress, waitIfPaused, ct));
        }

        _logger.LogInformation("Scan finished in {Elapsed}: {Count} total items", sw.Elapsed, items.Count);
        return items;
    }

    // Title candidates come from providers in registry order. First non-null
    // match wins; a failed provider does not block later providers. With a
    // single configured provider this is the previous lookup behaviour.
    // The winning provider's registry id is stamped onto the match so rows
    // can record which provider produced it.
    private async Task<MovieMetadata?> SearchMovieWithProvidersAsync(
        IReadOnlyList<IMetadataProvider> providers, string title, int? year, string folder, CancellationToken ct)
    {
        foreach (var provider in providers)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var match = await provider.SearchMovieAsync(title, year, ct);
                if (match is not null)
                {
                    return string.IsNullOrEmpty(match.Provider)
                        ? match with { Provider = provider.ProviderId }
                        : match;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Metadata lookup failed for '{Folder}' via {Provider}", folder, provider.ProviderId);
            }
        }
        return null;
    }

    private async Task<ShowMetadata?> SearchShowWithProvidersAsync(
        IReadOnlyList<IMetadataProvider> providers, string showTitle, string folder, CancellationToken ct)
    {
        foreach (var provider in providers)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var match = await provider.SearchShowAsync(showTitle, ct);
                if (match is not null)
                {
                    return string.IsNullOrEmpty(match.Provider)
                        ? match with { Provider = provider.ProviderId }
                        : match;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Metadata lookup failed for show '{Folder}' via {Provider}", folder, provider.ProviderId);
            }
        }
        return null;
    }

    // TVDB-only matches carry no TmdbId (0); the provider item id is then the
    // only stable external reference. Null Provider on legacy/fake matches
    // with a TMDB id still records as "tmdb" for consistency.
    private static (string? Provider, string? ProviderItemId) ProviderFields(MovieMetadata? meta) =>
        meta is null
            ? (null, null)
            : (meta.Provider ?? (meta.TmdbId > 0 ? "tmdb" : null),
               meta.ProviderItemId ?? (meta.TmdbId > 0 ? meta.TmdbId.ToString() : null));

    private static (string? Provider, string? ProviderItemId) ProviderFields(ShowMetadata? meta) =>
        meta is null
            ? (null, null)
            : (meta.Provider ?? (meta.TmdbId > 0 ? "tmdb" : null),
               meta.ProviderItemId ?? (meta.TmdbId > 0 ? meta.TmdbId.ToString() : null));

    public const int MaxReconcileTitles = 20;

    public sealed record ScanReconcileResult(int MatchedRows, int SkippedRows, int DistinctTitles);

    /// <summary>
    /// Reconsiders unmatched rows after a scan. Only exact normalized matches with a
    /// single plausible candidate are applied; manual matches are never changed.
    /// </summary>
    public async Task<ScanReconcileResult> ReconcileAsync(
        CuratarrDbContext db,
        IReadOnlyList<IMetadataProvider> providers,
        ILogger logger,
        CancellationToken ct = default)
    {
        foreach (var provider in providers) provider.BeginSearchRun();

        var rows = await db.SourceItems
            .Where(x => !x.ManuallyMatched && (x.TmdbId == null || x.TmdbId <= 0))
            .ToListAsync(ct);

        var groups = rows
            .Select(row => new
            {
                Row = row,
                Key = TitleNormalizer.Normalize(row.MediaType == MediaKind.Movie ? row.Title : row.ShowTitle ?? row.Title)
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.Key))
            .GroupBy(x => x.Key, StringComparer.Ordinal)
            .Take(MaxReconcileTitles)
            .ToList();

        var matchedRows = 0;
        var skippedRows = 0;

        foreach (var group in groups)
        {
            var representative = group.First();
            var year = group.Select(x => x.Row.Year).FirstOrDefault(y => y is > 0);
            var queries = TitleNormalizer.GenerateQueries(group.Key);

            var candidates = new List<TitleSearchResult>();
            var seen = new HashSet<(string MediaType, string Provider, string ProviderItemId)>();
            foreach (var provider in providers)
            {
                IReadOnlyList<TitleSearchResult> found;
                try
                {
                    found = await provider.SearchTitlesAsync(queries.Primary, year, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Reconcile search failed for '{Title}' via {Provider}", group.Key, provider.ProviderId);
                    continue;
                }

                foreach (var candidate in found)
                {
                    var providerId = candidate.Provider ?? provider.ProviderId;
                    var itemId = candidate.ProviderItemId ?? (candidate.TmdbId > 0 ? candidate.TmdbId.ToString() : providerId);
                    if (seen.Add((candidate.MediaType, providerId, itemId))) candidates.Add(candidate);
                }
            }

            var plausible = candidates
                .Where(c => c.TmdbId > 0 && c.MediaType == representative.Row.MediaType.ToString())
                .Where(c => TitleNormalizer.Normalize(c.Title) == group.Key)
                .Where(c => year is null || c.Year is null || c.Year == year)
                .GroupBy(c => c.TmdbId)
                .ToList();

            if (plausible.Count != 1)
            {
                skippedRows += group.Count();
                continue;
            }

            var winner = plausible[0].OrderBy(c => TitleNormalizer.Rank(TitleNormalizer.Normalize(c.Title), group.Key))
                .ThenBy(c => c.Provider, StringComparer.Ordinal)
                .First();
            var (providerName, providerItemId) = ProviderFields(new MovieMetadata(
                winner.TmdbId, winner.Title, winner.Year, winner.PosterUrl, winner.Overview,
                null, winner.Provider, winner.ProviderItemId));

            foreach (var entry in group)
            {
                var row = entry.Row;
                if (row.ManuallyMatched || row.TmdbId is > 0)
                {
                    skippedRows++;
                    continue;
                }

                row.TmdbId = winner.TmdbId;
                row.MetadataProvider = providerName;
                row.ProviderItemId = providerItemId;
                row.PosterUrl = winner.PosterUrl;
                row.Overview = winner.Overview;
                row.Title = winner.Title;
                row.ShowTitle = winner.Title;
                row.GenreIds = null;
                row.Rating = null;
                row.ProductionCompanies = null;
                row.Networks = null;
                row.Director = null;
                row.Creators = null;
                row.Cast = null;
                matchedRows++;
            }
        }

        if (matchedRows > 0) await db.SaveChangesAsync(ct);
        logger.LogInformation("Scan reconcile matched {Matched} row(s) across {Titles} title(s); skipped {Skipped}",
            matchedRows, groups.Count, skippedRows);
        return new ScanReconcileResult(matchedRows, skippedRows, groups.Count);
    }

    private async Task<List<SourceItem>> ScanMoviesAsync(
        SourceRoot root, DirectoryInfo rootDir, IReadOnlyList<IMetadataProvider> providers,
        Func<ScanProgressEvent, Task>? onProgress, Func<CancellationToken, Task>? waitIfPaused, CancellationToken ct)
    {
        var movieDirs = rootDir.GetDirectories();
        _logger.LogInformation(
            "Root '{Root}': found {Count} folders, looking up metadata ({Concurrency} at a time)...",
            root.Name, movieDirs.Length, MaxConcurrency);

        using var semaphore = new SemaphoreSlim(MaxConcurrency);
        var completed = 0;
        // accumulate into a thread-safe bag rather than Task.WhenAll's return
        // value, so a Stop mid-scan still keeps whatever finished so far
        var results = new ConcurrentBag<SourceItem>();

        var tasks = movieDirs.Select(async movieDir =>
        {
            await semaphore.WaitAsync(ct);
            try
            {
                if (waitIfPaused is not null) await waitIfPaused(ct);
                ct.ThrowIfCancellationRequested();

                var videoFile = FindVideoFile(movieDir);
                if (videoFile is null) return; // folder with no video yet -- still downloading, etc.

                var (title, year) = ParseTitleYear(movieDir.Name);
                var relativePath = Path.GetRelativePath(rootDir.FullName, videoFile.FullName);

                MovieMetadata? meta = null;
                var status = "Found";
                meta = await SearchMovieWithProvidersAsync(providers, title, year, movieDir.Name, ct);
                if (meta is null) status = "PartialMatch";

                var done = Interlocked.Increment(ref completed);
                if (done % LogEveryN == 0 || done == movieDirs.Length)
                    _logger.LogInformation("Root '{Root}': {Done}/{Total} scanned", root.Name, done, movieDirs.Length);

                var displayTitle = meta?.Title ?? title;
                var itemId = StableId(root.Id, relativePath);
                var displayYear = meta?.Year ?? year;
                var (matchProvider, matchProviderItemId) = ProviderFields(meta);

                if (onProgress is not null)
                    await onProgress(new ScanProgressEvent(
                        itemId, displayTitle, meta?.PosterUrl, displayYear, "Movie", done, movieDirs.Length, status));

                results.Add(new SourceItem
                {
                    Id = itemId,
                    SourceRootId = root.Id,
                    SourceRoot = root,
                    RelativePath = relativePath,
                    MediaType = MediaKind.Movie,
                    Title = displayTitle,
                    Year = displayYear,
                    TmdbId = meta?.TmdbId is > 0 ? meta.TmdbId : null,
                    MetadataProvider = matchProvider,
                    ProviderItemId = matchProviderItemId,
                    PosterUrl = meta?.PosterUrl,
                    Overview = meta?.Overview,
                    GenreIds = meta?.GenreIds != null && meta.GenreIds.Count > 0
                        ? string.Join(',', meta.GenreIds)
                        : null
                });
            }
            catch (OperationCanceledException)
            {
                // expected on Stop -- swallow here, results bag keeps whatever finished
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to scan '{Folder}' in root '{Root}' -- skipping it", movieDir.Name, root.Name);
            }
            finally
            {
                semaphore.Release();
            }
        });

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Root '{Root}': scan stopped early, keeping {Count} completed items", root.Name, results.Count);
        }

        return results.ToList();
    }

    private async Task<List<SourceItem>> ScanShowsAsync(
        SourceRoot root, DirectoryInfo rootDir, MediaKind mediaKind, IReadOnlyList<IMetadataProvider> providers,
        Func<ScanProgressEvent, Task>? onProgress, Func<CancellationToken, Task>? waitIfPaused, CancellationToken ct)
    {
        var showDirs = new List<DirectoryInfo>();
        CollectShowCandidates(rootDir, showDirs, depth: 0, maxDepth: 5);
        _logger.LogInformation("Root '{Root}': found {Count} show folders (recursive)", root.Name, showDirs.Count);

        using var semaphore = new SemaphoreSlim(MaxConcurrency);
        var completed = 0;
        var results = new ConcurrentBag<SourceItem>();

        var perShowTasks = showDirs.Select(async showDir =>
        {
            await semaphore.WaitAsync(ct);
            try
            {
                if (waitIfPaused is not null) await waitIfPaused(ct);
                ct.ThrowIfCancellationRequested();

                var (showTitle, _) = ParseTitleYear(showDir.Name);
                var showMeta = await SearchShowWithProvidersAsync(providers, showTitle, showDir.Name, ct);
                var (showProvider, showProviderItemId) = ProviderFields(showMeta);

                var episodeItems = new List<SourceItem>();
                foreach (var seasonDir in showDir.GetDirectories())
                {
                    var seasonNum = ParseSeasonNumber(seasonDir.Name);
                    if (seasonNum is null) continue;

                    foreach (var videoFile in seasonDir.GetFiles()
                                 .Where(f => VideoExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase)))
                    {
                        var episodeNum = ParseEpisodeNumber(videoFile.Name);
                        var relativePath = Path.GetRelativePath(rootDir.FullName, videoFile.FullName);
                        var itemId = StableId(root.Id, relativePath);

                        var episodeItem = new SourceItem
                        {
                            Id = itemId,
                            SourceRootId = root.Id,
                            SourceRoot = root,
                            RelativePath = relativePath,
                            MediaType = mediaKind,
                            ShowTitle = showMeta?.Title ?? showTitle,
                            SeasonNumber = seasonNum,
                            EpisodeNumber = episodeNum,
                            TmdbId = showMeta?.TmdbId is > 0 ? showMeta.TmdbId : null,
                            MetadataProvider = showProvider,
                            ProviderItemId = showProviderItemId,
                            PosterUrl = showMeta?.PosterUrl,
                            Overview = showMeta?.Overview,
                            GenreIds = showMeta?.GenreIds != null && showMeta.GenreIds.Count > 0
                                ? string.Join(',', showMeta.GenreIds)
                                : null
                        };
                        episodeItems.Add(episodeItem);
                        results.Add(episodeItem);
                    }
                }

                var done = Interlocked.Increment(ref completed);
                var showStatus = showMeta is not null ? "Found" : "PartialMatch";
                if (onProgress is not null)
                {
                    if (episodeItems.Count == 0)
                    {
                        // show folder had no recognized episodes -- still report it was looked at
                        await onProgress(new ScanProgressEvent(
                        StableId(root.Id, showDir.Name), showMeta?.Title ?? showTitle, showMeta?.PosterUrl,
                        null, mediaKind.ToString(), done, showDirs.Count, showStatus));
                    }
                    else
                    {
                        foreach (var ep in episodeItems)
                            await onProgress(new ScanProgressEvent(
                                ep.Id, ep.ShowTitle ?? showTitle, ep.PosterUrl, null, mediaKind.ToString(), done, showDirs.Count, showStatus));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // expected on Stop
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to scan/enrich show '{Folder}' in root '{Root}' -- skipping it", showDir.Name, root.Name);
            }
            finally
            {
                semaphore.Release();
            }
        });

        try
        {
            await Task.WhenAll(perShowTasks);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Root '{Root}': scan stopped early, keeping {Count} completed items", root.Name, results.Count);
        }

        return results.ToList();
    }

    private static FileInfo? FindVideoFile(DirectoryInfo dir) =>
        dir.GetFiles().FirstOrDefault(f => VideoExtensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase));

    private static (string Title, int? Year) ParseTitleYear(string folderName) =>
        TitleQueryParser.Parse(folderName);

    private static int? ParseSeasonNumber(string folderName)
    {
        var m = SeasonRegex().Match(folderName);
        if (m.Success) return int.Parse(m.Groups["num"].Value);
        return folderName.Equals("Specials", StringComparison.OrdinalIgnoreCase) ? 0 : null;
    }

    private static int? ParseEpisodeNumber(string fileName)
    {
        var m = EpisodeRegex().Match(fileName);
        return m.Success ? int.Parse(m.Groups["ep"].Value) : null;
    }

    private static string StableId(string rootId, string relativePath) => $"{rootId}:{relativePath}";

    // Descend into a directory tree until we find show dirs (dirs whose children
    // include Season-N folders). Stops at known-noise directories so letter-group
    // layouts like "/media/tvshows/M thru Z/GLOW/Season 1/..." are handled.
    private static void CollectShowCandidates(
        DirectoryInfo dir, List<DirectoryInfo> into, int depth, int maxDepth)
    {
        if (depth > maxDepth) return;
        foreach (var child in dir.GetDirectories()
                     .Where(d => !IsGarbageFolder(d))
                     .OrderBy(d => d.Name))
        {
            if (child.GetDirectories().Any(d => ParseSeasonNumber(d.Name) is not null))
                into.Add(child); // this IS a show dir
            else
                CollectShowCandidates(child, into, depth + 1, maxDepth);
        }
    }

    private static bool IsGarbageFolder(DirectoryInfo d) =>
        d.Name.StartsWith(".") ||
        d.Name.Equals("#recycle", StringComparison.OrdinalIgnoreCase) ||
        d.Name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"Season\s*(?<num>\d{1,2})", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonRegex();

    [GeneratedRegex(@"[Ss]\d{1,2}[Ee](?<ep>\d{1,3})")]
    private static partial Regex EpisodeRegex();
}
