namespace BatteryTray;

/// <summary>
/// 一轮刷新后可观察到的设备活动状态。供调度器纯函数计算下一轮等待时间。
/// </summary>
internal readonly record struct RefreshActivity(
    int ConsecutiveFailures = 0,
    bool HasChargingDevices = false,
    bool HasRetryingDevices = false,
    bool IsInspecting = false,
    TimeSpan? SinceLastChange = null);

/// <summary>
/// 根据用户配置和当前活动状态计算下一轮后台刷新间隔。
/// 用户配置始终是上限，活跃或重试状态只缩短等待时间。
/// </summary>
internal static class RefreshScheduler
{
    internal static readonly TimeSpan MinimumConfiguredInterval = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan ActivePollInterval = TimeSpan.FromSeconds(10);
    internal static readonly TimeSpan RetryPollInterval = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan RecentChangeWindow = TimeSpan.FromMinutes(2);

    internal static TimeSpan NextDelay(int configuredSeconds, RefreshActivity activity,
        bool adaptiveEnabled = true)
    {
        TimeSpan configured = NormalizeConfiguredInterval(configuredSeconds);
        if (!adaptiveEnabled) return configured;
        if (activity.ConsecutiveFailures > 0)
            return FailureDelay(configured, activity.ConsecutiveFailures);
        if (activity.HasRetryingDevices)
            return Min(configured, RetryPollInterval);
        if (activity.IsInspecting || activity.HasChargingDevices || RecentlyChanged(activity.SinceLastChange))
            return Min(configured, ActivePollInterval);
        return configured;
    }

    internal static TimeSpan NormalizeConfiguredInterval(int configuredSeconds) =>
        configuredSeconds < MinimumConfiguredInterval.TotalSeconds
            ? MinimumConfiguredInterval
            : TimeSpan.FromSeconds(configuredSeconds);

    private static TimeSpan FailureDelay(TimeSpan configured, int failures)
    {
        TimeSpan delay = Min(configured, RetryPollInterval);
        for (int attempt = 1; attempt < failures && delay < configured; attempt++)
        {
            long doubledTicks = delay.Ticks > configured.Ticks / 2
                ? configured.Ticks
                : delay.Ticks * 2;
            delay = TimeSpan.FromTicks(Math.Min(configured.Ticks, doubledTicks));
        }
        return delay;
    }

    private static bool RecentlyChanged(TimeSpan? age) =>
        age is { } elapsed && elapsed >= TimeSpan.Zero && elapsed < RecentChangeWindow;

    private static TimeSpan Min(TimeSpan left, TimeSpan right) => left <= right ? left : right;
}
