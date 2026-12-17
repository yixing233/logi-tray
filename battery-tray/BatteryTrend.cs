namespace BatteryTray;

/// <summary>当天最后一段实际观察到的充电。起止不完整时只展示观测范围。</summary>
public sealed record ChargeSession(DateTimeOffset Start, int StartPercent, DateTimeOffset Last, int LastPercent,
    bool SawStart, bool SawEnd = false, long UsageTicks = 0);

/// <summary>按采集时的本地日期汇总。空值表示没有符合条件的连续读数。</summary>
public sealed record BatteryDay(DateOnly Date, int MinPercent, int MaxPercent)
{
    public int? Drain { get; init; }
    public int? ChargeStarts { get; init; }
    public long DischargeTicks { get; init; }
    public int DischargeDrop { get; init; }
    public ChargeSession? LastCharge { get; init; }
}

internal static class BatteryTrend
{
    internal const int DayCount = 30;
    internal static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(10);

    internal static List<BatteryDay> Aggregate(IEnumerable<BatterySample> ordered)
    {
        var days = new List<BatteryDay>();
        BatterySample? previous = null;
        foreach (var sample in ordered)
        {
            Add(days, sample, previous);
            previous = sample;
        }
        return days;
    }

    internal static void Add(List<BatteryDay> days, BatterySample sample, BatterySample? previous)
    {
        if (sample.Percent is < 0 or > 100) return;
        var date = DateOnly.FromDateTime(sample.At.Date);
        int index = days.FindLastIndex(d => d.Date == date);
        if (index < 0)
        {
            index = days.Count;
            days.Add(new(date, sample.Percent, sample.Percent));
        }
        var day = days[index];
        day = day with
        {
            MinPercent = Math.Min(day.MinPercent, sample.Percent),
            MaxPercent = Math.Max(day.MaxPercent, sample.Percent)
        };
        bool continuous = IsContinuous(previous, sample);
        if (sample.Charging == true || (continuous && previous!.Charging == true && sample.Charging == false))
        {
            var session = day.LastCharge;
            if (continuous && previous!.Charging == true)
            {
                // 跨午夜时从前一日接上，保留起点，不重复统计充电次数。
                if (session == null && index > 0) session = days[index - 1].LastCharge;
                if (session == null || session.Last != previous.At || session.SawEnd)
                    session = new(previous.At, previous.Percent, previous.At, previous.Percent, false);
                session = session with { Last = sample.At, LastPercent = sample.Percent, SawEnd = sample.Charging == false };
            }
            else session = new(sample.At, sample.Percent, sample.At, sample.Percent, continuous && previous!.Charging == false);
            day = day with { LastCharge = session };
        }
        if (continuous)
            day = AddInterval(day, previous!, sample);
        days[index] = day;
    }

    internal static bool IsContinuous(BatterySample? previous, BatterySample sample) =>
        previous is { Percent: >= 0 and <= 100 } && sample.At > previous.At && sample.At - previous.At <= MaxGap;

    private static BatteryDay AddInterval(BatteryDay day, BatterySample previous, BatterySample sample)
    {
        var elapsed = sample.At - previous.At;

        // 跨午夜的变化记在后一次采样日。只能读百分比的设备仍可统计实际下降量。
        if (previous.Charging.HasValue && sample.Charging.HasValue)
        {
            int started = previous.Charging == false && sample.Charging == true ? 1 : 0;
            day = day with { ChargeStarts = day.ChargeStarts.GetValueOrDefault() + started };
        }
        int drop = previous.Percent - sample.Percent;
        if (drop >= 0 && previous.Charging != true && sample.Charging != true)
        {
            day = day with { Drain = day.Drain.GetValueOrDefault() + drop };
            if (previous.Charging == false && sample.Charging == false)
                day = day with { DischargeTicks = day.DischargeTicks + elapsed.Ticks,
                    DischargeDrop = day.DischargeDrop + drop,
                    LastCharge = day.LastCharge is { SawEnd: true } charge
                        ? charge with { UsageTicks = charge.UsageTicks + elapsed.Ticks } : day.LastCharge };
        }
        return day;
    }

    internal static ChargeSession? LatestCharge(IReadOnlyList<BatteryDay> days)
    {
        long usage = 0;
        for (int i = days.Count - 1; i >= 0; i--)
        {
            if (days[i].LastCharge is { } session)
                return session.SawEnd ? session with { UsageTicks = session.UsageTicks + usage } : session;
            usage += days[i].DischargeTicks;
        }
        return null;
    }

    internal static List<BatteryDay> Window(IReadOnlyList<BatteryDay> days, DateTimeOffset now)
    {
        var first = DateOnly.FromDateTime(now.Date).AddDays(1 - DayCount);
        var result = Enumerable.Range(0, DayCount).Select(i => new BatteryDay(first.AddDays(i), -1, -1)).ToList();
        foreach (var day in days)
        {
            int index = day.Date.DayNumber - first.DayNumber;
            if (index >= 0 && index < DayCount) result[index] = day;
        }
        return result;
    }

    // 排除尚未结束的今天；至少三个有充分放电记录的自然日才比较快慢。
    internal static double? UsualRate(IReadOnlyList<BatteryDay> window)
    {
        var rates = window.SkipLast(1).Where(d => d.DischargeTicks >= TimeSpan.TicksPerHour && d.DischargeDrop >= 2)
            .Select(d => d.DischargeDrop / TimeSpan.FromTicks(d.DischargeTicks).TotalHours).Order().ToList();
        return rates.Count < 3 ? null : (rates[(rates.Count - 1) / 2] + rates[rates.Count / 2]) / 2;
    }

    // 取各有效日按 100% 折算的续航中位数，降低偶然快耗电对结果的影响。
    internal static double? TypicalHours(IEnumerable<BatteryDay> days)
    {
        var estimates = days.Where(d => d.DischargeTicks >= TimeSpan.TicksPerMinute * 30 && d.DischargeDrop > 0)
            .Select(d => TimeSpan.FromTicks(d.DischargeTicks).TotalHours * 100 / d.DischargeDrop)
            .Order().ToList();
        if (estimates.Count == 0) return null;
        return (estimates[(estimates.Count - 1) / 2] + estimates[estimates.Count / 2]) / 2;
    }
}
