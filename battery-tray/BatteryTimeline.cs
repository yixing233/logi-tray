using System.Text.Json;
using BatteryTray.Shared;

namespace BatteryTray;

public sealed record BatterySample(DateTimeOffset At, int Percent, bool? Charging);
public sealed record BatteryHour(DateTimeOffset At, int Percent, bool HasReading)
{
    public BatterySample? LastReading { get; init; }
    public int? Drain { get; init; }
    public int? Gain { get; init; }
}

public sealed class BatteryAnalysis
{
    public List<BatteryHour> Hours { get; init; } = new();
    public List<BatteryDay> Days { get; init; } = new();
    public int ReadingHours => Hours.Count(h => h.HasReading);
    public int RememberedHours => Hours.Count(h => !h.HasReading && h.Percent >= 0);
    public int MinPercent { get; init; } = -1;
    public int MaxPercent { get; init; } = -1;
    public double? RatePerHour { get; init; }
    public double? UsualRate { get; init; }
    public bool FastDrain { get; init; }
    public TimeSpan DischargeDuration { get; init; }
    public int DischargeDrop { get; init; }
    public ChargeSession? LastCharge { get; init; }
    public double? RemainingHours { get; init; }
    public string Confidence { get; init; } = "";
    public string ForecastText { get; init; } = "放电数据积累中";
}

internal sealed class TimelineData
{
    public Dictionary<string, List<BatterySample>> Samples { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<BatteryDay>> Days { get; init; } = new(StringComparer.Ordinal);
}

/// <summary>每台设备保留 48 小时原始样本和 30 个自然日的汇总，随同一份快照写入。</summary>
public static class BatteryTimeline
{
    internal const int MaxDevices = 64;
    internal const int MaxSamples = 6000;
    private static readonly object Gate = new();
    private static TimelineData? _cache;
    private static bool _dirty;
    private static DateTimeOffset _lastSaved;
    public static string FilePath => Path.Combine(AppIdentity.DataDirectory, "battery-timeline.json");

    public static void Apply(List<DeviceReading> readings)
    {
        lock (Gate)
        {
            var now = DateTimeOffset.Now;
            if (_cache == null) _cache = Load(FilePath, now, out _dirty);
            _dirty |= Record(_cache, readings, now);
            foreach (var reading in readings)
            {
                if (string.IsNullOrEmpty(reading.Key)) continue;
                string key = ResolveKey(_cache.Samples, reading);
                reading.Analysis = Analyze(_cache.Samples.GetValueOrDefault(key) ?? [], reading, now,
                    _cache.Days.GetValueOrDefault(key) ?? []);
            }
            if (now - _lastSaved >= TimeSpan.FromMinutes(5)) SaveLocked();
        }
    }

    internal static bool Record(TimelineData data, IReadOnlyList<DeviceReading> readings, DateTimeOffset now)
    {
        var map = data.Samples;
        bool changed = false;
        var touched = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reading in readings)
        {
            if (string.IsNullOrEmpty(reading.Key)) continue;
            string key = ResolveKey(map, reading);
            touched.Add(key);
            // 暂时缺读既不是一条新电量，也不是断连。复查仍失败时才写入断点。
            if (reading.IsRetrying) continue;
            int percent = reading.IsOnline && reading.Percent is >= 0 and <= 100 ? reading.Percent : -1;
            if (!map.TryGetValue(key, out var samples))
            {
                // 未曾读到的离线占位设备不占用历史槽位。
                if (percent < 0) continue;
                map[key] = samples = new();
            }
            bool? charging = percent >= 0 && reading.ChargeStateKnown ? reading.IsCharging : null;
            var last = samples.LastOrDefault();
            if (last == null || (percent >= 0 && now - last.At >= TimeSpan.FromMinutes(1)) ||
                last.Percent != percent || last.Charging != charging)
            {
                var sample = new BatterySample(now, percent, charging);
                if (percent >= 0)
                {
                    if (!data.Days.TryGetValue(key, out var days)) data.Days[key] = days = [];
                    BatteryTrend.Add(days, sample, last);
                }
                samples.Add(sample);
                changed = true;
            }
        }
        // 接收器拔掉或来源被关闭时，设备可能从结果中消失，仍要切断放电段。
        foreach (var (key, samples) in map)
        {
            if (!touched.Contains(key) && samples.Count > 0 && samples[^1].Percent >= 0)
            {
                samples.Add(new(now, -1, null));
                changed = true;
            }
        }
        changed |= Prune(data, now);
        return changed;
    }

