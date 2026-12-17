namespace BatteryTray;

using static BatteryProtocol;

internal readonly record struct BatteryReply(int Percent, bool? Charging, bool Estimated = false);

// Offsets below include the Windows report ID. Unnumbered reports have a leading zero.
internal static class ProfileProtocol
{
    internal static byte[] Request(BatteryProtocol protocol, bool cable = false, byte sequence = 1) => protocol switch
    {
        CompxMouse => Protocols.BuildAtk1Request(),
        CompxKeyboard => KeyboardCommand(0x4A, 1),
        BitMouse => Protocols.BuildAtk2Request(cable),
        NearLink => [0x04, 1, 0, 0x1A],
        Holtek => [0, 0x82, 0, 0, 0, 0, 0, 0, 0],
        VgnMouse => [0xA0, 2, 0x25],
        VgnKing => [0x20, 0x11, 0, 0x28, 1, 0, 1, 0, 8],
        Yjx => [0, 0x55, 0x30, 0xA5, 0x0B, 0x2E, 1, 1, 1],
        VgnKeyboard => VgnKeyboardRequest(),
        MchoseHeadset => Protocols.BuildMchoseRequest(64),
        McHeadset => [0x55, 0xAA, 1, 0, 1, 0, 1, 0x0B],
        Realtek or RealtekPush => [0x11, 0xF9, .. Enumerable.Repeat((byte)0xFF, 19)],
        MchoseMouse => [0x4D, 1, 1, 0, 0, 9, 0, 0, 8],
        MchoseKeyboard => [0, 0x55, 5, 0, 0x38, 0x38, 0, 0, 0],
        Qhw => [0x4D, 1, 3, 0, 4, 9, 0, sequence, (byte)(3 ^ 4 ^ 9 ^ sequence)],
        G533 => [0x11, 0xFF, 7, 1],
        G535 => [0x11, 0xFF, 5, 0x0D],
        G733 or G933 => [0x11, 0xFF, 8, 0x0A],
        GPro => [0x11, 0xFF, 6, 0x0D],
        GProX2 => [0x51, 8, 0, 3, 0x1A, 0, 3, 0, 4, 0x0A],
        G325 => [0x50, 0x23, 0x0B, 0, 3, 0x1A, 0, 3, 0, 7, 0x0A],
        G735 => [0xF2, 1, 5, 0x1E, 0xFA, 0x82, 0x40, 0xCE, 0, 0, 0, 0x20, 0, 0, 0, 0, 0, 0x0B, 1, 4],
        _ => throw new ArgumentOutOfRangeException(nameof(protocol))
    };

    internal static byte[] KeyboardCommand(byte command, byte argument)
    {
        var bytes = new byte[20];
        bytes[0] = 0x13;
        bytes[1] = command;
        bytes[2] = argument;
        bytes[19] = (byte)(0x13 + command + argument);
        return bytes;
    }

    private static byte[] VgnKeyboardRequest()
    {
        var bytes = new byte[64];
        bytes[0] = 9;
        bytes[1] = 0x87;
        bytes[4] = 1;
        bytes[63] = 0xFF - 9 - 0x87 - 1;
        return bytes;
    }

    // null means an unrelated, incomplete or invalid frame. A negative percentage is an
    // explicit disconnect and must stop the query before a cached reply can be mistaken for live data.
    private static readonly BatteryReply Offline = new(-1, null);

    internal static bool? YjxConnected(ReadOnlySpan<byte> frame)
    {
        if (frame is [0, ..]) frame = frame[1..];
        return frame is [0xAA, 0xED, ..] && frame.Length >= 9 && frame[8] is 1 or 2 ? frame[8] == 2 : null;
    }

