using System.Security.Claims;
using Curatarr.Engine.Data;
using Curatarr.Engine.LibraryGrid;
using Curatarr.Engine.Rules;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Curatarr.Api;

/// <summary>
/// Sprint 6 #1 — per-library automatic approve/hide rules. Gating mirrors the
/// existing approve / hidden-items endpoints exactly: Admin bypasses, Owner
/// and Curator need membership on THAT library, Viewer is rejected. Evaluating
/// (preview) and applying never reconcile symlinks or call Plex; Sync still
/// materializes the actual library changes.
///
/// <para>
/// A rule is one or more clauses sharing a GroupId (RuleEvaluator.Group); a
/// clause row keeps the flat field/operator/value shape, so single-clause
/// rules and every pre-existing row keep working unchanged.
/// </para>
/// </summary>
public static class LibraryRuleEndpoints
{
    public static void MapLibraryRuleEndpoints(this WebApplication app)
    {
        // Shared registry: the frontend builds its rule builder from this, so
        // new grid filters automatically become rule fields.
        app.MapGet("/api/library-fields", () => Results.Ok(RuleFields.All.Select(f =>
            new RuleFieldDto(f.Value, f.Label, f.Kind, f.Operators, f.MediaTypes, f.Hint))))
            .RequireAuthorization();

        app.MapGet("/api/virtual-libraries/{libraryId}/rules", async (
            string libraryId, ClaimsPrincipal principal, UserManager<ApplicationUser> userManager,
            CuratarrDbContext db) =>
        {
            var denied = await AuthorizeAsync(libraryId, principal, userManager, db);
            if (denied is not null) return denied;

            var rules = await db.LibraryRules
                .Where(r => r.VirtualLibraryId == libraryId)
                .OrderBy(r => r.Priority).ThenBy(r => r.Id)
                .Select(r => new LibraryRuleDto(r.Id, r.Field, r.Operator, r.Value, r.Action,
                    r.Priority, r.Enabled, r.GroupId, r.Combinator, r.CreatedAt, r.UpdatedAt))
                .ToListAsync();
            return Results.Ok(rules);
        }).RequireAuthorization();

        // Search-as-you-type values for the free-text fields (cast, director,
        // studio, network). Scoped to this library's media type so the builder
        // only offers names a rule can actually match.
        app.MapGet("/api/virtual-libraries/{libraryId}/rule-values", async (
            string libraryId, string? field, string? q, int? limit, ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager, CuratarrDbContext db) =>
        {
            var denied = await AuthorizeAsync(libraryId, principal, userManager, db);
            if (denied is not null) return denied;

            var normalized = (field ?? "").Trim().ToLowerInvariant();
            if (!RuleValueSuggestions.Fields.Contains(normalized))
                return Results.BadRequest(new
                {
                    error = $"Field '{field}' does not support value search. " +
                            $"Valid fields: {string.Join(", ", RuleValueSuggestions.Fields)}",
                });

            var mediaType = await db.VirtualLibraries.AsNoTracking()
                .Where(l => l.Id == libraryId)
                .Select(l => l.MediaType)
                .FirstAsync();

            var rows = await db.SourceItems.AsNoTracking()
                .Where(i => i.MediaType == mediaType)
                .Select(i => new GridRow
                {
                    Id = i.Id,
                    MediaType = i.MediaType.ToString(),
                    Cast = i.Cast,
                    Director = i.Director,
                    Creators = i.Creators,
                    ProductionCompanies = i.ProductionCompanies,
                    Networks = i.Networks,
                })
                .ToListAsync();

            return Results.Ok(RuleValueSuggestions.Build(
                rows, normalized, q, limit ?? RuleValueSuggestions.DefaultLimit));
        }).RequireAuthorization();

        // Create one clause (legacy shape) or a whole multi-part rule: every
        // clause in a request shares a fresh GroupId and the same action,
        // priority, enabled flag and combinator.
        app.MapPost("/api/virtual-libraries/{libraryId}/rules", async (
            string libraryId, [Microsoft.AspNetCore.Mvc.FromBody] LibraryRuleRequest req,
            ClaimsPrincipal principal, UserManager<ApplicationUser> userManager, CuratarrDbContext db) =>
        {
            var denied = await AuthorizeAsync(libraryId, principal, userManager, db);
            if (denied is not null) return denied;

            var clauses = req.Clauses is { Length: > 0 }
                ? req.Clauses
                : [new RuleClauseRequest(req.Field ?? "", req.Operator ?? "", req.Value ?? "")];

            var combinator = (req.Combinator ?? RuleFields.CombinatorAnd).Trim().ToLowerInvariant();
            if (!RuleFields.IsValidCombinator(combinator))
                return Results.BadRequest(new
                {
                    error = $"Unknown combinator '{req.Combinator}'. " +
                            $"Valid combinators: {string.Join(", ", RuleFields.Combinators)}",
                });

            var drafts = clauses
                .Select(c => new RuleDraft(c.Field, c.Operator, c.Value, req.Action,
                    req.Priority, req.Enabled, GroupId: null, Combinator: combinator))
                .ToList();
            foreach (var draft in drafts)
            {
                var error = RuleEvaluator.Validate(draft);
                if (error is not null) return Results.BadRequest(new { error });
            }

            var now = DateTime.UtcNow;
            var groupId = Guid.NewGuid().ToString();
            var created = drafts.Select(draft => new LibraryRule
            {
                Id = Guid.NewGuid().ToString(),
                VirtualLibraryId = libraryId,
                Field = draft.Field!.Trim().ToLowerInvariant(),
                Operator = draft.Operator!.Trim().ToLowerInvariant(),
                Value = draft.Value!.Trim(),
                Action = draft.Action!.Trim().ToLowerInvariant(),
                Priority = draft.Priority,
                Enabled = draft.Enabled,
                GroupId = groupId,
                Combinator = combinator,
                CreatedAt = now,
                UpdatedAt = now,
            }).ToList();

            db.LibraryRules.AddRange(created);
            await db.SaveChangesAsync();
            return Results.Ok(created.Select(ToDto));
        }).RequireAuthorization();

        // Group settings: enable/disable, reorder, or change the action for a
        // whole rule at once. A single-clause row may be addressed by id.
        app.MapPut("/api/virtual-libraries/{libraryId}/rules", async (
            string libraryId, [Microsoft.AspNetCore.Mvc.FromBody] LibraryRuleSettingsRequest req,
            ClaimsPrincipal principal, UserManager<ApplicationUser> userManager, CuratarrDbContext db) =>
        {
            var denied = await AuthorizeAsync(libraryId, principal, userManager, db);
            if (denied is not null) return denied;

            if (req.Action is not null && !RuleFields.IsValidAction(req.Action))
                return Results.BadRequest(new
                {
                    error = $"Unknown action '{req.Action}'. Valid actions: {string.Join(", ", RuleFields.Actions)}",
                });

            var query = db.LibraryRules.Where(r => r.VirtualLibraryId == libraryId);
            if (!string.IsNullOrWhiteSpace(req.GroupId))
                query = query.Where(r => r.GroupId == req.GroupId);
            else if (!string.IsNullOrWhiteSpace(req.Id))
                query = query.Where(r => r.Id == req.Id);
            else
                return Results.BadRequest(new { error = "Provide either groupId or id" });

            var rows = await query.ToListAsync();
            if (rows.Count == 0) return Results.NotFound();

            var now = DateTime.UtcNow;
            foreach (var row in rows)
            {
                if (req.Enabled.HasValue) row.Enabled = req.Enabled.Value;
                if (req.Priority.HasValue) row.Priority = req.Priority.Value;
                if (req.Action is not null) row.Action = req.Action.Trim().ToLowerInvariant();
                row.UpdatedAt = now;
            }
            await db.SaveChangesAsync();
            return Results.Ok(rows.Select(ToDto));
        }).RequireAuthorization();

        app.MapDelete("/api/virtual-libraries/{libraryId}/rules", async (
            string libraryId, [Microsoft.AspNetCore.Mvc.FromBody] DeleteLibraryRuleRequest req,
            ClaimsPrincipal principal, UserManager<ApplicationUser> userManager, CuratarrDbContext db) =>
        {
            var denied = await AuthorizeAsync(libraryId, principal, userManager, db);
            if (denied is not null) return denied;

            var query = db.LibraryRules.Where(r => r.VirtualLibraryId == libraryId);
            if (!string.IsNullOrWhiteSpace(req.GroupId))
                query = query.Where(r => r.GroupId == req.GroupId);
            else if (!string.IsNullOrWhiteSpace(req.Id))
                query = query.Where(r => r.Id == req.Id);
            else
                return Results.BadRequest(new { error = "Provide either groupId or id" });

            var rows = await query.ToListAsync();
            if (rows.Count == 0) return Results.NotFound();

            db.LibraryRules.RemoveRange(rows);
            await db.SaveChangesAsync();
            return Results.Ok(new { removed = rows.Count });
        }).RequireAuthorization();

        // Dry run: identical evaluation path to Apply, but no writes and no audit row.
        // A body with Clauses previews an unsaved draft (the builder's Preview
        // button); otherwise the library's saved rules are previewed.
        app.MapPost("/api/virtual-libraries/{libraryId}/rules/preview", async (
            string libraryId, [Microsoft.AspNetCore.Mvc.FromBody] LibraryRuleRunRequest req, ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager, CuratarrDbContext db) =>
        {
            var denied = await AuthorizeAsync(libraryId, principal, userManager, db);
            if (denied is not null) return denied;

            try
            {
                if (req?.Clauses is { Length: > 0 })
                {
                    var drafts = req.Clauses
                        .Select(c => new RuleDraft(c.Field, c.Operator, c.Value, req.Action,
                            Priority: 0, Enabled: true, GroupId: null, Combinator: req.Combinator))
                        .ToList();
                    return Results.Ok(await RuleApplication.PreviewDraftAsync(
                        db, libraryId, drafts, req.Combinator));
                }

                return Results.Ok(await RuleApplication.PreviewAsync(db, libraryId, req?.RuleIds));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).RequireAuthorization();

        // Apply: writes VirtualLibraryItem / HiddenItem rows plus one audit row.
        // Deliberately no reconcile / Plex call here (the user still presses Sync).
        app.MapPost("/api/virtual-libraries/{libraryId}/rules/apply", async (
            string libraryId, [Microsoft.AspNetCore.Mvc.FromBody] LibraryRuleRunRequest req, ClaimsPrincipal principal,
            UserManager<ApplicationUser> userManager, CuratarrDbContext db) =>
        {
            var denied = await AuthorizeAsync(libraryId, principal, userManager, db);
            if (denied is not null) return denied;

            try
            {
                return Results.Ok(await RuleApplication.ApplyAsync(db, libraryId, req?.RuleIds));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).RequireAuthorization();
    }

    private static async Task<IResult?> AuthorizeAsync(
        string libraryId, ClaimsPrincipal principal,
        UserManager<ApplicationUser> userManager, CuratarrDbContext db)
    {
        var user = await userManager.GetUserAsync(principal);
        if (user is null) return Results.Unauthorized();

        if (!principal.IsInRole("Admin"))
        {
            var membership = await db.VirtualLibraryMemberships
                .FirstOrDefaultAsync(m => m.VirtualLibraryId == libraryId && m.UserId == user.Id);
            if (membership is null || membership.Role == MembershipRole.Viewer)
                return Results.Forbid();
        }

        if (!await db.VirtualLibraries.AnyAsync(l => l.Id == libraryId))
            return Results.NotFound();

        return null;
    }

    private static LibraryRuleDto ToDto(LibraryRule rule) => new(
        rule.Id, rule.Field, rule.Operator, rule.Value, rule.Action,
        rule.Priority, rule.Enabled, rule.GroupId, rule.Combinator, rule.CreatedAt, rule.UpdatedAt);
}

public sealed record RuleClauseRequest(string Field, string Operator, string Value);

/// <summary>
/// One clause (Field/Operator/Value) or a whole rule (Clauses + Combinator).
/// Both shapes land in the same table; a group is a shared GroupId.
/// </summary>
public sealed record LibraryRuleRequest(
    string? Field = null, string? Operator = null, string? Value = null, string? Action = null,
    int Priority = 0, bool Enabled = true, string? Id = null,
    RuleClauseRequest[]? Clauses = null, string? Combinator = null);

/// <summary>Group-level edits: enable, reorder, or change the action.</summary>
public sealed record LibraryRuleSettingsRequest(
    string? Id = null, string? GroupId = null, bool? Enabled = null,
    int? Priority = null, string? Action = null);

public sealed record DeleteLibraryRuleRequest(string? Id = null, string? GroupId = null);

/// <summary>
/// Optional RuleIds narrow a saved-rule run; Clauses preview an unsaved draft.
/// </summary>
public sealed record LibraryRuleRunRequest(
    string[]? RuleIds = null, RuleClauseRequest[]? Clauses = null,
    string? Combinator = null, string? Action = "approve");

public sealed record LibraryRuleDto(
    string Id, string Field, string Operator, string Value, string Action,
    int Priority, bool Enabled, string? GroupId, string Combinator,
    DateTime CreatedAt, DateTime UpdatedAt);
