using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using BatteryTray.Shared;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace BatteryTray;

/// <summary>已配对的低功耗蓝牙设备，读取标准 Battery Service (180F) 的 Battery Level (2A19)。</summary>
internal sealed class BluetoothBatteryProvider : IBatteryProvider
{
    internal const string KeyPrefix = "ble:";
    private const string ConnectedProperty = "System.Devices.Aep.IsConnected";
    public string Id => "bluetooth";
    public string DisplayName => "蓝牙 GATT";

    internal sealed record Endpoint(string Id, string Name, bool Connected);
    internal readonly record struct Level(int Percent, DeviceKind Kind);

    public List<DeviceReading> Read(IReadOnlyList<Hid.HidInterface> interfaces)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var token = timeout.Token;
        try
        {
            // 命令行和单独打开的详情窗口也可能从 STA 同步调用此入口。
            return Task.Run(() => PollAsync(token)).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        }
        catch (Exception) { return []; } // 蓝牙被禁用、权限受限或枚举超时。
    }

    private static async Task<List<DeviceReading>> PollAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063)) return [];
        string selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
        var devices = await DeviceInformation.FindAllAsync(selector, [ConnectedProperty],
            DeviceInformationKind.AssociationEndpoint).AsTask(token).WaitAsync(token);
        var endpoints = devices.Select(d => new Endpoint(d.Id, d.Name,
            d.Properties.TryGetValue(ConnectedProperty, out var connected) && connected is true));
        return await ReadPairedAsync(endpoints, ReadLevelAsync, token);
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
                reading.StatusText = BatteryStatusText.ChargeUnknown;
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

    [SupportedOSPlatform("windows10.0.15063")]
    private static async Task<Level?> ReadLevelAsync(Endpoint endpoint, CancellationToken token)
    {
        using var device = await BluetoothLEDevice.FromIdAsync(endpoint.Id).AsTask(token);
        if (device?.ConnectionStatus != BluetoothConnectionStatus.Connected) return null;
        var result = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery).AsTask(token);
        var services = result.Services;
        try
        {
            if (result.Status != GattCommunicationStatus.Success) return null;
            int lowest = 101;
            foreach (var service in services)
            {
                var levels = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel).AsTask(token);
                if (levels.Status != GattCommunicationStatus.Success) continue;
                foreach (var characteristic in levels.Characteristics)
                {
                    if (!characteristic.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Read)) continue;
                    var value = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
                    if (value.Status != GattCommunicationStatus.Success || value.Value is not { Length: 1 }) continue;
                    using var reader = DataReader.FromBuffer(value.Value);
                    lowest = Math.Min(lowest, (int)reader.ReadByte());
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
            return new Level(lowest, kind);
        }
        finally
        {
            foreach (var service in services) service.Dispose();
        }
    }

}
