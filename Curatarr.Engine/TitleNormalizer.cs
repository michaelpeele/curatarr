using System.Text.RegularExpressions;

namespace Curatarr.Engine;

public static class TitleNormalizer
{
    private static readonly string[] StopWords =
    [
        "a", "an", "and", "the", "of", "for", "with", "us", "uk", "au", "ca", "series", "copy"
    ];

    private static readonly Regex PathPrefixRegex = new(@"^.*[\\/]", RegexOptions.Compiled);
    private static readonly Regex VideoFileRegex = new(@"\.(?:mkv|mp4|avi|m4v|mov|wmv|flv|webm)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex StandaloneYearRegex = new(@"\b(?:18[8-9]\d|19\d{2}|20[0-9]{2})\b", RegexOptions.Compiled);
    private static readonly Regex WarningPrefixRegex = new(
        @"^(?:(?:⚠️|⚠|⚠︎|❗|❌|\*+)\s*|(?:warning|caution|candidate\s+for\s+deletion|do\s+not\s+delete|delete\s+me|junk|scratch|temp|new\s+folder)\s*[:\-]?\s*)+",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex RegionalSuffixRegex = new(
        @"\s*[\[(]\s*(?:US|UK|AU|CA)\s*[\])]\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SeriesCopySuffixRegex = new(
        @"\s*(?:-\s*)?series\s+copy\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ReleaseSuffixRegex = new(
        @"-\s*[A-Z0-9]{3,}\s*$",
        RegexOptions.Compiled);
    private static readonly Regex DashesRegex = new(@"[\-–—:]+", RegexOptions.Compiled);
    private static readonly Regex PunctuationRegex = new(@"[^a-z0-9&\-\s]+", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex SpacedDashRegex = new(@"\s+[-–—]\s+", RegexOptions.Compiled);

    public static string Normalize(string? input)
    {
        return Clean(input);
    }

    public static TitleQuerySet GenerateQueries(string? input)
    {
        var cleaned = CleanPreservingDashes(input);
        var primary = Clean(cleaned);
        var variants = new List<string>();
        var fallbacks = new List<string>();

        var spacedParts = SpacedDashRegex.Split(cleaned ?? "")
            .Select(Clean)
            .Where(part => part.Length > 0)
            .ToList();
        if (spacedParts.Count > 1)
        {
            var leadingTokens = Tokens(spacedParts[0]);
            foreach (var part in spacedParts.Skip(1))
            {
                var partTokens = Tokens(part);
                if (leadingTokens.Count > 0 &&
                    (partTokens.Count > leadingTokens.Count * 2 ||
                     (leadingTokens.Count <= 2 && partTokens.Count >= 3)))
                {
                    primary = Clean(spacedParts[0]);
                }
            }

            var full = Clean(string.Join(' ', spacedParts));
            if (!string.Equals(full, primary, StringComparison.OrdinalIgnoreCase))
            {
                variants.Add(full);
            }
        }

        variants.Add(primary);

        if (WarningPrefixRegex.IsMatch(StripPath(input ?? string.Empty).TrimStart()))
        {
            variants.Add($"the {primary}");
        }

        if (primary.Contains(" and ", StringComparison.OrdinalIgnoreCase))
        {
            variants.Add(Clean(new Regex(@"\band\b", RegexOptions.IgnoreCase).Replace(primary, "&")));
        }
        else if (primary.Contains('&'))
        {
            variants.Add(Clean(Regex.Replace(primary, @"&", "and")));
        }

        var orderedVariants = variants
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(6)
            .ToArray();

        var tokens = Tokens(primary);
        if (tokens.Count >= 2)
        {
            fallbacks.Add(string.Join(' ', tokens.Take(2)));
        }
        if (tokens.Count >= 1)
        {
            fallbacks.Add(tokens[0]);
        }

        return new TitleQuerySet(
            primary,
            orderedVariants,
            fallbacks.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray(),
            Clean(primary));
    }

    public static bool ContainsTokens(string candidateTitle, string query)
    {
        var candidate = Tokens(Clean(candidateTitle));
        var wanted = Tokens(Clean(query));
        if (wanted.Count == 0)
        {
            return false;
        }

        for (var index = 0; index + wanted.Count <= candidate.Count; index++)
        {
            var matched = true;
            for (var offset = 0; offset < wanted.Count; offset++)
            {
                if (!string.Equals(candidate[index + offset], wanted[offset], StringComparison.OrdinalIgnoreCase))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return true;
            }
        }

        return false;
    }

    public static int Rank(string candidateTitle, string query)
    {
        var candidate = Normalize(candidateTitle);
        var normalizedQuery = Normalize(query);
        if (string.Equals(candidate, normalizedQuery, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }
        if (candidate.StartsWith(normalizedQuery + " ", StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }
        return ContainsTokens(candidateTitle, query) ? 2 : 3;
    }

    private static string StripPath(string input)
    {
        var parts = input.Trim().Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return input.Trim();
        }

        var last = parts[^1];
        if (parts.Length > 1 && VideoFileRegex.IsMatch(last))
        {
            return parts[^2];
        }

        return last;
    }

    private static string Clean(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var value = StripPath(input);
        var previous = string.Empty;
        while (!string.Equals(previous, value, StringComparison.Ordinal))
        {
            previous = value;
            value = WarningPrefixRegex.Replace(value, "").Trim();
        }

        value = SeriesCopySuffixRegex.Replace(value, "");
        value = RegionalSuffixRegex.Replace(value, "");
        value = ReleaseSuffixRegex.Replace(value, "");
        return Clean(value, collapseDashes: true);
    }

    private static string CleanPreservingDashes(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var value = StripPath(input);
        var previous = string.Empty;
        while (!string.Equals(previous, value, StringComparison.Ordinal))
        {
            previous = value;
            value = WarningPrefixRegex.Replace(value, "").Trim();
        }

        value = SeriesCopySuffixRegex.Replace(value, "");
        value = RegionalSuffixRegex.Replace(value, "");
        value = ReleaseSuffixRegex.Replace(value, "");
        return Clean(value, collapseDashes: false);
    }

    private static string Clean(string input, bool collapseDashes)
    {
        var working = collapseDashes ? DashesRegex.Replace(input, " ") : input;
        working = working.Replace('’', '\'').ToLowerInvariant();
        working = Regex.Replace(working, @"^['""`]+|['""`]+$", "");
        working = PunctuationRegex.Replace(working, " ");
        working = StandaloneYearRegex.Replace(working, " ");
        return WhitespaceRegex.Replace(working, " ").Trim();
    }

    private static List<string> Tokens(string value)
    {
        return WhitespaceRegex
            .Split(Clean(value, collapseDashes: true))
            .Where(token => token.Length > 0 && !StopWords.Contains(token, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

public sealed record TitleQuerySet(
    string Primary,
    IReadOnlyList<string> Variants,
    IReadOnlyList<string> Fallbacks,
    string Normalized);
