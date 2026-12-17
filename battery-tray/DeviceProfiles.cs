namespace BatteryTray;

using Interface = Hid.HidInterface;

// Matching data: battery-hub/battery-hub @ 380f3ff, Fan4Metal/mouse_tray @ 65ec0db.
// A vendor can ship several incompatible controllers. Match the collection as well as the USB ID.
internal enum BatteryProtocol
{
    CompxMouse, CompxKeyboard, BitMouse, NearLink, Holtek, VgnMouse, VgnKeyboard, VgnKing, Yjx,
    MchoseHeadset, McHeadset, Realtek, RealtekPush, MchoseMouse, MchoseKeyboard, Qhw,
    G533, G535, G733, G933, GPro, GProX2, G325, G735
}

internal sealed record DeviceProfile(string Source, string Name, DeviceKind Kind, BatteryProtocol Protocol,
    ushort Page, ushort? Usage, ushort? AlternatePage = null, ushort? Cable = null)
{
    internal bool Matches(Interface d) =>
        ((d.UsagePage == Page || d.UsagePage == AlternatePage) && (Usage == null || d.Usage == Usage)) ||
        // G535 also exposes the same command through its interface 3 media collection.
        (Protocol == BatteryProtocol.G535 && d.UsagePage == 0x0C && d.Usage == 1 &&
            d.Path.Contains("&mi_03", StringComparison.OrdinalIgnoreCase));
}

internal static class DeviceProfiles
{
    private static readonly Dictionary<(ushort, ushort), DeviceProfile> Models = new();

