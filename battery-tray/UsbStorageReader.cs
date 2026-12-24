using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace BatteryTray;

/// <summary>
/// PDH 一轮格式化后的绝对计数器值，按物理盘号索引。PDH 已完成速率与平均值换算。
/// </summary>
internal sealed record PdhMetricSnapshot(
    bool Succeeded,
    IReadOnlyDictionary<int, double> ReadBytesPerSecond,
    IReadOnlyDictionary<int, double> WriteBytesPerSecond,
    IReadOnlyDictionary<int, double> ReadIops,
    IReadOnlyDictionary<int, double> WriteIops,
    IReadOnlyDictionary<int, double> ReadSecondsPerOperation,
    IReadOnlyDictionary<int, double> WriteSecondsPerOperation,
    IReadOnlyDictionary<int, double> QueueDepth,
    string? Error)
{
    internal static PdhMetricSnapshot Empty() =>
        new(true,
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            null);

    internal static PdhMetricSnapshot Failure(string error) =>
        new(false,
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            new Dictionary<int, double>(),
            error);
}

/// <summary>
/// 将 PDH 计数器值映射到已确认的 USB 物理盘，并完成单位和无效值整理。
/// 该层不调用系统 API，便于用合成数据检查单位换算和首轮采样规则。
/// </summary>
internal static class UsbStorageMetricMapper
{
    internal static List<UsbDiskReading> Map(
        IReadOnlyList<UsbDiskInfo> disks,
        PdhMetricSnapshot metrics,
        IReadOnlySet<int>? readyDeviceNumbers,
        DateTimeOffset sampledAt)
    {
        var readings = new List<UsbDiskReading>(disks.Count);
        foreach (var disk in disks)
        {
            int number = disk.DeviceNumber;
            if (!metrics.Succeeded)
            {
                readings.Add(new UsbDiskReading
                {
                    Disk = disk,
                    SampledAt = sampledAt,
                    Error = metrics.Error ?? "PDH 采样失败",
                });
                continue;
            }

            double readBytes = 0;
            double writeBytes = 0;
            double readIops = 0;
            double writeIops = 0;
            double readSeconds = 0;
            double writeSeconds = 0;
            double queueDepth = 0;
            bool hasValues =
                metrics.ReadBytesPerSecond.TryGetValue(number, out readBytes) &&
                metrics.WriteBytesPerSecond.TryGetValue(number, out writeBytes) &&
                metrics.ReadIops.TryGetValue(number, out readIops) &&
                metrics.WriteIops.TryGetValue(number, out writeIops) &&
                metrics.ReadSecondsPerOperation.TryGetValue(number, out readSeconds) &&
                metrics.WriteSecondsPerOperation.TryGetValue(number, out writeSeconds) &&
                metrics.QueueDepth.TryGetValue(number, out queueDepth);

            if (!hasValues)
            {
                if (readyDeviceNumbers?.Contains(number) != true)
                {
                    readings.Add(new UsbDiskReading
                    {
                        Disk = disk,
                        SampledAt = sampledAt,
                    });
                    continue;
                }

                readings.Add(new UsbDiskReading
                {
                    Disk = disk,
                    SampledAt = sampledAt,
                    Error = $"未找到 PhysicalDisk {number} 的完整性能计数器实例",
                });
                continue;
            }

            bool hasRates = readyDeviceNumbers?.Contains(number) == true;
            readings.Add(new UsbDiskReading
            {
                Disk = disk,
                HasRates = hasRates,
                ReadBytesPerSecond = hasRates ? NonNegative(readBytes) : 0,
                WriteBytesPerSecond = hasRates ? NonNegative(writeBytes) : 0,
                ReadIops = hasRates ? NonNegative(readIops) : 0,
                WriteIops = hasRates ? NonNegative(writeIops) : 0,
                ReadLatencyMs = hasRates ? SecondsToMilliseconds(readSeconds) : 0,
                WriteLatencyMs = hasRates ? SecondsToMilliseconds(writeSeconds) : 0,
                QueueDepth = NonNegative(queueDepth),
                SampledAt = sampledAt,
            });
        }

        return readings;
    }

    private static double NonNegative(double value) =>
        double.IsFinite(value) ? Math.Max(0, value) : 0;

