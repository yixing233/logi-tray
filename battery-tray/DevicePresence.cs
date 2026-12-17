namespace BatteryTray;

/// <summary>只给上一轮确实在线的设备一次复查机会。明确的休眠和断开信号直接生效。</summary>
internal static class DevicePresence
{
    // 最长可选轮询间隔为 2 分钟。长时间待机恢复后不把旧电量当作刚刚读到的值。
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(3);

    internal static void Reconcile(IReadOnlyList<DeviceReading> previous, List<DeviceReading> current, DateTime now)
    {
        foreach (var last in previous)
        {
            if (!last.IsOnline || last.Percent is < 0 or > 100 || string.IsNullOrEmpty(last.Key)) continue;
            var next = current.Find(r => r.Key == last.Key);
            if (next != null && (next.IsOnline || next.Reason != OfflineReason.NoResponse)) continue;
            var age = now - last.UpdatedAt;
            if (age < TimeSpan.Zero || age > MaxAge) continue;

            // 接口在枚举结果中短暂消失时也保留原键，不按型号把同名设备合并。
            if (next == null)
            {
                next = DeviceReading.Offline(last.Name, last.Kind, last.Source);
                next.Key = last.Key;
                current.Add(next);
            }
            next.LastKnownAt = last.UpdatedAt;
            next.LastKnownPercent = last.Percent;
            next.Reason = OfflineReason.Retrying;
        }
        // 同接收器的多台设备同时无应答时，原生读取器只给一个无型号占位符。
        if (current.Any(r => r.IsRetrying && r.Key.StartsWith("logitech:", StringComparison.Ordinal)))
            current.RemoveAll(r => !r.IsOnline && r.Key == "logitech:unknown");
    }
}
