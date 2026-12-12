using System;

namespace BatteryTray.Shared;

/// <summary>
/// 休眠设备上次电量的文案与有效期判定；纯逻辑，可离线自检。
/// </summary>
public static class BatteryHistoryText
{
    /// <summary>
    /// 记忆的有效期。超过这个天数的「上次电量」不再显示：
    /// 一只半个月没插过电的鼠标，报出它的睡前电量对用户没有意义，
    /// 反而像在说「现在还有这么多电」。
    /// </summary>
    public const int MaxAgeDays = 30;

    /// <summary>把「上次电量」渲染成卡片上的小字，例如「上次 77% · 2 小时前」。</summary>
    public static string Describe(int percent, DateTime? at, DateTime now)
        => at.HasValue
            ? $"上次 {percent}% · {FormatAge(at.Value, now)}"
            : $"上次 {percent}%";

    /// <summary>相对时长，例如「刚刚」「5 分钟前」「3 小时前」「2 天前」。</summary>
    public static string FormatAge(DateTime at, DateTime now)
    {
        // 时钟回拨（夏令时、手动校时、NTP 校正）会让差值变成负数，
        // 直接取整会得到「-1 分钟前」这种荒谬文案，这里夹到 0 就是「刚刚」。
        TimeSpan d = now - at;
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        if (d.TotalMinutes < 1) return "刚刚";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes} 分钟前";
        if (d.TotalDays < 1) return $"{(int)d.TotalHours} 小时前";
        return $"{(int)d.TotalDays} 天前";
    }

    /// <summary>该时间点是否还够新，值得当作「休眠前最后一次电量」报出来。</summary>
    public static bool IsFresh(DateTime at, DateTime now)
        => now - at <= TimeSpan.FromDays(MaxAgeDays);

    /// <summary>
    /// 是否该显示「休眠前最后一次电量」小字。
    ///
    /// 三个条件缺一不可：
    ///   * <paramref name="percent"/> 小于 0 —— 本轮确实没读到数。
    ///     读到了就说明有实时值，历史小字没有存在的理由；
    ///   * <paramref name="lastKnownPercent"/> 有值 —— 从没记过就无话可说，
    ///     绝不能编一个数字出来；
    ///   * 时间还在 <see cref="MaxAgeDays"/> 有效期之内 —— 半个月前的读数
    ///     报出来只会让人以为「现在还有这么多电」。
    ///
    /// 判定使用原始读数与记录时间，便于离屏渲染宿主直接断言。
    /// </summary>
    public static bool HasLastKnown(int percent, int lastKnownPercent, DateTime? lastKnownAt)
        => percent < 0
            && lastKnownPercent >= 0
            && lastKnownAt.HasValue
            && IsFresh(lastKnownAt.Value, DateTime.Now);

    /// <summary>
    /// 读不到读数时第二行该显示什么。无话可说时返回<b>空串</b> —— 绝不能编。
    ///
    /// 单独抽出来是为了让「显示哪一行」这个判断本身也能被离线断言。
    /// 这里返回空串而不是「电量等级 · 已休眠」这类兜底：设备都没应答了，
    /// 再报一个「电量等级」只会让人以为那是刚读到的状态。
    /// </summary>
    public static string OfflineSubtitle(int percent, int lastKnownPercent,
                                         DateTime? lastKnownAt, DateTime now)
        => HasLastKnown(percent, lastKnownPercent, lastKnownAt)
            ? Describe(lastKnownPercent, lastKnownAt, now)
            : "";
}