    private static double SecondsToMilliseconds(double seconds) =>
        NonNegative(seconds) * 1000.0;
}

/// <summary>
/// 发现 USB 物理盘，并通过系统 PhysicalDisk 性能计数器取得每秒活动数据。
/// 每个监视会话第一次看到的盘只建立基线，下一次采样才返回速率。
/// </summary>
internal sealed class UsbStorageReader : IDisposable
{
    internal const int PhysicalDriveCount = 64;

    private readonly object _sync = new();
    private readonly UsbStoragePdhSession _pdh = new();
    private readonly Dictionary<int, int> _lastSeenSequence = new();
    private int _session;
    private int _lastSampleSession = -1;
    private int _sampleSequence;
    private bool _disposed;

    public UsbStorageSnapshot Read()
    {
        lock (_sync)
        {
            var sampledAt = DateTimeOffset.Now;
            if (_disposed)
            {
                return new UsbStorageSnapshot
                {
                    SampledAt = sampledAt,
                    Error = "USB 存储读取器已释放",
                };
            }

            var disks = DiscoverUsbDisks();

            int session = Volatile.Read(ref _session);
            if (session != _lastSampleSession)
            {
                _lastSampleSession = session;
                _sampleSequence = 0;
                _lastSeenSequence.Clear();
            }

            _sampleSequence++;
            var currentNumbers = disks.Select(d => d.DeviceNumber).ToHashSet();
            foreach (int number in _lastSeenSequence.Keys.Where(n => !currentNumbers.Contains(n)).ToArray())
                _lastSeenSequence.Remove(number);

            var ready = new HashSet<int>();
            foreach (var disk in disks)
            {
                if (_lastSeenSequence.ContainsKey(disk.DeviceNumber)) ready.Add(disk.DeviceNumber);
                _lastSeenSequence[disk.DeviceNumber] = _sampleSequence;
            }

            var metrics = _pdh.Collect(ready.Count > 0);
            var readings = UsbStorageMetricMapper.Map(disks, metrics, ready, sampledAt);
            return new UsbStorageSnapshot
            {
                SampledAt = sampledAt,
                Disks = readings,
                Error = metrics.Succeeded ? null : metrics.Error,
            };
        }
    }