    internal static BatteryReply? Parse(BatteryProtocol protocol, ushort pid, ReadOnlySpan<byte> request, ReadOnlySpan<byte> f)
    {
        if (f.IsEmpty || request.IsEmpty) return null;
        if (f[0] == 0 && protocol is MchoseKeyboard or Holtek or Yjx) f = f[1..];
        if (protocol == VgnKeyboard && f[0] == 9) f = f[1..];
        if (protocol == Holtek && f is [0x82, ..] && f.Length >= 10 && f[9] == 0) return Offline;

        return protocol switch
        {
            CompxMouse when f is [8, 4, ..] && f.Length >= 17 && Checksum(f[..17]) == 0x55 =>
                Level(f[6], f[7] <= 1 ? f[7] == 1 : null),
            CompxKeyboard => ParseKeyboard(f),
            BitMouse when f is [8, 0x72, 0, _, _, 7, _, _, ..] => Level(f[7], null),
            NearLink when f.Length >= 10 && f[0] == request[0] && f[1] == 1 && f[2] == 0 => Level(f[8], f[9] > 0),
            Holtek when f is [0x82, ..] && f.Length >= 9 => FlaggedLevel(f[8]),
            VgnMouse when f is [0xA0, 2, 0x25, _, ..] => Level(f[3], null),
            VgnKing when f is [0x20, ..] && f.Length >= 18 && f[8] == 8 => Level(f[17], null),
            Yjx when f is [0xAA, 0x30, ..] && f.Length >= 10 => f[8] == 0 ? Offline : Level(f[8], f[9] == 1),
            VgnKeyboard when f is [0x87, 0, _, 1, 0, >= 2 and <= 56, _, _, ..] => Level(f[6], (f[7] & 0xF0) != 0),
            MchoseHeadset when f is [0x55, 0x0A, ..] or [0x55, 0x65, _, 0x1A, ..] => Offline,
            MchoseHeadset when f is [0x55, 0x65, _, >= 2 and <= 4, ..] => Level(f[2], f[3] == 3),
            McHeadset when f is [0x55, 0xAA, 1, _, _, 0, 1, 0x0B, _, _, ..] or
                [0x55, 0xAA, 1, _, _, 0, 4, 0x22, _, _, ..] => f[8] == 0 ? Offline : FlaggedLevel(f[9]),
            Realtek when f is [0x11, 0xF9, ..] && f.Length >= 13 => Level(f[11] ^ 0xFF, Charge(f[12] ^ 0xFF)),
            RealtekPush when f is [0x13, 0x1D, _, _, _, _, ..] => Level(f[5] ^ 0xFF, Charge(f[4] ^ 0xFF)),
            MchoseMouse when f is [0x4D, _, _, _, 0, 9, ..] && f.Length >= 21 && f[8] != 0xFF => Level(f[20], Charge(f[19])),
            MchoseKeyboard when f is [0xAA, 5, _, _, _, 0, 0, ..] && f.Length >= 41 => FlaggedLevel(f[40]),
            Qhw when f is [0x4D, 1, 3, 2, 4, 9, 0, _, <= 2, _, ..] && request.Length >= 8 && f[7] == request[7] =>
                Level(f[9], f[8] == 1),
            G533 or G535 or G733 or G933 or GPro when f.Length >= 7 && request.Length == 4 && f[..4].SequenceEqual(request) =>
                HeadsetVoltage.Parse(protocol, pid, (f[4] << 8) | f[5], f[6] == 3),
            GProX2 when f is [0x51, 5, _, _, _, _, 0, ..] => Offline,
            GProX2 when f is [0x51, 0x0B, ..] && f.Length >= 13 && f[8] == 4 => Level(f[10], f[12] == 2),
            G325 when f is [0x50, 0x23, 0x0B, _, _, 0x10, ..] && f.Length >= 14 && f[9] == 7 => Level(f[12], f[13] == 2),
            G735 when f is [0xF2, 0, ..] && f.Length >= 21 && request.Length >= 18 && request[16] != 0 &&
                f[16] == request[16] && f[17] == 0x0B => Level(f[18], f[20] is 1 or 2),
            _ => null
        };
    }

    private static bool? Charge(int value) => value switch { 1 => true, 0 or 2 => false, _ => null };
    private static BatteryReply? Level(int percent, bool? charging) =>
        percent is >= 1 and <= 100 ? new BatteryReply(percent, charging) : null;
    private static BatteryReply? FlaggedLevel(byte value) => Level(value & 0x7F, (value & 0x80) != 0);

    internal static byte Checksum(ReadOnlySpan<byte> frame)
    {
        int sum = 0;
        foreach (byte b in frame) sum += b;
        return (byte)sum;
    }

    private static BatteryReply? ParseKeyboard(ReadOnlySpan<byte> f)
    {
        if (f.Length < 20 || Checksum(f[..19]) != f[19]) return null;
        if (f is [0x13, 0x0A, 1, 0, 4, 2, 0, ..]) return Offline;
        int offset = f switch
        {
            [0x13, 0x4A or 0xCA, 1, 0, 2, ..] => 5,
            [0x13, 0x0A, 1, 0, 4, 5, ..] => 6,
            _ => 0
        };
        if (offset == 0) return null;
        int flags = f[offset + 1];
        return Level(f[offset], flags > 0 && (flags & 0x0F) == 0);
    }
}
