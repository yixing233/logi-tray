using System;
using System.Collections.Generic;
using System.Globalization;

namespace BatteryTray;

internal enum BatteryAlertKind
{
    None,
    Low,
    Critical,
    ChargeComplete,
}

internal readonly record struct AlertDecision(
    BatteryAlertKind Kind,
    string Title,
    string Message,
    bool SawChargingFull = false,
    DateTime ChargingFullSince = default);

/// <summary>
/// 低电量提醒策略的纯逻辑部分。时间均由调用方传入，便于离线验证跨午夜、
/// 冷却与全屏延迟，而不依赖系统时钟或真实托盘。
/// </summary>
internal static class NotificationPolicy
{
    internal readonly record struct TrackedAlert(int Percent, DateTime LastAt, bool? Charging = null);

    public static bool IsQuietTime(TimeSpan localTime, int startMinutes, int endMinutes)
    {
        int now = (int)localTime.TotalMinutes % (24 * 60);
        if (now < 0) now += 24 * 60;
        startMinutes = ((startMinutes % (24 * 60)) + 24 * 60) % (24 * 60);
        endMinutes = ((endMinutes % (24 * 60)) + 24 * 60) % (24 * 60);
        if (startMinutes == endMinutes) return false;
        return startMinutes < endMinutes
            ? now >= startMinutes && now < endMinutes
            : now >= startMinutes || now < endMinutes;
    }

    public static AlertDecision Evaluate(
        DeviceReading reading,
        BatterySettings settings,
        Dictionary<string, TrackedAlert> tracked,
        DateTime now)
    {
        if (reading.Percent is < 0 or > 100 || string.IsNullOrEmpty(reading.Key))
            return default;

        bool hasPrevious = tracked.TryGetValue(reading.Key, out var previous);
        if (!settings.NotifyEnabled) return default;

        bool charging = reading.IsOnline && reading.IsCharging && reading.ChargeStateKnown;
        if (charging && reading.Percent == 100)
        {
            DateTime since = previous.Charging == true && previous.Percent == 100 &&
                previous.LastAt > DateTime.MinValue ? previous.LastAt : now;
            return new(BatteryAlertKind.None, "", "", true, since);
        }

        // 只有观察过“充电中 100%”，随后拔电回到放电 100%，才算充满事件。
        if (settings.NotifyChargeComplete && reading.IsOnline && reading.Percent == 100 &&
            reading.ChargeStateKnown && !reading.IsCharging && previous.Percent == 100 && previous.Charging == true &&
            now - previous.LastAt <= TimeSpan.FromHours(12))
        {
            return Describe(reading, BatteryAlertKind.ChargeComplete);
        }

        if (!reading.IsOnline || reading.IsCharging) return default;

        BatteryAlertKind kind = reading.Percent <= settings.CriticalThreshold
            ? BatteryAlertKind.Critical
            : reading.Percent <= settings.LowThreshold
                ? BatteryAlertKind.Low
                : BatteryAlertKind.None;
        if (kind == BatteryAlertKind.None) return default;

        if (hasPrevious && previous.Percent == reading.Percent) return default;
        if (previous.LastAt > DateTime.MinValue && previous.Charging != true &&
            now - previous.LastAt < TimeSpan.FromMinutes(Math.Max(0, settings.NotifyCooldownMinutes)))
            return default;

        return Describe(reading, kind);
    }

    private static AlertDecision Describe(DeviceReading reading, BatteryAlertKind kind)
    {
        string device = DeviceTypeIcon.Label(reading.Kind);
        string name = reading.Name.Trim().ReplaceLineEndings(" ");
        // 给续航和充电建议留出空间，截断时保留完整字符（包括组合字符和 emoji）。
        if (name.Length > 48)
        {
            var elements = StringInfo.GetTextElementEnumerator(name);
            int end = 0;
            while (elements.MoveNext() && elements.ElementIndex <= 47) end = elements.ElementIndex;
            name = name[..end] + "…";
        }
        if (kind == BatteryAlertKind.ChargeComplete)
            return new(kind, $"{device}已充满 · 100%", name.Length > 0 ? name : "已结束充电");

        string status = kind == BatteryAlertKind.Critical ? "电量告急" : "电量偏低";
        string estimate = reading.IsEstimated ? "约 " : "";
        string title = $"{device}{status} · {estimate}{reading.Percent}%";
        string message = kind == BatteryAlertKind.Critical ? "请尽快充电" : "建议及时充电";
        if (reading.Analysis.RemainingHours is double hours && double.IsFinite(hours) && hours >= 1.0 / 60 && reading.Percent > 0)
        {
            string remaining = BatteryTimeline.FormatRemaining(hours);
            message = $"续航{remaining}" + (kind == BatteryAlertKind.Critical ? "，请尽快充电" : "");
        }
        return new(kind, title, name.Length == 0 || name == device ? message : $"{name} · {message}");
    }
}