    /// <summary>开始新的可见会话，下一次样本重新建立 PDH 基线。</summary>
    public void ResetBaseline() => Interlocked.Increment(ref _session);

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _pdh.Dispose();
        }
    }

    internal static List<UsbDiskInfo> DiscoverUsbDisks()
    {
        var disks = new List<UsbDiskInfo>();
        for (int number = 0; number < PhysicalDriveCount; number++)
        {
            string path = $@"\\.\PhysicalDrive{number}";
            using var handle = UsbStorageNative.CreateFileW(
                path,
                0,
                UsbStorageNative.FileShareRead | UsbStorageNative.FileShareWrite,
                IntPtr.Zero,
                UsbStorageNative.OpenExisting,
                0,
                IntPtr.Zero);
            if (handle.IsInvalid) continue;

            var query = new UsbStorageNative.StoragePropertyQuery
            {
                PropertyId = UsbStorageNative.StorageDeviceProperty,
                QueryType = UsbStorageNative.PropertyStandardQuery,
            };
            var buffer = new byte[UsbStorageNative.DescriptorBufferSize];
            if (!UsbStorageNative.DeviceIoControl(
                    handle,
                    UsbStorageNative.IoctlStorageQueryProperty,
                    ref query,
                    (uint)Marshal.SizeOf<UsbStorageNative.StoragePropertyQuery>(),
                    buffer,
                    (uint)buffer.Length,
                    out uint returned,
                    IntPtr.Zero))
            {
                continue;
            }

            if (returned > int.MaxValue ||
                !TryParseDescriptor(buffer, (int)returned, number, out var disk, out uint busType) ||
                busType != UsbStorageNative.BusTypeUsb)
            {
                continue;
            }

            disks.Add(disk);
        }

        return disks;
    }

    internal static bool TryParseDescriptor(
        byte[] buffer,
        int bytesReturned,
        int deviceNumber,
        out UsbDiskInfo disk,
        out uint busType) =>
        TryParseDescriptor(buffer.AsSpan(), bytesReturned, deviceNumber, out disk, out busType);

    internal static bool TryParseDescriptor(
        ReadOnlySpan<byte> buffer,
        int bytesReturned,
        int deviceNumber,
        out UsbDiskInfo disk,
        out uint busType)
    {
        disk = new UsbDiskInfo();
        busType = 0;
        const int minimumSize = 36;
        if (bytesReturned < minimumSize || bytesReturned > buffer.Length) return false;

        uint declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(4, 4));
        if (declaredSize < minimumSize || declaredSize > bytesReturned) return false;

        bool removable = buffer[10] != 0;
        uint vendorOffset = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(12, 4));
        uint productOffset = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(16, 4));
        uint revisionOffset = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(20, 4));
        uint serialOffset = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(24, 4));
        busType = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(28, 4));

        string vendor = ReadAsciiNullTerminated(buffer, bytesReturned, vendorOffset);
        string product = ReadAsciiNullTerminated(buffer, bytesReturned, productOffset);
        string revision = ReadAsciiNullTerminated(buffer, bytesReturned, revisionOffset);
        string serial = ReadAsciiNullTerminated(buffer, bytesReturned, serialOffset);

        string name = string.Join(" ", new[] { vendor, product }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (string.IsNullOrWhiteSpace(name)) name = $"USB 存储 {deviceNumber}";

        string key = !string.IsNullOrWhiteSpace(serial)
            ? $"usb-disk:{serial}"
            : $"usb-disk:{NormalizeKeyPart(vendor)}:{NormalizeKeyPart(product)}:{deviceNumber}";

        disk = new UsbDiskInfo
        {
            DeviceNumber = deviceNumber,
            Key = key,
            Name = name,
            VendorId = vendor,
            ProductId = product,
            Revision = revision,
            SerialNumber = serial,
            RemovableMedia = removable,
        };
        return true;
    }

    internal static bool TryParsePhysicalDiskNumber(string? instanceName, out int deviceNumber)
    {
        deviceNumber = -1;
        if (string.IsNullOrWhiteSpace(instanceName)) return false;

        ReadOnlySpan<char> name = instanceName.AsSpan().TrimStart();
        int separator = name.IndexOf(' ');
        ReadOnlySpan<char> numberPart = separator >= 0 ? name.Slice(0, separator) : name;
        if (!int.TryParse(numberPart, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed)) return false;
        deviceNumber = parsed;
        return true;
    }

    private static string ReadAsciiNullTerminated(ReadOnlySpan<byte> buffer, int bytesReturned, uint offset)
    {
        if (offset == 0 || offset >= (uint)bytesReturned) return "";
        int start = (int)offset;
        int end = start;
        while (end < bytesReturned && buffer[end] != 0) end++;
        return Encoding.ASCII.GetString(buffer.Slice(start, end - start)).Trim();
    }

    private static string NormalizeKeyPart(string value) =>
        string.IsNullOrWhiteSpace(value) ? "unknown" : value.Replace(' ', '-');
}

internal sealed class UsbStoragePdhSession : IDisposable
{
    private const string ReadBytesPath = @"\PhysicalDisk(*)\Disk Read Bytes/sec";
    private const string WriteBytesPath = @"\PhysicalDisk(*)\Disk Write Bytes/sec";
    private const string ReadIopsPath = @"\PhysicalDisk(*)\Disk Reads/sec";
    private const string WriteIopsPath = @"\PhysicalDisk(*)\Disk Writes/sec";
    private const string ReadLatencyPath = @"\PhysicalDisk(*)\Avg. Disk sec/Read";
    private const string WriteLatencyPath = @"\PhysicalDisk(*)\Avg. Disk sec/Write";
    private const string QueueDepthPath = @"\PhysicalDisk(*)\Current Disk Queue Length";
    private static readonly string[] CounterPaths =
    [
        ReadBytesPath,
        WriteBytesPath,
        ReadIopsPath,
        WriteIopsPath,
        ReadLatencyPath,
        WriteLatencyPath,
        QueueDepthPath,
    ];

    private readonly IntPtr[] _counters = new IntPtr[CounterPaths.Length];
    private IntPtr _query;
    private string? _initializationError;
    private bool _disposed;

