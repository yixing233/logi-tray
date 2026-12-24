using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>设备类别，仅用于界面分组与图标选择。</summary>
public enum DeviceKind
{
    Mouse,
    Keyboard,
    Headset,
    Other,
}

internal enum OfflineReason { NoResponse, Retrying, Sleeping, Disconnected }

/// <summary>一次电量读取的结果。</summary>
public sealed class DeviceReading
{
    /// <summary>设备显示名。</summary>
    public string Name { get; set; } = "";

    /// <summary>电量百分比 0..100；-1 表示未读到。</summary>
    public int Percent { get; set; } = -1;

    /// <summary>由电压曲线或档位换算，非设备直接上报的百分比。</summary>
    public bool IsEstimated { get; set; }

    public DeviceKind Kind { get; set; } = DeviceKind.Other;

    /// <summary>是否正在充电。</summary>
    public bool IsCharging { get; set; }

    /// <summary>
    /// 充电状态是否**已知**。默认 true（读到了可信的状态位）。
    ///
    /// 设备只上报电量或返回未知状态值时置为 false。
    /// </summary>
    public bool ChargeStateKnown { get; set; } = true;

    /// <summary>设备是否在线（已连接且能应答）。</summary>
    public bool IsOnline { get; set; }

    /// <summary>状态文案，例如「放电中」「充电中」。</summary>
    public string StatusText { get; set; } = "";

    internal OfflineReason Reason { get; set; }
    public bool IsSleeping => !IsOnline && Reason == OfflineReason.Sleeping;
    internal bool IsRetrying => !IsOnline && Reason == OfflineReason.Retrying;
    internal int DisplayPercent => IsOnline ? Percent : IsRetrying ? LastKnownPercent : -1;
    internal string StateLabel => IsOnline
        ? BatteryStatusText.For(true, ChargeStateKnown, IsCharging, StatusText)
        : Reason switch
        {
            OfflineReason.Retrying => "正在重试",
            OfflineReason.Sleeping => BatteryStatusText.Sleeping,
            OfflineReason.Disconnected => "已断开",
            _ => "暂无响应"
        };
    internal string DisplayStatus => IsRetrying ? $"上次 {LastKnownPercent}% · {StateLabel}"
        : DisplayPercent >= 0 ? $"{DisplayPercent}%" : StateLabel;
    internal string SummaryLine => IsOnline
        ? BatteryStatusText.DeviceLine(Name, Percent, true, ChargeStateKnown, IsCharging, StatusText)
        : $"{Name}  {StateLabel}" + (HasLastKnown ? "  " + BatteryHistory.Describe(LastKnownPercent, LastKnownAt, DateTime.Now) : "");

    /// <summary>数据来源说明，例如「HID++」「迈从 55 65」「ATK 报告」。用于排查。</summary>
    public string Source { get; set; } = "";

    /// <summary>设备标识（接口路径或槽位），用于稳定排序与去重。</summary>
    public string Key { get; set; } = "";

    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    /// <summary>该设备的历史与放电分析。续航用于提醒文案，提醒触发条件只看当前读数。</summary>
    public BatteryAnalysis Analysis { get; set; } = new();

    /// <summary>
    /// 休眠前最后一次读到的电量；-1 表示没有记忆。
    ///
    /// 由 <see cref="BatteryHistory.Apply"/> 在设备离线时回填。
    /// **刻意与 <see cref="Percent"/> 分开**：Percent 是当前读数，
    /// 离线时必须保持 -1。仅在短暂重试期间用 DisplayPercent 稳定显示与排序。
    /// </summary>
    public int LastKnownPercent { get; set; } = -1;

    /// <summary>上面那个电量是什么时候读到的；null 表示没有记忆。</summary>
    public DateTime? LastKnownAt { get; set; }

    /// <summary>是否有可显示的休眠前电量。</summary>
    public bool HasLastKnown => !IsOnline && Percent < 0 && LastKnownPercent >= 0;

    public static DeviceReading Offline(string name, DeviceKind kind, string source)
        => new()
        {
            Name = name,
            Percent = -1,
            Kind = kind,
            IsOnline = false,
            Source = source,
        };
}

/// <summary>
/// 多设备版设置。历史与续航分析由 BatteryTimeline 按设备独立保存。
/// </summary>
public sealed class BatterySettings
{
    [System.Text.Json.Serialization.JsonPropertyName("interval")]
    public int Interval { get; set; } = 30;

    [System.Text.Json.Serialization.JsonPropertyName("low_threshold")]
    public int LowThreshold { get; set; } = 20;

    [System.Text.Json.Serialization.JsonPropertyName("critical_threshold")]
    public int CriticalThreshold { get; set; } = 10;

    [System.Text.Json.Serialization.JsonPropertyName("notify_enabled")]
    public bool NotifyEnabled { get; set; } = true;

    [System.Text.Json.Serialization.JsonPropertyName("notify_cooldown_minutes")]
    public int NotifyCooldownMinutes { get; set; } = 30;

    [System.Text.Json.Serialization.JsonPropertyName("quiet_hours_enabled")]
    public bool QuietHoursEnabled { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("quiet_start_minutes")]
    public int QuietStartMinutes { get; set; } = 22 * 60;

    [System.Text.Json.Serialization.JsonPropertyName("quiet_end_minutes")]
    public int QuietEndMinutes { get; set; } = 8 * 60;

