using Curatarr.Engine.Data;
using Curatarr.Engine.LibraryGrid;
using Microsoft.EntityFrameworkCore;

namespace Curatarr.Engine.Rules;

/// <summary>
/// DbContext-backed preview/apply for Sprint 6 #1. Preview is read-only;
/// Apply writes the same VirtualLibraryItem / HiddenItem rows the manual
/// endpoints use and appends one LibraryRuleRun audit row. Neither one
/// reconciles symlinks nor talks to Plex -- Sync remains a separate step.
/// </summary>
public static class RuleApplication
{
    public static async Task<RulePreviewDto> PreviewAsync(
        CuratarrDbContext db, string libraryId, IReadOnlyList<string>? ruleIds = null)
    {
        var (library, rows, annotations) = await LoadContextAsync(db, libraryId);
        var specs = await LoadRulesAsync(db, libraryId, ruleIds);
        return RuleEvaluator.Evaluate(rows, specs, library.MediaType.ToString(), annotations).Preview();
    }

    /// <summary>
    /// Dry-run of a rule that has not been saved yet (the rule builder's
    /// Preview button). Saved rules are deliberately ignored so the result is
    /// exactly the draft the user is looking at.
    /// </summary>
    public static async Task<RulePreviewDto> PreviewDraftAsync(
        CuratarrDbContext db, string libraryId, IReadOnlyList<RuleDraft> drafts, string? combinator)
    {
        var (library, rows, annotations) = await LoadContextAsync(db, libraryId);

        var specs = new List<RuleSpec>();
        foreach (var draft in drafts)
        {
            if (!RuleEvaluator.TryPrepare(draft, out var spec, out var error))
                throw new ArgumentException(error);
            specs.Add(spec!);
        }

        // Ad-hoc clauses behave like one multi-part rule: same GroupId, same
        // action/priority, combined by the builder's AND/OR choice.
        var groupId = "draft";
        var prepared = specs.Select(spec => new RuleSpec
        {
            Id = spec.Id,
            Definition = spec.Definition,
            Field = spec.Field,
            Operator = spec.Operator,
            Action = spec.Action,
            Value = spec.Value,
            Values = spec.Values,
            Numbers = spec.Numbers,
            Priority = 0,
            Enabled = true,
            GroupId = groupId,
            Combinator = string.IsNullOrWhiteSpace(combinator) ? RuleFields.CombinatorAnd : combinator.Trim().ToLowerInvariant(),
        }).ToList();

        return RuleEvaluator.Evaluate(rows, prepared, library.MediaType.ToString(), annotations).Preview();
    }

    public static async Task<RuleApplyDto> ApplyAsync(
        CuratarrDbContext db, string libraryId, IReadOnlyList<string>? ruleIds = null)
    {
        var (library, rows, annotations) = await LoadContextAsync(db, libraryId);
        var specs = await LoadRulesAsync(db, libraryId, ruleIds);
        var evaluation = RuleEvaluator.Evaluate(rows, specs, library.MediaType.ToString(), annotations);
        return await PersistAsync(db, libraryId, specs, evaluation);
    }

    /// <summary>
    /// Applies every library's enabled rules. Called after a scan so newly
    /// discovered items are covered without a second manual Apply; existing
    /// items are unaffected because the evaluation is idempotent (a title
    /// already in the rule's state is counted as settled, not rewritten).
    /// </summary>
    public static async Task<RuleSweepResult> ApplyAllEnabledAsync(
        CuratarrDbContext db, Action<string, Exception>? onError = null)
    {
        var libraryIds = await db.LibraryRules
            .Where(r => r.Enabled)
            .Select(r => r.VirtualLibraryId)
            .Distinct()
            .ToListAsync();

        var applied = 0;
        var failed = 0;
        foreach (var libraryId in libraryIds)
        {
            try
            {
                var (library, rows, annotations) = await LoadContextAsync(db, libraryId);
                var specs = await LoadRulesAsync(db, libraryId, null);
                if (specs.Count == 0) continue;

                var evaluation = RuleEvaluator.Evaluate(rows, specs, library.MediaType.ToString(), annotations);
                var counts = evaluation.Counts();
                // Keep the audit trail meaningful: no row, no work.
                if (counts.Approved + counts.Hidden + counts.Unapproved + counts.Unhidden == 0) continue;

                await PersistAsync(db, libraryId, specs, evaluation);
                applied++;
            }
            catch (Exception ex)
            {
                failed++;
                onError?.Invoke(libraryId, ex);
            }
        }

        return new RuleSweepResult(libraryIds.Count, applied, failed);
    }

