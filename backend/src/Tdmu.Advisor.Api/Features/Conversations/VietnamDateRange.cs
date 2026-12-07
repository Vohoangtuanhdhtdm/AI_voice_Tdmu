using System.Globalization;
using Tdmu.Advisor.Api.Features.Agent.Tools;

namespace Tdmu.Advisor.Api.Features.Conversations;

/// <summary>Khoảng ngày lịch Việt Nam (tính cả hai đầu) đổi sang khoảng UTC nửa mở [StartUtc, EndUtc).</summary>
public static class VietnamDateRange
{
    public const int MaxDays = 366;

    public static DateOnly TodayVn(TimeProvider clock) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), ToolText.VietnamTime).DateTime);

    /// <summary>
    /// Thiếu <paramref name="den"/> thì lấy hôm nay; thiếu <paramref name="tu"/> thì lấy <c>den - (defaultDays - 1)</c>.
    /// Sai định dạng, <c>den &lt; tu</c> hoặc dài hơn <see cref="MaxDays"/> ngày thì trả false.
    /// </summary>
    public static bool TryParse(string? tu, string? den, DateOnly todayVn, int defaultDays,
        out (DateTime StartUtc, DateTime EndUtc, DateOnly Tu, DateOnly Den) range)
    {
        range = default;
        DateOnly d1, d0;
        if (string.IsNullOrWhiteSpace(den)) d1 = todayVn;
        else if (!TryDate(den, out d1)) return false;
        if (string.IsNullOrWhiteSpace(tu)) d0 = d1.AddDays(-(Math.Max(defaultDays, 1) - 1));
        else if (!TryDate(tu, out d0)) return false;

        if (d1 < d0 || d1.DayNumber - d0.DayNumber + 1 > MaxDays) return false;
        range = (ToUtc(d0), ToUtc(d1.AddDays(1)), d0, d1);
        return true;
    }

    private static bool TryDate(string s, out DateOnly d) =>
        DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    private static DateTime ToUtc(DateOnly d) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(d.ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified), ToolText.VietnamTime);
}