    [System.Text.Json.Serialization.JsonPropertyName("suppress_fullscreen_notifications")]
    public bool SuppressFullscreenNotifications { get; set; } = true;

    [System.Text.Json.Serialization.JsonPropertyName("notify_charge_complete")]
    public bool NotifyChargeComplete { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("tray_display_mode")]
    public string TrayDisplayMode { get; set; } = "lowest";

    [System.Text.Json.Serialization.JsonPropertyName("pinned_device_keys")]
    public List<string> PinnedDeviceKeys { get; set; } = new();

    [System.Text.Json.Serialization.JsonPropertyName("autostart")]
    public bool Autostart { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("theme_mode")]
    public string ThemeMode { get; set; } = "system";

    [JsonPropertyName("material")]
    [JsonConverter(typeof(JsonStringEnumConverter<WindowMaterial>))]
    public WindowMaterial Material { get; set; } = WindowMaterial.Acrylic;

    [System.Text.Json.Serialization.JsonPropertyName("taskbar_capsules")]
    public bool TaskbarCapsules { get; set; } = true;

    [System.Text.Json.Serialization.JsonPropertyName("adaptive_refresh_enabled")]
    public bool AdaptiveRefreshEnabled { get; set; } = true;

    [System.Text.Json.Serialization.JsonPropertyName("bluetooth_charge_state_enabled")]
    public bool BluetoothChargeStateEnabled { get; set; } = true;

    [System.Text.Json.Serialization.JsonPropertyName("usb_storage_monitor_enabled")]
    public bool UsbStorageMonitorEnabled { get; set; } = true;

    [System.Text.Json.Serialization.JsonPropertyName("capsule_position")]
    public double CapsulePosition { get; set; } = 1;

    [System.Text.Json.Serialization.JsonPropertyName("capsule_placement_version")]
    public int CapsulePlacementVersion { get; set; }

    public static string ConfigPath =>
        System.IO.Path.Combine(AppIdentity.DataDirectory, "settings.json");

    public static BatterySettings Load() => Load(ConfigPath);

    internal static BatterySettings Load(string path, bool persistMigration = true)
    {
        try
        {
            if (System.IO.File.Exists(path))
            {
                string json = System.IO.File.ReadAllText(path);
                var cfg = System.Text.Json.JsonSerializer
                    .Deserialize<BatterySettings>(json);
                if (cfg != null)
                {
                    bool migrated = cfg.NormalizeCapsulePlacement();
                    migrated |= cfg.NormalizeNotificationSettings();
                    using var document = System.Text.Json.JsonDocument.Parse(json);
                    var root = document.RootElement;
                    migrated |= root.TryGetProperty("capsule_position_mode", out _);
                    migrated |= root.TryGetProperty("enabled_sources", out _);
                    if (!root.TryGetProperty("material", out _) && root.TryGetProperty("acrylic_enabled", out var legacy))
                    {
                        cfg.Material = legacy.ValueKind == System.Text.Json.JsonValueKind.False
                            ? WindowMaterial.Solid : WindowMaterial.Acrylic;
                        migrated = true;
                    }
                    if (migrated && persistMigration) cfg.Save(path);
                    return cfg;
                }
            }
        }
        catch { }
        var defaults = new BatterySettings();
        defaults.NormalizeCapsulePlacement();
        return defaults;
    }

    internal bool NormalizeCapsulePlacement()
    {
        bool changed = false;
        if (CapsulePlacementVersion < 2)
        {
            if (Math.Abs(CapsulePosition - 0.95) < 0.02) CapsulePosition = 1;
            CapsulePlacementVersion = 2;
            changed = true;
        }
        if (!double.IsFinite(CapsulePosition) || CapsulePosition < 0 || CapsulePosition > 1)
        {
            CapsulePosition = 1;
            changed = true;
        }
        return changed;
    }

    internal bool NormalizeNotificationSettings()
    {
        bool changed = false;
        if (NotifyCooldownMinutes is < 0 or > 720)
        {
            NotifyCooldownMinutes = 30;
            changed = true;
        }
        if (QuietStartMinutes is < 0 or >= 24 * 60)
        {
            QuietStartMinutes = 22 * 60;
            changed = true;
        }
        if (QuietEndMinutes is < 0 or >= 24 * 60)
        {
            QuietEndMinutes = 8 * 60;
            changed = true;
        }
        if (TrayDisplayMode is not ("lowest" or "kind" or "alert"))
        {
            TrayDisplayMode = "lowest";
            changed = true;
        }
        if (PinnedDeviceKeys == null)
        {
            PinnedDeviceKeys = new();
            changed = true;
        }
        else
        {
            var clean = PinnedDeviceKeys
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Distinct(StringComparer.Ordinal)
                .Take(16)
                .ToList();
            if (!clean.SequenceEqual(PinnedDeviceKeys, StringComparer.Ordinal))
            {
                PinnedDeviceKeys = clean;
                changed = true;
            }
        }
        return changed;
    }

    public void Save() => Save(ConfigPath);

    internal void Save(string path)
    {
        try
        {
            NormalizeCapsulePlacement();
            System.IO.Directory.CreateDirectory(
                System.IO.Path.GetDirectoryName(path)!);
            var opt = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
            string json = System.Text.Json.JsonSerializer.Serialize(this, opt);
            // 不写 BOM：带 BOM 会让 JSON 反序列化失败
            System.IO.File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
        }
        catch { }
    }
}
