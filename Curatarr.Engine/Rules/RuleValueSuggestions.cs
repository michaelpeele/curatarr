using Curatarr.Engine.LibraryGrid;

namespace Curatarr.Engine.Rules;

/// <summary>
/// Value suggestions for the free-text rule fields. The rule builder debounces
/// typing and asks for real values that exist in the selected library, so the
/// suggestions always match what a rule can actually hit. Pure and row-based so
/// the matching/paging rules stay unit-testable (same shape as LibraryFacetsQuery).
/// </summary>
public static class RuleValueSuggestions
{
    public const int DefaultLimit = 20;
    private const int MaxLimit = 100;

    /// <summary>Fields that support search-as-you-type; the rest use fixed options.</summary>
    public static readonly IReadOnlyList<string> Fields = RuleFields.FreeTextFields;

    public static IReadOnlyList<string> Build(
        IEnumerable<GridRow> rows, string? field, string? query, int limit = DefaultLimit)
    {
        var normalizedField = (field ?? "").Trim().ToLowerInvariant();
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            foreach (var value in ValuesFor(row, normalizedField))
            {
                var trimmed = value.Trim();
                if (trimmed.Length > 0) values.Add(trimmed);
            }
        }

        var needle = (query ?? "").Trim();
        var capped = Math.Clamp(limit, 1, MaxLimit);
        return values
            .Where(v => needle.Length == 0 || v.Contains(needle, StringComparison.OrdinalIgnoreCase))
            .OrderBy(v => v, StringComparer.OrdinalIgnoreCase)
            .Take(capped)
            .ToList();
    }

    private static IEnumerable<string> ValuesFor(GridRow row, string field) => field switch
    {
        "cast" => GridFilters.SplitPipe(row.Cast),
        // Shows store their director as creators; both feed the same field.
        "director" => GridFilters.SplitPipe(row.Director).Concat(GridFilters.SplitPipe(row.Creators)),
        "studio" => GridFilters.SplitPipe(row.ProductionCompanies),
        "network" => GridFilters.SplitPipe(row.Networks),
        _ => [],
    };
}
