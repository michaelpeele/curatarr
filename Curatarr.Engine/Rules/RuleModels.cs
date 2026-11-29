using Curatarr.Engine.Data;

namespace Curatarr.Engine.Rules;

/// <summary>Validation-friendly shape for a rule, independent of EF plumbing.</summary>
public sealed record RuleDraft(
    string? Field,
    string? Operator,
    string? Value,
    string? Action,
    int Priority = 0,
    bool Enabled = true,
    string? Id = null,
    string? GroupId = null,
    string? Combinator = null)
{
    public static RuleDraft From(LibraryRule rule) => new(
        rule.Field, rule.Operator, rule.Value, rule.Action, rule.Priority, rule.Enabled, rule.Id,
        rule.GroupId, rule.Combinator);
}

/// <summary>A validated rule ready for repeated evaluation over many rows.</summary>
public sealed class RuleSpec
{
    public required string Id { get; init; }
    public required RuleFieldDefinition Definition { get; init; }
    public required string Field { get; init; }
    public required string Operator { get; init; }
    public required string Action { get; init; }
    public required string Value { get; init; }
    public required IReadOnlyList<string> Values { get; init; }
    public required IReadOnlyList<int> Numbers { get; init; }
    public int Priority { get; init; }
    public bool Enabled { get; init; }

    /// <summary>Null for legacy single-clause rules; otherwise the multi-part rule id.</summary>
    public string? GroupId { get; init; }

    /// <summary>"and" or "or" -- how this clause combines with its group siblings.</summary>
    public string Combinator { get; init; } = RuleFields.CombinatorAnd;
}

/// <summary>
/// One user-facing rule: one or more clauses plus one action and priority.
/// Legacy single-clause rows become a group of one, so the grid's existing
/// later-rule-wins ordering and the manual-wins guard are unchanged.
/// </summary>
public sealed class RuleGroup
{
    public required string Id { get; init; }
    public required IReadOnlyList<RuleSpec> Clauses { get; init; }
    public required string Combinator { get; init; }
    public required string Action { get; init; }
    public int Priority { get; init; }
    public bool Enabled { get; init; }
}

/// <summary>
/// Current approval/hide state split by origin. Manual rows (written by the
/// existing /approve and /hidden-items endpoints) are never touched by rules;
/// only rule-owned rows are eligible for cleanup on a later Apply.
/// </summary>
public sealed class RuleAnnotations
{
    public static RuleAnnotations Empty { get; } = new(
        new HashSet<string>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal),
        new HashSet<string>(StringComparer.Ordinal));

    public RuleAnnotations(
        IReadOnlySet<string> manualApproved,
        IReadOnlySet<string> manualHidden,
        IReadOnlySet<string> ruleApproved,
        IReadOnlySet<string> ruleHidden)
    {
        ManualApproved = manualApproved;
        ManualHidden = manualHidden;
        RuleApproved = ruleApproved;
        RuleHidden = ruleHidden;
    }

    public IReadOnlySet<string> ManualApproved { get; }
    public IReadOnlySet<string> ManualHidden { get; }
    public IReadOnlySet<string> RuleApproved { get; }
    public IReadOnlySet<string> RuleHidden { get; }

    public bool IsManuallyDecided(string id) => ManualApproved.Contains(id) || ManualHidden.Contains(id);
}

/// <summary>The complete diff computed by one evaluation pass.</summary>
public sealed class RuleEvaluation
{
    public IReadOnlyList<string> Approve { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Hide { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Unapprove { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Unhide { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Samples { get; init; } = Array.Empty<string>();

    /// <summary>Rows the rules match, regardless of the decision already on them.</summary>
    public int Matched { get; init; }

    /// <summary>Matched rows a manual approve/hide wins over, so a rule never touches them.</summary>
    public int BlockedByManual { get; init; }

    /// <summary>Matched rows already in the rule's state (a previous Apply or manual).</summary>
    public int Settled { get; init; }

    public RulePreviewDto Preview() =>
        new(Approve.Count, Hide.Count, Matched, BlockedByManual, Settled, Samples);

    public RuleCountsDto Counts() => new(Approve.Count, Hide.Count, Unapprove.Count, Unhide.Count);
}

public sealed record RulePreviewDto(
    int ToApprove, int ToHide, int Matched, int BlockedByManual, int Settled,
    IReadOnlyList<string> Samples);

public sealed record RuleCountsDto(int Approved, int Hidden, int Unapproved, int Unhidden);

public sealed record RuleApplyDto(int Approved, int Hidden, int Unapproved, int Unhidden, string LogId)
{
    /// <summary>Total row changes; zero on an idempotent re-run.</summary>
    public int Total => Approved + Hidden + Unapproved + Unhidden;
}

/// <summary>Metadata DTO served by /api/library-fields for the rule builder.</summary>
public sealed record RuleFieldDto(
    string Value,
    string Label,
    string Kind,
    IReadOnlyList<string> Operators,
    IReadOnlyList<string> MediaTypes,
    string? Hint);
