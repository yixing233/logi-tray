using System.Globalization;

namespace BatteryTray;

/// <summary>静默时段的手动输入格式：HH:mm（24 小时制）。</summary>
internal static class TimeInput
{
    public static bool TryParse(string? text, out int minutes)
    {
        minutes = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string value = text.Trim().Replace('：', ':');
        if (!DateTime.TryParseExact(value, "H:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed)) return false;
        if (parsed.Hour is < 0 or > 23 || parsed.Minute is < 0 or > 59) return false;
        minutes = parsed.Hour * 60 + parsed.Minute;
        return true;
    }

    public static string Format(int minutes) =>
        $"{Math.Clamp(minutes, 0, 23 * 60 + 59) / 60:00}:{Math.Clamp(minutes, 0, 23 * 60 + 59) % 60:00}";
}
