using DimoxLauncher.Localization;

namespace DimoxLauncher.Utilities;

public static class Format
{
    private static readonly string[] ByteUnits = { "B", "KB", "MB", "GB", "TB" };

    public static string Bytes(long bytes)
    {
        if (bytes < 0) return "—";
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < ByteUnits.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{value:0} B" : $"{value:0.#} {ByteUnits[unit]}";
    }

    public static string Speed(double bytesPerSecond)
        => bytesPerSecond <= 0 ? "—" : $"{Bytes((long)bytesPerSecond)}/s";

    public static string Eta(TimeSpan? remaining)
    {
        if (remaining is null || remaining.Value.TotalSeconds <= 0 || remaining.Value.TotalDays > 30) return "—";
        var t = remaining.Value;
        if (t.TotalHours >= 1) return Loc.F("Format.EtaHours", (int)t.TotalHours, t.Minutes);
        if (t.TotalMinutes >= 1) return Loc.F("Format.EtaMinutes", (int)t.TotalMinutes, t.Seconds);
        return Loc.F("Format.EtaSeconds", Math.Max(1, t.Seconds));
    }

    public static string RelativeDate(DateTime? utc)
    {
        if (utc is null) return Loc.T("Format.Never");
        var delta = DateTime.UtcNow - utc.Value;
        if (delta.TotalMinutes < 1) return Loc.T("Format.JustNow");
        if (delta.TotalMinutes < 60) return Loc.F("Format.MinutesAgo", (int)delta.TotalMinutes);
        if (delta.TotalHours < 24) return Loc.F("Format.HoursAgo", (int)delta.TotalHours);
        if (delta.TotalDays < 7) return Loc.F("Format.DaysAgo", (int)delta.TotalDays);
        return utc.Value.ToLocalTime().ToString("d", Loc.Culture);
    }

    public static string CompactNumber(long value)
    {
        if (value >= 1_000_000_000) return $"{value / 1_000_000_000d:0.#}B";
        if (value >= 1_000_000) return $"{value / 1_000_000d:0.#}M";
        if (value >= 1_000) return $"{value / 1_000d:0.#}K";
        return value.ToString();
    }

    public static string Sha1(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();
}
