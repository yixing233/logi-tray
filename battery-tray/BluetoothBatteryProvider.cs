using System.Security.Cryptography;
using System.Text;
using BatteryTray.Shared;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace BatteryTray;

/// <summary>已配对的低功耗蓝牙设备，读取 Battery Service (180F) 的电量和充电状态。</summary>
internal sealed class BluetoothBatteryProvider : IBatteryProvider
{
    internal const string KeyPrefix = "ble:";
    private const string ConnectedProperty = "System.Devices.Aep.IsConnected";
    internal const int MaxConcurrentReads = 4;
    private static readonly TimeSpan PollTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan DefaultDeviceReadTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SuccessCacheTtl = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FailureCacheTtl = TimeSpan.FromSeconds(1);
    private static readonly Guid BatteryPowerStateUuid =
        Guid.Parse("00002a1a-0000-1000-8000-00805f9b34fb");
    private static readonly SemaphoreSlim GattSlots =
        new(MaxConcurrentReads, MaxConcurrentReads);
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, CacheEntry> _cache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _clock;
    private readonly TimeSpan _deviceReadTimeout;
    private bool _chargeStateEnabled = true;
    private long _chargeStateGeneration;
    public string Id => "bluetooth";
    public string DisplayName => "蓝牙 GATT";

    internal sealed record Endpoint(string Id, string Name, bool Connected);
    internal readonly record struct Level(int Percent, DeviceKind Kind,
        bool? Charging = null, DateTime? ObservedAt = null);
    private readonly record struct CacheEntry(Level? Value, long StoredAt, long Generation);

    internal BluetoothBatteryProvider(TimeProvider? clock = null, TimeSpan? deviceReadTimeout = null)
    {
        _clock = clock ?? TimeProvider.System;
        _deviceReadTimeout = deviceReadTimeout ?? DefaultDeviceReadTimeout;
        if (_deviceReadTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(deviceReadTimeout));
    }

    internal void SetChargeStateEnabled(bool enabled)
    {
        lock (_cacheLock)
        {
            if (_chargeStateEnabled == enabled) return;
            _chargeStateEnabled = enabled;
            _chargeStateGeneration++;
            _cache.Clear();
        }
    }

