namespace BatteryTray;

internal static class HeadsetVoltage
{
    // Battery Hub's G HUB voltage samples. G733 revisions use different battery models.
    private static readonly int[] Standard = [100, 50, 30, 20, 5, 0];
    private static readonly int[] Steps = Enumerable.Range(0, 21).Select(i => 100 - i * 5).ToArray();

    internal static BatteryReply? Parse(BatteryProtocol protocol, ushort pid, int mv, bool charging)
    {
        ReadOnlySpan<int> volts = protocol switch
        {
            BatteryProtocol.G533 => [4200, 3850, 3790, 3750, 3680, 3330],
            BatteryProtocol.G535 => [4175, 3817, 3766, 3730, 3664, 3310],
            BatteryProtocol.GPro => [4150, 3830, 3780, 3740, 3670, 3320],
            BatteryProtocol.G933 => [4100, 3950, 3850, 3750, 3650, 3500, 3450, 3300],
            BatteryProtocol.G733 when pid == 0x0AFE => [3871, 3850, 3836, 3825, 3814, 3805, 3797, 3790, 3783, 3777,
                3768, 3755, 3745, 3736, 3725, 3709, 3688, 3683, 3678, 3626, 3460],
            BatteryProtocol.G733 when pid == 0x0AB5 => [4175, 4127, 4086, 4054, 4001, 3968, 3944, 3914, 3875, 3840,
                3818, 3800, 3783, 3771, 3759, 3744, 3725, 3695, 3675, 3630, 3341],
            BatteryProtocol.G733 when pid == 0x0B1F => [4107, 4063, 4024, 3978, 3961, 3934, 3902, 3860, 3837, 3819,
                3804, 3791, 3780, 3769, 3752, 3734, 3719, 3693, 3681, 3640, 3309],
            _ => []
        };
        if (volts.IsEmpty || mv < volts[^1] || mv > 4500) return null;
        ReadOnlySpan<int> levels = protocol switch
        {
            BatteryProtocol.G733 => Steps,
            BatteryProtocol.G933 => [100, 80, 60, 40, 20, 10, 5, 0],
            _ => Standard
        };
        if (mv >= volts[0]) return new(100, charging, true);
        int i = 1;
        while (volts[i] > mv) i++;
        double ratio = (double)(mv - volts[i]) / (volts[i - 1] - volts[i]);
        int percent = (int)Math.Round(levels[i] + ratio * (levels[i - 1] - levels[i]));
        return new(percent, charging, true);
    }
}
