using App.Core.Exceptions;

namespace App.Core.Alarms;

public static class AlarmPathMatcher
{
    private static readonly char[] Separators = [',', ';', '\r', '\n'];

    public static IReadOnlyList<string> SplitPatterns(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var part in raw.Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        return result;
    }

    public static string? NormalizePatterns(string? raw)
    {
        var parts = SplitPatterns(raw);
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    public static bool MatchesSinglePattern(string candidate, string pattern)
    {
        if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(pattern))
        {
            return false;
        }

        var trimmedCandidate = candidate.Trim();
        var trimmedPattern = pattern.Trim();

        if (trimmedPattern.Contains('*', StringComparison.Ordinal))
        {
            return MatchesWildcard(trimmedCandidate, trimmedPattern);
        }

        if (trimmedPattern.EndsWith('/'))
        {
            return trimmedCandidate.StartsWith(trimmedPattern, StringComparison.OrdinalIgnoreCase)
                || string.Equals(
                    trimmedCandidate,
                    trimmedPattern.TrimEnd('/'),
                    StringComparison.OrdinalIgnoreCase
                );
        }

        return string.Equals(trimmedCandidate, trimmedPattern, StringComparison.OrdinalIgnoreCase);
    }

    public static bool MatchesRuleFilters(
        string? targetPathPattern,
        string? excludedPathPatterns,
        string? routeTemplate,
        string? rawPath
    )
    {
        var candidates = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(routeTemplate))
        {
            candidates.Add(routeTemplate.Trim());
        }
        if (
            !string.IsNullOrWhiteSpace(rawPath)
            && (
                candidates.Count == 0
                || !string.Equals(candidates[0], rawPath.Trim(), StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            candidates.Add(rawPath.Trim());
        }

        if (candidates.Count == 0)
        {
            candidates.Add("/");
        }

        var excluded = SplitPatterns(excludedPathPatterns);
        if (excluded.Count > 0)
        {
            foreach (var pattern in excluded)
            {
                foreach (var candidate in candidates)
                {
                    if (MatchesSinglePattern(candidate, pattern))
                    {
                        return false;
                    }
                }
            }
        }

        var included = SplitPatterns(targetPathPattern);
        if (included.Count == 0)
        {
            return true;
        }

        foreach (var pattern in included)
        {
            foreach (var candidate in candidates)
            {
                if (MatchesSinglePattern(candidate, pattern))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static string AppendExcludedPattern(string? existing, string endpointToExclude)
    {
        var trimmed = endpointToExclude?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new DomainValidationException(
                "Endpoint path to exclude cannot be empty.",
                "Invalid endpoint"
            );
        }

        var parts = SplitPatterns(existing).ToList();
        if (!parts.Any(p => string.Equals(p, trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            parts.Add(trimmed);
        }

        var combined = string.Join(", ", parts);
        if (combined.Length > 2000)
        {
            throw new DomainValidationException(
                "Excluded path patterns cannot exceed 2000 characters.",
                "Excluded path limit exceeded"
            );
        }

        return combined;
    }

    private static bool MatchesWildcard(string text, string pattern)
    {
        var t = 0;
        var p = 0;
        var starIdx = -1;
        var matchIdx = 0;

        while (t < text.Length)
        {
            if (
                p < pattern.Length
                && (char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(text[t]))
            )
            {
                t++;
                p++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                starIdx = p;
                matchIdx = t;
                p++;
            }
            else if (starIdx != -1)
            {
                p = starIdx + 1;
                matchIdx++;
                t = matchIdx;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
