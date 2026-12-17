using System.Text.RegularExpressions;

namespace BatteryTray;

/// <summary>型号名称只作回退，未知型号保留通用设备类型。</summary>
internal static class DeviceKindResolver
{
    internal static DeviceKind FromName(string name)
    {
        string n = name.ToLowerInvariant();
        if (n.Contains("耳机") || n.Contains("headset") || n.Contains("headphone") ||
            n.Contains("buds") || n.Contains("airpods")) return DeviceKind.Headset;
        if (n.Contains("键盘") || n.Contains("keyboard") || n.Contains("kbd") ||
            Regex.IsMatch(n, @"\b(mx keys|mx mechanical|pop keys|craft|ergo k\d+|k\d{3,4}|g(?:515|613|715|813|815|913|915)|pro x tkl|z87)\b"))
            return DeviceKind.Keyboard;
        if (n.Contains("鼠标") || n.Contains("mouse") ||
            Regex.IsMatch(n, @"\b(mx master|mx anywhere|mx vertical|mx ergo|lift|g(?:102|103|203|204|304|305|309|403|502|602|603|604|703|705|900|903)|pro x (?:wireless|superlight)|mad r|r1|f1|f2|x1|a9|dragonfly|falcon)\b"))
            return DeviceKind.Mouse;
        return DeviceKind.Other;
    }

    // HID++ 2.0 DEVICE_NAME (0x0005), getDeviceType (function 2).
    internal static DeviceKind FromHidpp(int type, string name) => type switch
    {
        0 or 2 => DeviceKind.Keyboard,
        3 or 4 or 5 => DeviceKind.Mouse,
        >= 0 => DeviceKind.Other,
        _ => FromName(name)
    };

    internal static DeviceKind FromHid(IEnumerable<Hid.HidInterface> interfaces, string name)
    {
        var kinds = interfaces.Where(d => d.UsagePage == 1).Select(d => d.Usage switch
        {
            1 or 2 => DeviceKind.Mouse,
            6 or 7 => DeviceKind.Keyboard,
            _ => DeviceKind.Other
        }).Where(k => k != DeviceKind.Other).Distinct().ToList();
        return kinds.Count == 1 ? kinds[0] : FromName(name);
    }
}
