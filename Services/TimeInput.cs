using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Sahran.Services;

/// <summary>How the typed custom time is read.</summary>
public enum CustomMode
{
    /// <summary>A length of time: "90" (minutes) or "1:30" (hours:minutes).</summary>
    For,

    /// <summary>A clock time: "23:30", "11:30 م", "7 ص".</summary>
    Until,
}

internal static class TimeInput
{
    private static readonly TimeSpan Longest = TimeSpan.FromDays(7);
    private static readonly string[] AmSuffixes = { "صباحاً", "صباحا", "صباح", "ص", "am", "a" };
    private static readonly string[] PmSuffixes = { "مساءً", "مساءا", "مساء", "م", "pm", "p" };

    public static bool TryResolve(CustomMode mode, string text, DateTime now, out DateTime end)
    {
        end = default;
        if (mode == CustomMode.Until) return TryParseClock(text, now, out end);
        if (!TryParseDuration(text, out var span)) return false;
        end = now + span;
        return true;
    }

    public static bool TryParseDuration(string text, out TimeSpan span)
    {
        span = default;
        var parts = Normalize(text).Split(':');
        int hours = 0, minutes;

        // "1.5" means an hour and a half, not 1:05.
        if (parts.Length == 2 && text.IndexOfAny(new[] { '.', '٫' }) >= 0 && text.IndexOf(':') < 0)
        {
            if (!TryInt(parts[0], out hours) || !TryInt(parts[1], out _) ||
                !double.TryParse($"{hours}.{parts[1]}", NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double decimalHours))
                return false;
            span = TimeSpan.FromMinutes(Math.Round(decimalHours * 60));
            return span > TimeSpan.Zero && span <= Longest;
        }

        if (parts.Length == 1)
        {
            if (!TryInt(parts[0], out minutes)) return false;
        }
        else if (parts.Length == 2)
        {
            if (!TryInt(parts[0], out hours) || !TryInt(parts[1], out minutes) || minutes > 59) return false;
        }
        else
        {
            return false;
        }

        if (hours > Longest.TotalHours || minutes > Longest.TotalMinutes) return false;
        span = TimeSpan.FromMinutes(hours * 60 + minutes);
        return span > TimeSpan.Zero && span <= Longest;
    }

    /// <summary>
    /// Finds the next moment the typed clock time comes round. Without ص/م, "3:30" means
    /// whichever of 3:30 and 15:30 comes first.
    /// </summary>
    public static bool TryParseClock(string text, DateTime now, out DateTime at)
    {
        at = default;
        var s = Normalize(text);

        bool? pm = null;
        if (StripSuffix(ref s, AmSuffixes)) pm = false;
        else if (StripSuffix(ref s, PmSuffixes)) pm = true;

        var parts = s.Split(':');
        if (parts.Length > 2 || !TryInt(parts[0], out int hour)) return false;
        int minute = 0;
        if (parts.Length == 2 && (!TryInt(parts[1], out minute) || minute > 59)) return false;

        int[] hours;
        if (pm is bool isPm)
        {
            if (hour is < 1 or > 12) return false;
            hours = new[] { hour % 12 + (isPm ? 12 : 0) };
        }
        else
        {
            if (hour > 23) return false;
            hours = hour is >= 1 and <= 12 ? new[] { hour % 12, hour % 12 + 12 } : new[] { hour };
        }

        at = hours
            .Select(h => now.Date.AddHours(h).AddMinutes(minute))
            .Select(t => t <= now ? t.AddDays(1) : t)
            .Min();
        return true;
    }

    /// <summary>"1 س 30 د", "45 د".</summary>
    public static string FormatSpan(TimeSpan span)
    {
        int totalMinutes = (int)Math.Ceiling(span.TotalMinutes);
        int h = totalMinutes / 60, m = totalMinutes % 60;
        if (h == 0) return $"{m} د";
        return m == 0 ? $"{h} س" : $"{h} س {m} د";
    }

    /// <summary>Arabic-Indic digits to ASCII, any separator to ':', no spaces, lower case.</summary>
    private static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text.Trim().ToLowerInvariant())
        {
            if (c is >= '٠' and <= '٩') sb.Append((char)('0' + (c - '٠')));
            else if (c is >= '۰' and <= '۹') sb.Append((char)('0' + (c - '۰')));
            else if (c is '.' or '٫' or ',' or '،' or '؛' or ';') sb.Append(':');
            else if (!char.IsWhiteSpace(c) && c != 'ـ') sb.Append(c);
        }
        return sb.ToString();
    }

    private static bool StripSuffix(ref string s, string[] suffixes)
    {
        foreach (var suffix in suffixes)
        {
            if (s.Length > suffix.Length && s.EndsWith(suffix, StringComparison.Ordinal))
            {
                s = s[..^suffix.Length];
                return true;
            }
        }
        return false;
    }

    private static bool TryInt(string s, out int value) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