    static DeviceProfiles()
    {
        void Add(ushort vendor, DeviceProfile model, params ushort[] products)
        {
            foreach (ushort pid in products) Models.Add((vendor, pid), model);
        }

        void Mouse(ushort vendor, string name, ushort receiver, ushort cable) =>
            Add(vendor, new("atk", name, DeviceKind.Mouse, BatteryProtocol.CompxMouse, 0xFF02, 2, Cable: cable), receiver, cable);

        Mouse(0x373B, "ATK F1 Ultimate", 0x1031, 0x102E);
        Mouse(0x373B, "ATK A9 Ultimate", 0x11D9, 0x11B6);
        Mouse(0x373B, "VXE MAD R", 0x104D, 0x103F);
        Mouse(0x373B, "VXE MAD R Major Plus", 0x1040, 0x104C);
        Mouse(0x3554, "VXE R1 Pro / Pro Max", 0xF58A, 0xF58C);
        Mouse(0x3554, "VXE R1 SE+", 0xF58E, 0xF58F);
        Add(0x373B, Models[(0x3554, 0xF58E)], 0x1085);
        Mouse(0x3554, "VGN F1 Pro", 0xF503, 0xF502);
        Mouse(0x3554, "VGN F2 Pro Max", 0xFB3E, 0xFB3D);
        Mouse(0x391D, "VGN Dragonfly 3 MasterGT", 0x1A1A, 0x101D);
        Add(0x391D, new("atk", "VGN 鼠标", DeviceKind.Mouse, BatteryProtocol.CompxMouse, 0xFF02, 2),
            0x1005, 0x1A05, 0x1032, 0x102D, 0x1034, 0x1A2F, 0x1035, 0x1A30, 0x1036, 0x1A31, 0x1038, 0x1A32, 0x1039, 0x1A33);
        Add(0x373B, new("atk", "ATK Zero", DeviceKind.Mouse, BatteryProtocol.BitMouse, 0xFF05, 1, Cable: 0x1154),
            0x1155, 0x124F, 0x1154);
        Add(0x373B, new("atk", "ATK X1 NearLink", DeviceKind.Mouse, BatteryProtocol.NearLink, 0xFFB2, null, 0xFFB1), 0x108C, 0x108B);
        Add(0x373B, new("atk", "ATK A9 Ultimate NearLink", DeviceKind.Mouse, BatteryProtocol.NearLink, 0xFFB2, null, 0xFFB1), 0x11B5);
        Add(0x373B, new("atk", "ATK F1 NearLink", DeviceKind.Mouse, BatteryProtocol.NearLink, 0xFFB2, null, 0xFFB1), 0x1156);
        Add(0x373B, new("atk", "ATK 8K NearLink", DeviceKind.Mouse, BatteryProtocol.NearLink, 0xFFB2, null, 0xFFB1), 0x1179);
        Add(0x373B, new("atk", "ATK 鼠标", DeviceKind.Mouse, BatteryProtocol.Holtek, 0xFF10, 1), 0x10F0, 0x10F1, 0x1178);

        void VgnMouse(string name, ushort cable, ushort receiver) => Add(0x391D,
            new("atk", name, DeviceKind.Mouse, BatteryProtocol.VgnMouse, 0xFFA0, 2, Cable: cable), cable, receiver);
        VgnMouse("VGN Dragonfly F1 V2 Extreme", 0x101B, 0x1A18);
        VgnMouse("VGN Falcon3 Extreme", 0x102E, 0x1A2A);
        VgnMouse("VGN Falcon3 Extreme+", 0x1037, 0x1A29);
        var king = new DeviceProfile("atk", "VGN 鼠标", DeviceKind.Mouse, BatteryProtocol.VgnKing, 0xFF10, 0x10);
        Add(0x372E, king, 0x10AC, 0x10AD);
        Add(0x9981, king, 0x6002, 0x7002);
        Add(0x391D, new("atk", "VGN Dragonfly 鼠标", DeviceKind.Mouse, BatteryProtocol.Yjx, 0xFF01, 0x10),
            0x1001, 0x1A01, 0x1003, 0x1A03, 0x100A, 0x1A09, 0x100B, 0x1A0A, 0x1017, 0x1A14, 0x1019, 0x1A16);
        Add(0x391D, new("atk", "VGN V98 Pro V4", DeviceKind.Keyboard, BatteryProtocol.VgnKeyboard, 0xFF60, 0x61),
            0x2A03, 0x2A04, 0x2A0A);

        void Keyboard(string source, string name, ushort vid, params ushort[] pids) =>
            Add(vid, new(source, name, DeviceKind.Keyboard, BatteryProtocol.CompxKeyboard, 0xFF02, 2), pids);
        Keyboard("atk", "VGN N75 V2", 0x391D, 0x2A01);
        Keyboard("atk", "VGN V108", 0x391D, 0x2A02);
        Keyboard("atk", "VGN V87 V2", 0x258A, 0x027B);
        Keyboard("atk", "VGN V98 Pro V3", 0x258A, 0x024F, 0x027F);
        Keyboard("mchose", "MCHOSE K87", 0x41E4, 0x2001);
        Keyboard("mchose", "MCHOSE G98 Pro", 0x41E4, 0x2004);
        Add(0x3837, new("mchose", "MCHOSE 键盘", DeviceKind.Keyboard, BatteryProtocol.MchoseKeyboard, 1, 0), 0x3033);
        Add(0x3837, new("mchose", "MCHOSE K87 / G87 V3", DeviceKind.Keyboard, BatteryProtocol.Qhw, 0xFF80, 1), 0x1015);
        Add(0x3837, new("mchose", "MCHOSE V9 Turbo+", DeviceKind.Headset, BatteryProtocol.MchoseHeadset, 0xFF90, 1), 0x600A);
        Add(0x3837, new("mchose", "MCHOSE V9 Turbo", DeviceKind.Headset, BatteryProtocol.MchoseHeadset, 0xFF90, 1), 0x600D);
        Add(0x3837, new("mchose", "MCHOSE X9", DeviceKind.Headset, BatteryProtocol.MchoseHeadset, 0xFF90, 1), 0x6045);
        Add(0x3837, new("mchose", "MCHOSE V9 Pro 2", DeviceKind.Headset, BatteryProtocol.McHeadset, 0xFF07, 0x0222), 0x6011);
        Add(0x3837, new("mchose", "MCHOSE R9", DeviceKind.Headset, BatteryProtocol.McHeadset, 0xFF07, 0x0222), 0x6013);
        Add(0x3837, new("mchose", "MCHOSE 鼠标", DeviceKind.Mouse, BatteryProtocol.Realtek, 0xFF01, null, 0xFF0B),
            0x1001, 0x4150, 0x4022, 0x100B, 0x100C);
        Add(0x3837, new("mchose", "MCHOSE A7 V2 Pro", DeviceKind.Mouse, BatteryProtocol.Realtek, 0xFF01, null, 0xFF0B), 0x100A);
        Add(0x3837, new("mchose", "MCHOSE A7X Ultra", DeviceKind.Mouse, BatteryProtocol.Realtek, 0xFF01, null, 0xFF0B), 0x1009);
        Add(0x41E4, new("mchose", "MCHOSE A5 V2 Ultra", DeviceKind.Mouse, BatteryProtocol.Realtek, 0xFF01, null, 0xFF0B), 0x1101, 0x1102);
        Add(0x0BDA, new("mchose", "MCHOSE G3 Ultra", DeviceKind.Mouse, BatteryProtocol.Realtek, 0xFF01, null, 0xFF0B), 0x4762);
        Add(0x3837, new("mchose", "MCHOSE G3 V2 / V2 Pro", DeviceKind.Mouse, BatteryProtocol.Yjx, 0xFF01, 0x10,
            Cable: 0x418C), 0x4245, 0x418C);
        Add(0x5253, new("mchose", "MCHOSE L7 Pro", DeviceKind.Mouse, BatteryProtocol.RealtekPush, 0xFF01, 1, Cable: 0x00B0), 0x1020, 0x00B0);
        Add(0x3837, new("mchose", "MCHOSE 鼠标", DeviceKind.Mouse, BatteryProtocol.MchoseMouse, 0xFF01, null, 0xFF0B),
            0x1014, 0x1016, 0x1018, 0x101C, 0x101D, 0x4026, 0x4027, 0x4028, 0x4029, 0x402A, 0x4030, 0x4031,
            0x4032, 0x4033, 0x4034, 0x4035, 0x4037, 0x4038, 0x403A, 0x403B, 0x403D, 0x403E, 0x4041);

        void Logitech(string name, BatteryProtocol protocol, params ushort[] pids) =>
            Add(0x046D, new("logitech", name, DeviceKind.Headset, protocol, 0xFF43, 0x0202), pids);
        Logitech("Logitech G533", BatteryProtocol.G533, 0x0A66);
        Logitech("Logitech G535", BatteryProtocol.G535, 0x0AC4);
        Logitech("Logitech G733", BatteryProtocol.G733, 0x0AFE, 0x0AB5, 0x0B1F);
        Logitech("Logitech G633 / G933", BatteryProtocol.G933, 0x0A5C, 0x0A89, 0x0A5B, 0x0A87);
        Logitech("Logitech G PRO 耳机", BatteryProtocol.GPro, 0x0AA7, 0x0AAA, 0x0ABA, 0x0AFB, 0x0AFC);
        Add(0x046D, new("logitech", "Logitech G PRO X 2", DeviceKind.Headset, BatteryProtocol.GProX2, 0xFFA0, 1), 0x0AF7);
        Add(0x046D, new("logitech", "Logitech G325", DeviceKind.Headset, BatteryProtocol.G325, 0xFFA0, 1), 0x0B21);
        Add(0x046D, new("logitech", "Logitech G735", DeviceKind.Headset, BatteryProtocol.G735, 0xFF03, 1), 0x0AD8);
    }

    internal static DeviceProfile? Find(Interface d) => Models.GetValueOrDefault((d.VendorId, d.ProductId));
    internal static int ProductCount => Models.Count;
    internal static int ProfileCount => Models.Values.Distinct().Count();
}