    internal static string ResolveKey(Dictionary<string, List<BatterySample>> map, DeviceReading reading)
    {
        if (reading.IsOnline || map.ContainsKey(reading.Key) || BatteryHistory.RequiresExactKey(reading.Key))
            return reading.Key;
        string prefix = reading.Key.Split(':')[0] + ":";
        var candidates = map.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal) &&
            !k.EndsWith(":unknown", StringComparison.Ordinal)).Take(2).ToList();
        return candidates.Count == 1 ? candidates[0] : reading.Key;
    }

    public static void Flush()
    {
        lock (Gate) SaveLocked();
    }

    private static void SaveLocked()
    {
        if (!_dirty || _cache == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_cache), new System.Text.UTF8Encoding(false));
            File.Move(temporary, FilePath, true);
            _dirty = false;
            _lastSaved = DateTimeOffset.Now;
        }
        catch { /* 记录写入失败不影响当前电量读取。 */ }
    }

    internal static TimelineData Load(string path, DateTimeOffset now, out bool changed)
    {
        changed = false;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(path));
            var root = document.RootElement;
            // 旧版根节点直接是设备键到样本数组的字典。只在缺少汇总时从原始记录构建一次。
            bool legacy = !root.TryGetProperty(nameof(TimelineData.Samples), out var samples) || samples.ValueKind != JsonValueKind.Object;
            var data = legacy
                ? new TimelineData { Samples = root.Deserialize<Dictionary<string, List<BatterySample>>>() ?? new() }
                : root.Deserialize<TimelineData>() ?? new();
            // 在清理 48 小时样本之前恢复仍在 30 天内的日期。已有日汇总只补缺失的充电记录。
            foreach (var (key, readings) in data.Samples)
            {
                if (readings == null) continue;
                var existing = data.Days.GetValueOrDefault(key);
                if (existing is { Count: > 0 } && !readings.Any(s => s?.Charging == true)) continue;
                var days = BatteryTrend.Aggregate(readings.Where(s => s != null && s.At <= now &&
                    s.At >= now.AddDays(-BatteryTrend.DayCount) && s.Percent is >= -1 and <= 100).OrderBy(s => s.At));
                if (days.Count == 0) continue;
                if (existing is not { Count: > 0 })
                {
                    data.Days[key] = days;
                    changed = true;
                    continue;
                }
                foreach (var day in days.Where(d => d.LastCharge != null))
                {
                    int index = existing.FindIndex(d => d?.Date == day.Date && d.LastCharge == null);
                    if (index < 0) continue;
                    existing[index] = existing[index] with { LastCharge = day.LastCharge };
                    changed = true;
                }
            }
            changed |= Prune(data, now);
            return data;
        }
        catch { changed = false; return new(); }
    }

    internal static bool Prune(TimelineData data, DateTimeOffset now)
    {
        bool changed = false;
        var map = data.Samples;
        var cutoff = now.AddHours(-48);
        foreach (var key in map.Keys.ToList())
        {
            var samples = map[key];
            if (samples == null) { changed |= map.Remove(key); continue; }
            changed |= samples.RemoveAll(s => s == null || s.At < cutoff || s.At > now || s.Percent is < -1 or > 100) > 0;
            samples.Sort((a, b) => a.At.CompareTo(b.At));
            if (samples.Count > MaxSamples)
            {
                samples.RemoveRange(0, samples.Count - MaxSamples);
                changed = true;
            }
            if (samples.Count == 0) changed |= map.Remove(key);
        }
        foreach (var key in map.OrderByDescending(p => p.Value[^1].At).Skip(MaxDevices).Select(p => p.Key).ToList())
            changed |= map.Remove(key);

        var today = DateOnly.FromDateTime(now.Date);
        var first = today.AddDays(1 - BatteryTrend.DayCount);
        foreach (var key in data.Days.Keys.ToList())
        {
            var days = data.Days[key];
            changed |= days?.RemoveAll(d => d == null || d.Date < first || d.Date > today || d.MinPercent < 0 ||
                d.MaxPercent > 100 || d.MinPercent > d.MaxPercent || d.Drain < 0 || d.ChargeStarts < 0 ||
                d.DischargeTicks < 0 || d.DischargeDrop < 0) > 0;
            if (days == null || days.Count == 0) changed |= data.Days.Remove(key);
        }
        // 休眠超过两天的设备只占用日汇总槽位，样本与汇总共用同一个设备上限。
        var archived = data.Days.Where(p => !map.ContainsKey(p.Key)).OrderByDescending(p => p.Value.Max(d => d.Date));
        foreach (var key in archived.Skip(MaxDevices - map.Count).Select(p => p.Key).ToList())
            changed |= data.Days.Remove(key);
        return changed;
    }

    /// <summary>纯分析逻辑。充电、掉线、未知状态及读数间断都会切断放电段。</summary>
    internal static BatteryAnalysis Analyze(IReadOnlyList<BatterySample> samples, DeviceReading current,
        DateTimeOffset now, IReadOnlyList<BatteryDay>? days = null)
    {
        var ordered = samples.Where(s => s.At <= now && s.At >= now.AddHours(-48) && s.Percent is >= -1 and <= 100)
            .OrderBy(s => s.At).ToList();
        var hour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Offset);
        var hours = new List<BatteryHour>(24);
        int index = 0;
        BatterySample? remembered = null;
        int min = 101, max = -1;
        for (int i = 23; i >= 0; i--)
        {
            var start = hour.AddHours(-i);
            while (index < ordered.Count && ordered[index].At < start)
            {
                if (ordered[index].Percent >= 0) remembered = ordered[index];
                index++;
            }
            bool hasReading = false;
            int? drain = null, gain = null;
            while (index < ordered.Count && ordered[index].At < start.AddHours(1))
            {
                var s = ordered[index++];
                if (s.Percent < 0) continue;
                // 降幅/升幅只比较相邻实测值；不从沿用柱、断点或长间隔推断变化。
                if (index >= 2 && BatteryTrend.IsContinuous(ordered[index - 2], s))
                {
                    var previous = ordered[index - 2];
                    int delta = s.Percent - previous.Percent;
                    if (delta <= 0 && previous.Charging != true && s.Charging != true)
                        drain = drain.GetValueOrDefault() - delta;
                    if (delta > 0) gain = gain.GetValueOrDefault() + delta;
                }
                remembered = s;
                hasReading = true;
                min = Math.Min(min, s.Percent);
                max = Math.Max(max, s.Percent);
            }
            hours.Add(new(start, remembered?.Percent ?? -1, hasReading)
                { LastReading = remembered, Drain = drain, Gain = gain });
        }

        string forecast = current.IsRetrying ? "等待读数，预测暂停"
            : !current.IsOnline ? $"设备{current.StateLabel}，暂停预测"
            : current.Percent < 0 ? "未读到电量，预测暂停"
            : !current.ChargeStateKnown ? "充电状态未知，预测暂停"
            : current.IsCharging ? "充电中，预测暂停" : "放电数据积累中";
        var window = BatteryTrend.Window(days ?? BatteryTrend.Aggregate(ordered), now);
        double? rate = null, remaining = null, usualRate = null;
        TimeSpan duration = TimeSpan.Zero;
        int drop = 0;
        string confidence = "";
        if (current.IsOnline && current.Percent is >= 0 and <= 100 && current.ChargeStateKnown && !current.IsCharging)
        {
            int count = 0;
            var newer = new BatterySample(now, current.Percent, false);
            foreach (var s in ordered.AsEnumerable().Reverse())
            {
                if (s.Percent < 0 || s.Charging != false || newer.At - s.At > BatteryTrend.MaxGap || s.Percent < newer.Percent)
                    break;
                count++;
                newer = s;
            }
            if (count >= 3)
            {
                duration = now - newer.At;
                drop = newer.Percent - current.Percent;
                if (duration.TotalHours >= 0.5 && drop > 0)
                {
                    rate = drop / duration.TotalHours;
                    remaining = current.Percent / rate.Value;
                    confidence = duration.TotalHours >= 4 && drop >= 3 ? "高" : drop < 2 ? "低" : "中";
                    forecast = FormatRemaining(remaining.Value);
                    if (duration.TotalHours >= 1 && drop >= 3) usualRate = BatteryTrend.UsualRate(window);
                }
            }
        }
        return new BatteryAnalysis { Hours = hours, Days = window, LastCharge = BatteryTrend.LatestCharge(window),
            MinPercent = max < 0 ? -1 : min, MaxPercent = max,
            DischargeDuration = duration, DischargeDrop = drop, UsualRate = usualRate,
            FastDrain = usualRate is double baseline && rate >= Math.Max(baseline * 1.5, baseline + 1),
            RatePerHour = rate, RemainingHours = remaining, Confidence = confidence, ForecastText = forecast };
    }

    internal static string FormatRemaining(double hours)
    {
        if (hours < 1) return $"约 {Math.Max(0, (int)Math.Round(hours * 60))} 分钟";
        if (hours < 24) return $"约 {hours:F1} 小时";
        return $"约 {(int)(hours / 24)} 天 {(int)(hours % 24)} 小时";
    }
}
