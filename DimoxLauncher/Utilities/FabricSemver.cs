namespace DimoxLauncher.Utilities;

/// <summary>
/// Evaluates Fabric mod version ranges from fabric.mod.json (depends/breaks/conflicts),
/// handling SemVer build metadata (+mc26.3), prereleases (-beta.2) and comparison operators.
/// </summary>
public static class FabricSemver
{
    public static bool MatchesAny(string? installedVersion, IEnumerable<string> ranges)
    {
        if (string.IsNullOrWhiteSpace(installedVersion)) return false;
        foreach (var range in ranges)
        {
            if (MatchesRange(installedVersion, range))
                return true;
        }
        return false;
    }

    public static bool MatchesRange(string installedVersion, string range)
    {
        var trimmed = (range ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed == "*")
            return true;

        // Space-separated predicates in a single string form an AND clause.
        var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (!MatchesPredicate(installedVersion, part))
                return false;
        }
        return parts.Length > 0;
    }

    private static bool MatchesPredicate(string installedVersion, string predicate)
    {
        if (predicate == "*") return true;

        string op;
        string targetRaw;
        if (predicate.StartsWith("<=", StringComparison.Ordinal) ||
            predicate.StartsWith(">=", StringComparison.Ordinal))
        {
            op = predicate[..2];
            targetRaw = predicate[2..];
        }
        else if (predicate[0] is '<' or '>' or '=' or '~' or '^')
        {
            op = predicate[..1];
            targetRaw = predicate[1..];
        }
        else
        {
            op = "=";
            targetRaw = predicate;
        }

        if (!TryParse(installedVersion, out var actual) || !TryParse(targetRaw, out var target))
            return false;

        var cmp = Compare(actual, target);
        return op switch
        {
            "<" => cmp < 0,
            "<=" => cmp <= 0,
            ">" => cmp > 0,
            ">=" => cmp >= 0,
            "=" => cmp == 0,
            "~" => cmp >= 0 && actual.Major == target.Major && actual.Minor == target.Minor,
            "^" => cmp >= 0 && actual.Major == target.Major &&
                   (target.Major > 0 || actual.Minor == target.Minor),
            _ => false
        };
    }

    private readonly record struct ParsedVersion(int Major, int Minor, int Patch, string? Prerelease);

    private static bool TryParse(string? raw, out ParsedVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var clean = raw.Trim();
        var plus = clean.IndexOf('+');
        if (plus >= 0) clean = clean[..plus];

        string? prerelease = null;
        var dash = clean.IndexOf('-');
        if (dash >= 0)
        {
            prerelease = clean[(dash + 1)..];
            clean = clean[..dash];
        }

        var segments = clean.Split('.');
        if (segments.Length == 0 || !int.TryParse(segments[0], out var major))
            return false;
        var minor = segments.Length > 1 && int.TryParse(segments[1], out var m) ? m : 0;
        var patch = segments.Length > 2 && int.TryParse(segments[2], out var p) ? p : 0;

        version = new ParsedVersion(major, minor, patch, string.IsNullOrWhiteSpace(prerelease) ? null : prerelease);
        return true;
    }

    private static int Compare(ParsedVersion a, ParsedVersion b)
    {
        var cmp = a.Major.CompareTo(b.Major);
        if (cmp != 0) return cmp;
        cmp = a.Minor.CompareTo(b.Minor);
        if (cmp != 0) return cmp;
        cmp = a.Patch.CompareTo(b.Patch);
        if (cmp != 0) return cmp;

        if (a.Prerelease is null && b.Prerelease is null) return 0;
        if (a.Prerelease is null) return 1;
        if (b.Prerelease is null) return -1;

        var leftParts = a.Prerelease.Split('.');
        var rightParts = b.Prerelease.Split('.');
        var count = Math.Max(leftParts.Length, rightParts.Length);
        for (var i = 0; i < count; i++)
        {
            if (i >= leftParts.Length) return -1;
            if (i >= rightParts.Length) return 1;

            var lIntOk = int.TryParse(leftParts[i], out var lInt);
            var rIntOk = int.TryParse(rightParts[i], out var rInt);
            if (lIntOk && rIntOk)
            {
                cmp = lInt.CompareTo(rInt);
                if (cmp != 0) return cmp;
            }
            else if (lIntOk != rIntOk)
            {
                return lIntOk ? -1 : 1;
            }
            else
            {
                cmp = string.CompareOrdinal(leftParts[i], rightParts[i]);
                if (cmp != 0) return cmp;
            }
        }
        return 0;
    }
}