    public List<DeviceReading> Read(IReadOnlyList<Hid.HidInterface> interfaces)
    {
        using var timeout = new CancellationTokenSource(PollTimeout);
        var token = timeout.Token;
        try
        {
            // 命令行和单独打开的详情窗口也可能从 STA 同步调用此入口。
            return Task.Run(() => PollAsync(token)).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        catch (Exception) { return []; } // 蓝牙被禁用、权限受限或枚举超时。
    }

    private async Task<List<DeviceReading>> PollAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063)) return [];
        string selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
        var devices = await DeviceInformation.FindAllAsync(selector, [ConnectedProperty],
            DeviceInformationKind.AssociationEndpoint).AsTask(token).WaitAsync(token);
        var endpoints = devices.Select(d => new Endpoint(d.Id, d.Name,
            d.Properties.TryGetValue(ConnectedProperty, out var connected) && connected is true)).ToList();
        PruneCache(endpoints);
        return await ReadPairedAsync(endpoints, ReadEndpointAsync, token);
    }

    internal static async Task<List<DeviceReading>> ReadPairedAsync(IEnumerable<Endpoint> paired,
        Func<Endpoint, CancellationToken, Task<Level?>> read, CancellationToken token)
    {
        var devices = paired.DistinctBy(d => d.Id, StringComparer.OrdinalIgnoreCase).ToList();
        var tasks = devices.Select(TryReadAsync).ToArray();
        try { await Task.WhenAll(tasks).WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { /* 个别设备超时也保留其它已完成的读数。 */ }

        var results = new List<DeviceReading>();
        for (int i = 0; i < devices.Count; i++)
        {
            var device = devices[i];
            string name = string.IsNullOrWhiteSpace(device.Name) ? "蓝牙设备" : device.Name.Trim();
            var reading = DeviceReading.Offline(name, DeviceKindResolver.FromName(name), "蓝牙 GATT");
            // 同名设备共存时，使用 Windows 配对标识的摘要作为历史键。
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(device.Id.ToUpperInvariant()));
            reading.Key = KeyPrefix + Convert.ToHexString(hash.AsSpan(0, 16));
            reading.ChargeStateKnown = false;
            if (!device.Connected) reading.Reason = OfflineReason.Disconnected;
            if (tasks[i].IsCompletedSuccessfully && tasks[i].Result is { Percent: >= 0 and <= 100 } level)
            {
                reading.IsOnline = true;
                reading.Percent = level.Percent;
                if (level.Kind != DeviceKind.Other) reading.Kind = level.Kind;
                reading.IsCharging = level.Charging == true;
                reading.ChargeStateKnown = level.Charging.HasValue;
                reading.StatusText = BatteryStatusText.For(
                    true, reading.ChargeStateKnown, reading.IsCharging);
                if (level.ObservedAt is { } observedAt) reading.UpdatedAt = observedAt;
            }
            results.Add(reading);
        }
        return results;

        async Task<Level?> TryReadAsync(Endpoint endpoint)
        {
            if (!endpoint.Connected || token.IsCancellationRequested) return null;
            try { return await read(endpoint, token).ConfigureAwait(false); }
            catch (Exception) { return null; } // 设备可能在枚举后断开。
        }
    }

    private void PruneCache(IReadOnlyCollection<Endpoint> endpoints)
    {
        var active = endpoints
            .Where(e => e.Connected)
            .Select(e => e.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (_cacheLock)
        {
            foreach (var id in _cache.Keys.Where(id => !active.Contains(id)).ToList())
                _cache.Remove(id);
        }
    }

    private Task<Level?> ReadEndpointAsync(Endpoint endpoint, CancellationToken token)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063))
            return Task.FromResult<Level?>(null);
        bool readChargeState;
        long generation;
        lock (_cacheLock)
        {
            readChargeState = _chargeStateEnabled;
            generation = _chargeStateGeneration;
        }
        return ReadCachedAsync(endpoint.Id,
            readToken => ReadLevelAsync(endpoint, readToken, readChargeState), token, generation);
    }

    internal async Task<Level?> ReadCachedAsync(string id,
        Func<CancellationToken, Task<Level?>> read, CancellationToken roundToken,
        long? expectedGeneration = null)
    {
        long generation;
        lock (_cacheLock) generation = expectedGeneration ?? _chargeStateGeneration;
        if (TryGetCache(id, generation, out var cachedLevel)) return cachedLevel;

        await GattSlots.WaitAsync(roundToken).ConfigureAwait(false);
        try
        {
            if (TryGetCache(id, generation, out cachedLevel)) return cachedLevel;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(roundToken);
            timeout.CancelAfter(_deviceReadTimeout);
            Level? level;
            try
            {
                level = await read(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(false);
                if (level is { Percent: < 0 or > 100 }) level = null;
            }
            catch (OperationCanceledException) when (roundToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                level = null;
            }

            StoreCache(id, level, generation);
            return level;
        }
        finally
        {
            GattSlots.Release();
        }
    }

    private bool TryGetCache(string id, long generation, out Level? level)
    {
        lock (_cacheLock)
        {
            if (_chargeStateGeneration == generation && _cache.TryGetValue(id, out var entry) &&
                entry.Generation == generation)
            {
                var ttl = entry.Value.HasValue ? SuccessCacheTtl : FailureCacheTtl;
                if (_clock.GetElapsedTime(entry.StoredAt) < ttl)
                {
                    level = entry.Value;
                    return true;
                }
                _cache.Remove(id);
            }
        }
        level = null;
        return false;
    }

    private void StoreCache(string id, Level? level, long generation)
    {
        lock (_cacheLock)
        {
            if (_chargeStateGeneration == generation)
                _cache[id] = new CacheEntry(level, _clock.GetTimestamp(), generation);
        }
    }

    internal static bool? ParseChargingState(ReadOnlySpan<byte> value)
        => value.Length != 1
            ? null
            : ((value[0] >> 4) & 0x03) switch
            {
                2 => true,
                1 => false,
                _ => null,
            };

    private static async Task<Level?> ReadLevelAsync(Endpoint endpoint, CancellationToken token,
        bool readChargeState)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063)) return null;
        using var device = await BluetoothLEDevice.FromIdAsync(endpoint.Id).AsTask(token);
        if (device?.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
        var result = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery).AsTask(token);
        var services = result.Services;
        try
        {
            if (result.Status != GattCommunicationStatus.Success) return null;
            int lowest = 101;
            bool? charging = null;
            foreach (var service in services)
            {
                var characteristics = await service
                    .GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(token);
                if (characteristics.Status != GattCommunicationStatus.Success) continue;

                int? serviceLowest = null;
                foreach (var characteristic in characteristics.Characteristics)
                {
                    if (characteristic.Uuid != GattCharacteristicUuids.BatteryLevel) continue;
                    if (!characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read)) continue;
                    var value = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
                    if (value.Status != GattCommunicationStatus.Success || value.Value is not { Length: 1 }) continue;
                    using var reader = DataReader.FromBuffer(value.Value);
                    int percent = reader.ReadByte();
                    if (percent <= 100)
                        serviceLowest = Math.Min(serviceLowest ?? 101, percent);
                }
                if (serviceLowest is not int servicePercent) continue;

                bool? serviceCharging = null;
                foreach (var characteristic in characteristics.Characteristics)
                {
                    if (!readChargeState) break;
                    if (characteristic.Uuid != BatteryPowerStateUuid) continue;
                    if (!characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read)) continue;
                    try
                    {
                        var value = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
                        if (value.Status != GattCommunicationStatus.Success || value.Value is not { Length: 1 }) continue;
                        using var reader = DataReader.FromBuffer(value.Value);
                        serviceCharging = ParseChargingState([reader.ReadByte()]);
                        break;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch
                    {
                        break;
                    }
                }

                if (servicePercent < lowest ||
                    (servicePercent == lowest && !charging.HasValue && serviceCharging.HasValue))
                {
                    lowest = servicePercent;
                    charging = serviceCharging;
                }
            }
            if (lowest > 100 || device.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
            var appearance = device.Appearance;
            var kind = DeviceKind.Other;
            if (appearance.Category == BluetoothLEAppearanceCategories.HumanInterfaceDevice)
            {
                if (appearance.SubCategory == BluetoothLEAppearanceSubcategories.Mouse) kind = DeviceKind.Mouse;
                if (appearance.SubCategory == BluetoothLEAppearanceSubcategories.Keyboard) kind = DeviceKind.Keyboard;
            }
            return new Level(lowest, kind, charging, DateTime.Now);
        }
        finally
        {
            foreach (var service in services) service.Dispose();
        }
    }

}
