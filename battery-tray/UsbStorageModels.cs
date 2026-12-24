using System;
using System.Collections.Generic;

namespace BatteryTray;

/// <summary>
/// 一块通过 USB bus 连接的物理磁盘的稳定描述信息。
/// </summary>
public sealed class UsbDiskInfo
{
    public int DeviceNumber { get; init; }

    /// <summary>优先由序列号构成，用于在盘符和刷新顺序变化时保持设备身份。</summary>
    public string Key { get; init; } = "";

    public string Name { get; init; } = "";
    public string VendorId { get; init; } = "";
    public string ProductId { get; init; } = "";
    public string Revision { get; init; } = "";
    public string SerialNumber { get; init; } = "";
    public bool RemovableMedia { get; init; }
}

/// <summary>
/// 一块 USB 物理盘在当前时刻的活动数据。
/// </summary>
public sealed class UsbDiskReading
{
    public UsbDiskInfo Disk { get; init; } = new();

    public bool HasRates { get; init; }
    public double ReadBytesPerSecond { get; init; }
    public double WriteBytesPerSecond { get; init; }
    public double ReadIops { get; init; }
    public double WriteIops { get; init; }
    public double ReadLatencyMs { get; init; }
    public double WriteLatencyMs { get; init; }
    public double QueueDepth { get; init; }
    public DateTimeOffset SampledAt { get; init; }
    public string? Error { get; init; }
}

/// <summary>
/// 一轮 USB 存储采样结果。单盘采集失败通过 <see cref="UsbDiskReading.Error"/> 返回。
/// </summary>
public sealed class UsbStorageSnapshot
{
    public DateTimeOffset SampledAt { get; init; }
    public IReadOnlyList<UsbDiskReading> Disks { get; init; } = Array.Empty<UsbDiskReading>();
    public string? Error { get; init; }
}