    private static async Task<RuleApplyDto> PersistAsync(
        CuratarrDbContext db, string libraryId, IReadOnlyList<RuleSpec> specs, RuleEvaluation evaluation)
    {
        var counts = evaluation.Counts();

        foreach (var id in evaluation.Approve)
            db.VirtualLibraryItems.Add(new VirtualLibraryItem
            {
                Id = Guid.NewGuid().ToString(),
                VirtualLibraryId = libraryId,
                SourceItemId = id,
                SetByRule = true,
            });

        foreach (var id in evaluation.Hide)
            db.HiddenItems.Add(new HiddenItem
            {
                Id = Guid.NewGuid().ToString(),
                VirtualLibraryId = libraryId,
                SourceItemId = id,
                SetByRule = true,
            });

        if (evaluation.Unapprove.Count > 0)
        {
            var ids = evaluation.Unapprove.ToList();
            var toRemove = await db.VirtualLibraryItems
                .Where(v => v.VirtualLibraryId == libraryId && v.SetByRule && ids.Contains(v.SourceItemId))
                .ToListAsync();
            db.VirtualLibraryItems.RemoveRange(toRemove);
        }

        if (evaluation.Unhide.Count > 0)
        {
            var ids = evaluation.Unhide.ToList();
            var toRemove = await db.HiddenItems
                .Where(h => h.VirtualLibraryId == libraryId && h.SetByRule && ids.Contains(h.SourceItemId))
                .ToListAsync();
            db.HiddenItems.RemoveRange(toRemove);
        }

        var log = new LibraryRuleRun
        {
            Id = Guid.NewGuid().ToString(),
            VirtualLibraryId = libraryId,
            RanAt = DateTime.UtcNow,
            // One audit count per user-facing rule, not per clause row.
            RuleCount = RuleEvaluator.Group(specs).Count,
            Approved = counts.Approved,
            Hidden = counts.Hidden,
            Unapproved = counts.Unapproved,
            Unhidden = counts.Unhidden,
        };
        db.LibraryRuleRuns.Add(log);
        await db.SaveChangesAsync();

        return new RuleApplyDto(counts.Approved, counts.Hidden, counts.Unapproved, counts.Unhidden, log.Id);
    }

    private static async Task<IReadOnlyList<RuleSpec>> LoadRulesAsync(
        CuratarrDbContext db, string libraryId, IReadOnlyList<string>? ruleIds)
    {
        var query = db.LibraryRules.Where(r => r.VirtualLibraryId == libraryId && r.Enabled);
        if (ruleIds is not null && ruleIds.Count > 0)
        {
            var ids = ruleIds.ToList();
            query = query.Where(r => ids.Contains(r.Id));
        }
        return RuleEvaluator.Prepare(await query.ToListAsync());
    }

    private static async Task<(VirtualLibrary Library,
        IReadOnlyList<GridRow> Rows, RuleAnnotations Annotations)> LoadContextAsync(
        CuratarrDbContext db, string libraryId)
    {
        var library = await db.VirtualLibraries.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == libraryId)
            ?? throw new KeyNotFoundException($"Library '{libraryId}' does not exist.");

        // Same 18-field projection and media-type semantics as the grid, so a
        // preview matches what /api/library-entries shows for the same filter.
        var raw = await db.SourceItems.AsNoTracking().Select(i => new
        {
            i.Id, i.MediaType, i.Title, i.Year, i.ShowTitle, i.SeasonNumber, i.EpisodeNumber,
            i.GenreIds, i.Rating, i.ProductionCompanies, i.Networks, i.Director, i.Creators, i.Cast,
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
            GenreIds = i.GenreIds,
            Rating = i.Rating,
            ProductionCompanies = i.ProductionCompanies,
            Networks = i.Networks,
            Director = i.Director,
            Creators = i.Creators,
            Cast = i.Cast,
        }).ToList();

        var approvals = await db.VirtualLibraryItems
            .Where(v => v.VirtualLibraryId == libraryId)
            .Select(v => new { v.SourceItemId, v.SetByRule })
            .ToListAsync();
        var hides = await db.HiddenItems
            .Where(h => h.VirtualLibraryId == libraryId)
            .Select(h => new { h.SourceItemId, h.SetByRule })
            .ToListAsync();

        var annotations = new RuleAnnotations(
            approvals.Where(a => !a.SetByRule).Select(a => a.SourceItemId).ToHashSet(StringComparer.Ordinal),
            hides.Where(h => !h.SetByRule).Select(h => h.SourceItemId).ToHashSet(StringComparer.Ordinal),
            approvals.Where(a => a.SetByRule).Select(a => a.SourceItemId).ToHashSet(StringComparer.Ordinal),
            hides.Where(h => h.SetByRule).Select(h => h.SourceItemId).ToHashSet(StringComparer.Ordinal));

        return (library, rows, annotations);
    }
}

/// <summary>Outcome of a post-scan rule sweep, for logging.</summary>
public sealed record RuleSweepResult(int Libraries, int Applied, int Failed);
