using BatteryTray.Shared;
using System.Text.RegularExpressions;

namespace BatteryTray;

using Interface = Hid.HidInterface;
using static BatteryProtocol;

internal static class ProfileReader
{
    private static int _sequence;

    internal static List<DeviceReading> Read(string source, IReadOnlyList<Interface> interfaces,
        Func<Interface, DeviceProfile, BatteryReply?>? query = null)
    {
        query ??= Query;
        var results = new List<DeviceReading>();
        var channels = interfaces.Select(d => (Device: d, Profile: DeviceProfiles.Find(d)))
            .Where(c => c.Profile != null && c.Profile.Source == source && c.Profile.Matches(c.Device));
        foreach (var group in channels.GroupBy(c => c.Profile!.Cable.HasValue ? c.Profile.Name : c.Device.Id))
        {
            var profile = group.First().Profile!;
            var candidates = group.OrderByDescending(c => c.Device.ProductId == profile.Cable)
                .ThenByDescending(c => c.Device.UsagePage == profile.Page).ToList();
            var name = candidates.Select(c => ModelName(c.Device.ProductName)).FirstOrDefault(n => n != null) ?? profile.Name;
            string key = $"usb:{source}:{group.Key}";
            var reading = DeviceReading.Offline(name, profile.Kind, profile.Name);
            reading.Key = key;
            foreach (var channel in candidates)
            {
                BatteryReply? reply;
                try { reply = query(channel.Device, profile); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                    or NotSupportedException or OperationCanceledException)
                {
                    continue;
                }
                if (reply is { Percent: -1 } && channel.Device.ProductId != profile.Cable)
                {
                    reading.Reason = profile.Protocol == CompxMouse ? OfflineReason.Sleeping : OfflineReason.Disconnected;
                    break;
                }
                if (reply is not { Percent: >= 0 and <= 100 } value) continue;
                reading.Percent = value.Percent;
                reading.IsOnline = true;
                reading.ChargeStateKnown = value.Charging.HasValue;
                reading.IsCharging = value.Charging == true;
                reading.IsEstimated = value.Estimated;
                reading.StatusText = BatteryStatusText.For(true, reading.ChargeStateKnown, reading.IsCharging);
                reading.Source = value.Estimated ? "HID++（推算）" : profile.Name;
                break;
            }
            results.Add(reading);
        }
        return results;
    }

    private static string? ModelName(string? product)
    {
        if (string.IsNullOrWhiteSpace(product)) return null;
        var name = Regex.Replace(product.Trim(), @"\s*(?:dongle|receiver|接收器)(?:[- ]L\d+)?$", "", RegexOptions.IgnoreCase);
        // A polling rate or a radio frequency is not a model number.
        var model = Regex.Replace(name, @"\b(?:[1248]k|2\.?4g(?:hz)?)\b", "", RegexOptions.IgnoreCase);
        return model.Any(char.IsDigit) ? name : null;
    }

    private static BatteryReply? Query(Interface d, DeviceProfile profile)
    {
        var protocol = profile.Protocol;
        bool cable = profile.Cable == d.ProductId;
        var command = ProfileProtocol.Request(protocol, cable, (byte)Interlocked.Increment(ref _sequence));
        using var channel = new Hid.BatteryChannel(d);

        BatteryReply? Receive(int timeout = 850)
        {
            BatteryReply? result = null;
            channel.Receive(frame =>
            {
                result = ProfileProtocol.Parse(protocol, d.ProductId, command, frame);
                return result.HasValue;
            }, timeout);
            return result;
        }

        BatteryReply? ReadFeature(int delay)
        {
            if (!channel.Send(command, feature: true)) return null;
            for (int i = 0; i < 6; i++)
            {
                Thread.Sleep(delay);
                var frame = channel.Feature(command[0]);
                if (frame != null && ProfileProtocol.Parse(protocol, d.ProductId, command, frame) is { } result)
                    return result;
            }
            return null;
        }

        switch (protocol)
        {
            case Yjx:
                if (d.ProductId == 0x4245 && channel.Send([0, 0x55, 0xED]))
                {
                    var link = channel.Receive(f => ProfileProtocol.YjxConnected(f).HasValue, 300);
                    if (link != null && ProfileProtocol.YjxConnected(link) == false) return new BatteryReply(-1, null);
                }
                if (channel.Send(command) && Receive(500) is { } yjx) return yjx;
                if (d.VendorId != 0x391D) return null;
                // Some Dragonfly receivers accept only the zero-filled form.
                command = [0, 0x55, 0x30];
                break;
            case Realtek:
                return ReadFeature(30);
            case RealtekPush:
                channel.Send(command, feature: true);
                return Receive(3000);
            case Holtek:
                return channel.Send(command, feature: true) ? Receive(1500) : null;
            case CompxKeyboard:
                foreach (bool control in new[] { false, true })
                {
                    if (!channel.Send(ProfileProtocol.KeyboardCommand(5, 1), control: control)) continue;
                    channel.Send(command, control: control);
                    channel.Send(ProfileProtocol.KeyboardCommand(0x4A, 0), control: control);
                    if (Receive() is { } keyboard) return keyboard;
                }
                return null;
            case CompxMouse:
                if (d.InputLength >= 17 && d.OutputLength >= 17)
                {
                    if (!cable && IsAsleep(channel)) return new BatteryReply(-1, null);
                    for (int i = 0; i < 2; i++)
                        if (channel.Send(command) && Receive(500) is { } mouse) return mouse;
                }
                return d.FeatureLength >= 17 ? ReadFeature(50) : null;
            case NearLink:
                command[0] = d.ProductId == 0x108C ? (byte)5 : (byte)4;
                if (channel.Send(command) && Receive(500) is { } nearLink) return nearLink;
                command[0] ^= 1;
                break;
            case G735:
                // HID++ feature 0x0104 has a dynamic index inside the F2 wrapper.
                if (!channel.Send(command)) return null;
                var feature = channel.Receive(f => f is [0xF2, 0, ..] && f.Length >= 20 &&
                    f[16] == 0 && f[17] == 0x0B && f[18] is > 0 and < 255, 1000);
                if (feature == null) return null;
                command[16] = feature[18];
                command[18] = command[19] = 0;
                break;
        }
        if (!channel.Send(command)) return null;
        var reading = Receive();
        if (reading == null || protocol != BitMouse) return reading;
        // The receiver may relay the battery command only. An unanswered charge query is unknown.
        command[1] += 8;
        command[6] = 0x0F;
        var state = channel.Send(command) ? channel.Receive(f => f is [8, 0x72, 0, _, _, 0x0F, _, <= 1, ..], 220) : null;
        return reading.Value with { Charging = state == null ? null : state[7] == 1 };
    }

    private static bool IsAsleep(Hid.BatteryChannel channel)
    {
        byte[] status = new byte[17];
        status[0] = 8;
        status[1] = 3;
        status[16] = 0x4A;
        for (int i = 0; i < 2; i++)
        {
            if (!channel.Send(status)) return false;
            var answer = channel.Receive(f => f.Length >= 17 && f[0] == 8 && f[1] == 3 && f[6] <= 1 &&
                !f.AsSpan(0, 17).SequenceEqual(status) && ProfileProtocol.Checksum(f.AsSpan(0, 17)) == 0x55, 180);
            if (answer == null || answer[6] != 0) return false;
        }
        return true;
    }
}