    public UsbStoragePdhSession()
    {
        uint status = UsbStorageNative.PdhOpenQueryW(null, IntPtr.Zero, out _query);
        if (status != 0)
        {
            _query = IntPtr.Zero;
            _initializationError = $"PdhOpenQuery 失败: 0x{status:X8}";
            return;
        }

        for (int i = 0; i < CounterPaths.Length; i++)
        {
            status = UsbStorageNative.PdhAddEnglishCounterW(
                _query, CounterPaths[i], IntPtr.Zero, out _counters[i]);
            if (status != 0)
            {
                _initializationError = $"PdhAddEnglishCounter 失败: 0x{status:X8} ({CounterPaths[i]})";
                UsbStorageNative.PdhCloseQuery(_query);
                _query = IntPtr.Zero;
                return;
            }
        }
    }

    public PdhMetricSnapshot Collect(bool includeValues = true)
    {
        if (_disposed) return PdhMetricSnapshot.Failure("PDH 会话已释放");
        if (_initializationError != null) return PdhMetricSnapshot.Failure(_initializationError);

        uint status = UsbStorageNative.PdhCollectQueryData(_query);
        if (status != 0) return PdhMetricSnapshot.Failure($"PdhCollectQueryData 失败: 0x{status:X8}");
        if (!includeValues) return PdhMetricSnapshot.Empty();

        var result = new Dictionary<int, double>[CounterPaths.Length];
        for (int i = 0; i < _counters.Length; i++)
        {
            if (!TryReadCounter(_counters[i], out result[i], out string? error))
                return PdhMetricSnapshot.Failure(error ?? $"无法读取 PDH 计数器: {CounterPaths[i]}");
        }

        return new PdhMetricSnapshot(
            true,
            result[0],
            result[1],
            result[2],
            result[3],
            result[4],
            result[5],
            result[6],
            null);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_query != IntPtr.Zero)
        {
            UsbStorageNative.PdhCloseQuery(_query);
            _query = IntPtr.Zero;
        }
    }

    private static bool TryReadCounter(
        IntPtr counter,
        out Dictionary<int, double> values,
        out string? error)
    {
        values = new Dictionary<int, double>();
        error = null;

        uint bufferSize = 0;
        uint itemCount = 0;
        uint status = UsbStorageNative.PdhGetFormattedCounterArrayW(
            counter, UsbStorageNative.PdhFmtDouble, ref bufferSize, ref itemCount, IntPtr.Zero);
        if (status == 0 && bufferSize == 0) return true;
        if (status != UsbStorageNative.PdhMoreData)
        {
            error = $"PdhGetFormattedCounterArray 失败: 0x{status:X8}";
            return false;
        }

        const uint maximumBufferSize = 16 * 1024 * 1024;
        int itemSize = Marshal.SizeOf<UsbStorageNative.PdhCounterValueItem>();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (bufferSize == 0 || bufferSize > maximumBufferSize)
            {
                error = $"PDH 数组缓冲区大小异常: {bufferSize}";
                return false;
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)bufferSize);
            try
            {
                uint actualCount = itemCount;
                status = UsbStorageNative.PdhGetFormattedCounterArrayW(
                    counter, UsbStorageNative.PdhFmtDouble, ref bufferSize, ref actualCount, buffer);
                if (status == UsbStorageNative.PdhMoreData)
                {
                    itemCount = actualCount;
                    continue;
                }
                if (status != 0)
                {
                    error = $"PdhGetFormattedCounterArray 失败: 0x{status:X8}";
                    return false;
                }

                if (actualCount > 0 && (long)actualCount * itemSize > bufferSize)
                {
                    error = "PDH 数组返回长度与项数不一致";
                    return false;
                }

                for (int index = 0; index < actualCount; index++)
                {
                    var item = Marshal.PtrToStructure<UsbStorageNative.PdhCounterValueItem>(
                        IntPtr.Add(buffer, index * itemSize));
                    if (item.CStatus is not (UsbStorageNative.PdhCStatusValidData or UsbStorageNative.PdhCStatusNewData))
                        continue;
                    if (!double.IsFinite(item.DoubleValue)) continue;

                    string? instanceName = Marshal.PtrToStringUni(item.Name);
                    if (UsbStorageReader.TryParsePhysicalDiskNumber(instanceName, out int deviceNumber))
                        values[deviceNumber] = item.DoubleValue;
                }

                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        error = "PDH 数组在读取期间持续变化";
        return false;
    }
}
