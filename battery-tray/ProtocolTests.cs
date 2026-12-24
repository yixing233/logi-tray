using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>
/// 协议解析层自检。
///
/// 使用公开采样与合成帧验证字节到电量的换算，包括：
///   * 正常帧
///   * 边界值（0、100、101、255）
///   * 非法帧（错帧头、长度不足、null）
///   * 已知会误判的形态（例如 ATK 协议 2 的响应头校验）
///   * 通知去重逻辑
/// </summary>
public static class ProtocolTests
{
    private static int _passed;
    private static int _failed;
    private static readonly List<string> _failures = new();

    public static int Run()
    {
        _passed = 0;
        _failed = 0;
        _failures.Clear();

        Console.WriteLine();
        Console.WriteLine("多品牌电量协议解析层自检");
        Console.WriteLine(new string('=', 66));

        TestMchose();
        TestDeviceProfiles();
        TestBluetoothBattery();
        TestRefreshScheduler();
        TestFeatureSettings();
        TestCollapsedCapsuleClick();
        TestAtk1();
        TestAtk2();
        TestEchoRejection();
        TestAtkKeyboard();
        TestAtkKeyboardSequence();
        TestLevelText();
        TestNotifyDedup();
        TestNotificationPolicy();
        TestTimeInput();
        TestBatteryHistory();
        TestDevicePresence();
        TestUpdateChecker();
        TestReaderOutputDetection();
        TestWiredDeviceExclusion();
        TestAppIdentityMigration();
        TestInstallerStartupChoice();
        TestBatteryTimeline();
        TestBatteryTrend();
        TestTrayPromotion();
        TestCapsulePlacement();
        TestDevelopmentMode();

        Console.WriteLine(new string('=', 66));
        Console.WriteLine($"通过 {_passed} 项，失败 {_failed} 项");
        foreach (string f in _failures) Console.WriteLine("  失败: " + f);

        if (_failed == 0)
        {
            // 用纯文本标记，避免在非 UTF-8 的控制台里显示成问号
            Console.WriteLine("协议解析层自检通过（PASS）");
            return 0;
        }
        Console.WriteLine("协议解析层自检未通过（FAIL）");
        return 1;
    }

    private static void TestRefreshScheduler()
    {
        Console.WriteLine("\n[刷新调度]");
        CheckEq("调度器保留用户最小间隔", RefreshScheduler.NextDelay(1, new RefreshActivity()), TimeSpan.FromSeconds(5));
        CheckEq("重试两秒", RefreshScheduler.NextDelay(30, new RefreshActivity(HasRetryingDevices: true)), TimeSpan.FromSeconds(2));
        CheckEq("充电设备加速", RefreshScheduler.NextDelay(30, new RefreshActivity(HasChargingDevices: true)), TimeSpan.FromSeconds(10));
        CheckEq("检查状态加速", RefreshScheduler.NextDelay(30, new RefreshActivity(IsInspecting: true)), TimeSpan.FromSeconds(10));
        CheckEq("失败退避", RefreshScheduler.NextDelay(30, new RefreshActivity(ConsecutiveFailures: 3)), TimeSpan.FromSeconds(8));
        CheckEq("稳定状态使用配置", RefreshScheduler.NextDelay(45, new RefreshActivity()), TimeSpan.FromSeconds(45));
        CheckEq("关闭自适应后使用固定间隔",
            RefreshScheduler.NextDelay(30, new RefreshActivity(HasChargingDevices: true), adaptiveEnabled: false),
            TimeSpan.FromSeconds(30));
    }

    private static void TestFeatureSettings()
    {
        Console.WriteLine("\n[新增功能开关配置]");
        var legacy = System.Text.Json.JsonSerializer.Deserialize<BatterySettings>("{}")!;
        Check("旧配置默认启用 USB 存储监控", legacy.UsbStorageMonitorEnabled);
        Check("旧配置默认启用自适应刷新", legacy.AdaptiveRefreshEnabled);
        Check("旧配置默认读取蓝牙充电状态", legacy.BluetoothChargeStateEnabled);

        string json = System.Text.Json.JsonSerializer.Serialize(new BatterySettings
        {
            UsbStorageMonitorEnabled = false,
            AdaptiveRefreshEnabled = false,
            BluetoothChargeStateEnabled = false,
        });
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Check("USB 监控开关持久化", document.RootElement.GetProperty("usb_storage_monitor_enabled").GetBoolean() == false);
        Check("自适应刷新开关持久化", document.RootElement.GetProperty("adaptive_refresh_enabled").GetBoolean() == false);
        Check("蓝牙充电状态开关持久化", document.RootElement.GetProperty("bluetooth_charge_state_enabled").GetBoolean() == false);
    }

    private static void TestCollapsedCapsuleClick()
    {
        Console.WriteLine("\n[折叠胶囊点击]");
        Check("单设备折叠胶囊点击直接打开详情",
            TaskbarCapsule.ShouldOpenCollapsedDetails(1));
        Check("多设备折叠堆叠点击先展开列表",
            !TaskbarCapsule.ShouldOpenCollapsedDetails(3));
    }

    private static void TestDeviceProfiles()
    {
        Console.WriteLine("\n[型号、接口与电量报文]");
        static BatteryReply? Read(BatteryProtocol protocol, string hex, ushort pid = 0) =>
            ProfileProtocol.Parse(protocol, pid, ProfileProtocol.Request(protocol), Convert.FromHexString(hex.Replace(" ", "")));

        // mouse_tray: Nordic 52 / 54 and L7 Pro captures. Battery Hub: R9 issue 386, V9 Turbo issue 442.
        Check("Compx 35%", Read(BatteryProtocol.CompxMouse, "08 04 00 00 00 02 23 00 0E 94 00 00 00 00 00 00 82") == new BatteryReply(35, false));
        Check("Compx 校验失败", Read(BatteryProtocol.CompxMouse, "08 04 00 00 00 02 23 00 0E 94 00 00 00 00 00 00 83") == null);
        Check("ATK Zero", Read(BatteryProtocol.BitMouse, "08 72 00 3A 00 07 01 64 16 11") == new BatteryReply(100, null));
        Check("ATK Zero 离线缓存", Read(BatteryProtocol.BitMouse, "08 72 01 3A 00 07 01 64 16 11") == null);
        Check("NearLink 电量", Read(BatteryProtocol.NearLink, "04 01 00 1A 00 00 00 00 36 01") == new BatteryReply(54, true));
        Check("Holtek 无编号充电帧", Read(BatteryProtocol.Holtek, "00 82 00 00 00 00 00 00 00 BC 01") == new BatteryReply(60, true));
        Check("Holtek 断线丢弃旧电量", Read(BatteryProtocol.Holtek, "00 82 00 00 00 00 00 00 00 BC 00") is { Percent: -1 });
        Check("Falcon3 充电状态未知", Read(BatteryProtocol.VgnMouse, "A0 02 25 4D") == new BatteryReply(77, null));
        Check("VGN King 电量", Read(BatteryProtocol.VgnKing, "20 11 00 28 01 00 01 00 08 00 00 00 00 00 00 00 00 20") == new BatteryReply(32, null));
        Check("V98 Pro V4", Read(BatteryProtocol.VgnKeyboard, "09 87 00 00 01 00 02 64 10") == new BatteryReply(100, true));
        Check("G3 V2 无编号报告", Read(BatteryProtocol.Yjx, "00 AA 30 00 00 00 00 00 00 50 00") == new BatteryReply(80, false));
        Check("G3 V2 区分离线和电量回复", ProfileProtocol.YjxConnected([0, 0xAA, 0xED, 0, 0, 0, 0, 0, 0, 1]) == false &&
            ProfileProtocol.YjxConnected([0xAA, 0xED, 0, 0, 0, 0, 0, 0, 2]) == true &&
            ProfileProtocol.YjxConnected([0xAA, 0x30, 0, 0, 0, 0, 0, 0, 1]) == null);
        Check("Realtek 反码电量", Read(BatteryProtocol.Realtek, "11 F9 00 00 00 00 00 00 00 00 00 BE FE") == new BatteryReply(65, true));
        Check("迈从新款鼠标", Read(BatteryProtocol.MchoseMouse, "4D 01 01 00 00 09 00 00 08 00 00 00 00 00 00 00 00 00 00 02 64") == new BatteryReply(100, false));
        var keyboard = new byte[42];
        keyboard[1] = 0xAA;
        keyboard[2] = 5;
        keyboard[41] = 0x9E;
        Check("迈从共享键盘接收器", ProfileProtocol.Parse(BatteryProtocol.MchoseKeyboard, 0x3033,
            ProfileProtocol.Request(BatteryProtocol.MchoseKeyboard), keyboard) == new BatteryReply(30, true));
        Check("L7 Pro 推送", Read(BatteryProtocol.RealtekPush, "13 1D FE FE FF A2 FD FD F9 D9 B3 C8 DF AF 8D 90") == new BatteryReply(93, false));
        Check("R9 主动查询", Read(BatteryProtocol.McHeadset, "55 AA 01 01 03 00 01 0B 01 4B 42") == new BatteryReply(75, false));
        Check("R9 充电推送", Read(BatteryProtocol.McHeadset, "55 AA 01 01 03 00 04 22 01 CB EE") == new BatteryReply(75, true));
        Check("R9 休眠", Read(BatteryProtocol.McHeadset, "55 AA 01 01 03 00 04 22 00 FF DB") is { Percent: -1 });
        Check("R9 EQ 无关帧", Read(BatteryProtocol.McHeadset, "55 AA 01 01 02 00 01 0C 00 0E") == null);
        Check("V9 Turbo", Read(BatteryProtocol.MchoseHeadset, "55 65 32 02") == new BatteryReply(50, false));
        Check("V9 Turbo 休眠", Read(BatteryProtocol.MchoseHeadset, "55 65 00 1A") is { Percent: -1 });
        Check("K87 V3 匹配序号", Read(BatteryProtocol.Qhw, "4D 01 03 02 04 09 00 01 01 5E") == new BatteryReply(94, true));
        Check("K87 V3 过期应答", Read(BatteryProtocol.Qhw, "4D 01 03 02 04 09 00 02 01 5E") == null);
        Check("G733 0AFE 插值", Read(BatteryProtocol.G733, "11 FF 08 0A 0E B8 03", 0x0AFE) == new BatteryReply(50, true, true));
        Check("G733 不混用曲线", Read(BatteryProtocol.G733, "11 FF 08 0A 0E B8 03", 0x0AB5) is { Percent: < 40 });
        Check("G PRO X 2 忽略确认帧", Read(BatteryProtocol.GProX2, "51 03 00 00 00 00 00 00 04 00 40 00 02") == null);
        Check("G PRO X 2", Read(BatteryProtocol.GProX2, "51 0B 00 00 00 00 00 00 04 00 40 00 02") == new BatteryReply(64, true));
        Check("G325 使用显示电量", Read(BatteryProtocol.G325, "50 23 0B 00 03 10 00 06 00 07 0A 08 41 02") == new BatteryReply(65, true));
        var g735 = ProfileProtocol.Request(BatteryProtocol.G735);
        var f2 = Convert.FromHexString("F200000C1E8240000000000000000000060B480002");
        Check("G735 忽略未匹配的功能编号", ProfileProtocol.Parse(BatteryProtocol.G735, 0x0AD8, g735, f2) == null);
        g735[16] = 6;
        Check("G735 动态电量功能编号", ProfileProtocol.Parse(BatteryProtocol.G735, 0x0AD8, g735, f2) == new BatteryReply(72, true));
        Check("Compx 键盘", Read(BatteryProtocol.CompxKeyboard, "13 4A 01 00 02 40 10 00 00 00 00 00 00 00 00 00 00 00 00 B0") == new BatteryReply(64, true));
        Check("罗技键盘分类", LogitechProvider.GuessKind("G915 TKL") == DeviceKind.Keyboard &&
            LogitechProvider.GuessKind("MX Keys Mini") == DeviceKind.Keyboard && LogitechProvider.GuessKind("MX Master 3S") == DeviceKind.Mouse);
        Check("未知型号使用通用图标", DeviceKindResolver.FromName("设备 #1") == DeviceKind.Other &&
            DeviceKindResolver.FromName("ATK 设备") == DeviceKind.Other);
        Check("鼠标名称回退", new[] { "G304", "G305 LIGHTSPEED", "MX Anywhere 3S", "PRO X Wireless", "PRO X SUPERLIGHT 2" }
            .All(name => DeviceKindResolver.FromName(name) == DeviceKind.Mouse));
        Check("键盘与耳机名称回退", DeviceKindResolver.FromName("G913 TKL") == DeviceKind.Keyboard &&
            DeviceKindResolver.FromName("ATK Z87 Dongle") == DeviceKind.Keyboard &&
            DeviceKindResolver.FromName("PRO X Wireless Headset") == DeviceKind.Headset);
        var typed = LogitechProvider.ParseReaderOutput("MX Mouse: 15% · 放电中 · [type=0]\n" +
            "设备 #2: 42% · 充电中（推算） · [type=3]\n" +
            "MX Keys: 50% · 放电中 · [type=6]", []);
        Check("HID++ 上报类型优先且保留状态", typed is
            [{ Name: "MX Mouse", Kind: DeviceKind.Keyboard, Percent: 15, StatusText: "放电中" },
             { Name: "设备 #2", Kind: DeviceKind.Mouse, Percent: 42, IsCharging: true, IsEstimated: true },
             { Name: "MX Keys", Kind: DeviceKind.Other }] && typed.All(r => !r.Name.Contains("type=")));
        Check("HID++ 数字键盘与指点设备分类", DeviceKindResolver.FromHidpp(2, "") == DeviceKind.Keyboard &&
            new[] { 3, 4, 5 }.All(type => DeviceKindResolver.FromHidpp(type, "") == DeviceKind.Mouse) &&
            DeviceKindResolver.FromHidpp(99, "Mouse") == DeviceKind.Other);
        Check("兼容旧读取器且保留未知类型", LogitechProvider.ParseReaderOutput(
            "PRO X Wireless: 88% · 放电中\n设备 #2: 34% · 未知 (0x12)", []) is
            [{ Kind: DeviceKind.Mouse }, { Kind: DeviceKind.Other, ChargeStateKnown: false }]);
        Check("HID 接口类别优先", DeviceKindResolver.FromHid([new() { UsagePage = 1, Usage = 2 }], "设备") == DeviceKind.Mouse &&
            DeviceKindResolver.FromHid([new() { UsagePage = 1, Usage = 6 }], "设备") == DeviceKind.Keyboard &&
            DeviceKindResolver.FromHid([new() { UsagePage = 0xFF00, Usage = 1 }], "设备") == DeviceKind.Other);
        Check("HID 复合接口不混淆类别", DeviceKindResolver.FromHid(
            [new() { UsagePage = 1, Usage = 2 }, new() { UsagePage = 1, Usage = 6 }], "设备") == DeviceKind.Other);
        var receiver = new Hid.HidInterface { VendorId = 0x373B, ProductId = 0x1031, UsagePage = 0xFF02, Usage = 2 };
        var cable = new Hid.HidInterface { VendorId = 0x373B, ProductId = 0x102E, UsagePage = 0xFF02, Usage = 2 };
        var headset = new Hid.HidInterface { VendorId = 0x3837, ProductId = 0x6013, UsagePage = 0xFF07, Usage = 0x0222 };
        var mediaKeys = new Hid.HidInterface { VendorId = 0x373B, ProductId = 0x1031, UsagePage = 0x0C, Usage = 1 };
        var unknown = new Hid.HidInterface { VendorId = 0x3837, ProductId = 0xFFFF, UsagePage = 0xFF07, Usage = 0x0222 };
        var queried = new List<Hid.HidInterface>();
        var devices = ProfileReader.Read("atk", [mediaKeys, receiver, cable, headset, unknown], (d, _) =>
        {
            queried.Add(d);
            return new BatteryReply(56, true);
        });
        Check("合并同一鼠标的充电线和接收器且优先有线", devices is [{ Name: "ATK F1 Ultimate", Kind: DeviceKind.Mouse,
            Percent: 56, IsCharging: true }] && queried.SequenceEqual([cable]));
        var wireless = ProfileReader.Read("atk", [mediaKeys, receiver, headset], (d, _) =>
            d == receiver ? new BatteryReply(41, false) : null);
        Check("拔线后沿用设备历史标识", wireless.Count == 1 && devices.Count == 1 && devices[0].Key == wireless[0].Key);
        receiver.ProductName = "2.4G Receiver";
        var fallback = ProfileReader.Read("atk", [cable, receiver], (d, _) =>
            d == cable ? throw new IOException() : new BatteryReply(40, false));
        Check("有线接口失效回退接收器，频率不当型号", fallback is [{ Name: "ATK F1 Ultimate", Percent: 40 }]);
        var g535 = new Hid.HidInterface { VendorId = 0x046D, ProductId = 0x0AC4, UsagePage = 0x0C, Usage = 1, Path = "hid&mi_03&col01" };
        var estimated = ProfileReader.Read("logitech", [g535], (_, _) => new BatteryReply(65, false, true));
        g535.Path = "hid&mi_02&col01";
        Check("G535 仅回退到接口 3，保留电量推算标志", estimated is [{ IsEstimated: true, Percent: 65 }] &&
            ProfileReader.Read("logitech", [g535], (_, _) => null).Count == 0);
        var sleeping = ProfileReader.Read("mchose", [mediaKeys, receiver, headset, unknown], (_, _) => null);
        Check("读取器仅匹配所属品牌和已知接口", sleeping is [{ Name: "MCHOSE R9", Kind: DeviceKind.Headset, IsOnline: false }]);
        Check("区分接收器超时、休眠应答与断线帧", sleeping.Single().Reason == OfflineReason.NoResponse &&
            ProfileReader.Read("atk", [receiver], (_, _) => new BatteryReply(-1, null)).Single().IsSleeping &&
            ProfileReader.Read("mchose", [headset], (_, _) => new BatteryReply(-1, null)).Single().Reason == OfflineReason.Disconnected);
        var history = new Dictionary<string, BatteryHistory.Entry>();
        BatteryHistory.ApplyTo(history, devices, DateTime.Now);
        BatteryHistory.ApplyTo(history, sleeping, DateTime.Now);
        Check("USB 设备历史互相隔离", sleeping is [{ LastKnownPercent: -1 }] &&
            BatteryTimeline.ResolveKey(new() { [devices.Single().Key] = new() }, sleeping[0]) == sleeping[0].Key);
        var otherMouse = new Hid.HidInterface { VendorId = 0x373B, ProductId = 0x11D9, UsagePage = 0xFF02, Usage = 2,
            ProductName = "ATK A9 Ultimate Dongle" };
        var offline = ProfileReader.Read("atk", [otherMouse], (_, _) => null);
        BatteryHistory.ApplyTo(history, offline, DateTime.Now);
        Check("同品牌另一设备休眠不引用首台鼠标电量", offline is [{ Name: "ATK A9 Ultimate", LastKnownPercent: -1 }]);
        Console.WriteLine($"型号表已注册 {DeviceProfiles.ProductCount} 个 USB VID:PID，{DeviceProfiles.ProfileCount} 组配置，" +
            $"{Enum.GetValues<BatteryProtocol>().Length} 个协议分支");
        foreach (var protocol in Enum.GetValues<BatteryProtocol>())
        {
            var request = ProfileProtocol.Request(protocol);
            var echo = new byte[271];
            request.CopyTo(echo, 0);
            Check($"{protocol} 回显不会产生电量", ProfileProtocol.Parse(protocol, 0, request, echo) is not { Percent: >= 0 });
        }
    }

    private static void TestBluetoothBattery()
    {
        Console.WriteLine("\n[蓝牙 GATT 电量]");
        using var cancel = new CancellationTokenSource();
        var pending = new TaskCompletionSource<BluetoothBatteryProvider.Level?>();
        var calls = new List<string>();
        Task<BluetoothBatteryProvider.Level?> Read(BluetoothBatteryProvider.Endpoint endpoint, CancellationToken token)
        {
            calls.Add(endpoint.Id);
            if (endpoint.Id == "denied") throw new UnauthorizedAccessException();
            if (endpoint.Id == "slow")
            {
                cancel.Cancel();
                return pending.Task;
            }
            var level = endpoint.Id switch
            {
                "first" => new BluetoothBatteryProvider.Level(0, DeviceKind.Mouse),
                "second" => new BluetoothBatteryProvider.Level(100, DeviceKind.Other),
                _ => new BluetoothBatteryProvider.Level(255, DeviceKind.Other)
            };
            return Task.FromResult<BluetoothBatteryProvider.Level?>(level);
        }
        var results = BluetoothBatteryProvider.ReadPairedAsync([
            new("first", "同名", true), new("FIRST", "重复", true), new("denied", "无权限", true),
            new("second", "同名", true), new("sleep", "Keyboard", false), new("invalid", "未知", true),
            new("slow", "超时", true)], Read, cancel.Token).GetAwaiter().GetResult();
        pending.SetResult(new(13, DeviceKind.Other));
        Check("只读取已连接设备，同一配对标识只查一次", calls.SequenceEqual(["first", "denied", "second", "invalid", "slow"]));
        Check("GATT 读取失败、异常值及超时均不产生在线电量", results.Count == 6 &&
            results.Where(r => !r.IsOnline).All(r => r.Percent == -1) && results.Count(r => r.IsOnline) == 2);
        Check("区分蓝牙断开和 GATT 暂无响应", results[3].Reason == OfflineReason.Disconnected &&
            results[1].Reason == OfflineReason.NoResponse && results[5].Reason == OfflineReason.NoResponse);
        var first = results[0];
        Check("GATT 同名设备区分标识，百分比端点有效", first.Key != results[2].Key && first.Percent == 0 && results[2].Percent == 100);
        Check("GATT 保留设备种类和未知充电状态", first.Kind == DeviceKind.Mouse && !first.ChargeStateKnown &&
            !first.IsEstimated && first.StatusText == BatteryStatusText.ChargeUnknown);
        Check("GATT 解析 Battery Power State 充电状态",
            BluetoothBatteryProvider.ParseChargingState(new byte[] { 0x20 }) == true &&
            BluetoothBatteryProvider.ParseChargingState(new byte[] { 0x10 }) == false &&
            BluetoothBatteryProvider.ParseChargingState(new byte[] { 0x00 }) == null &&
            BluetoothBatteryProvider.ParseChargingState(new byte[] { 0x30 }) == null &&
            BluetoothBatteryProvider.ParseChargingState(Array.Empty<byte>()) == null &&
            BluetoothBatteryProvider.ParseChargingState(new byte[] { 0x20, 0x00 }) == null);
        Check("GATT 低电量提醒", NotificationPolicy.Evaluate(first, new(), new(), DateTime.Now).Kind == BatteryAlertKind.Critical);
        var alerts = new Dictionary<string, NotificationPolicy.TrackedAlert> { [first.Key] = new(1, DateTime.Now, null) };
        Check("GATT 充电状态未知也遵守提醒冷却", NotificationPolicy.Evaluate(first, new(), alerts, DateTime.Now).Kind == BatteryAlertKind.None);
        var history = new Dictionary<string, BatteryHistory.Entry>();
        BatteryHistory.ApplyTo(history, [first, results[3]], DateTime.Now);
        Check("蓝牙休眠只匹配相同设备", !results[3].HasLastKnown &&
            BatteryTimeline.ResolveKey(new() { [first.Key] = [] }, results[3]) == results[3].Key);
        var offline = BluetoothBatteryProvider.ReadPairedAsync([new("FIRST", "重命名", false)], Read,
            CancellationToken.None).GetAwaiter().GetResult().Single();
        BatteryHistory.ApplyTo(history, [offline], DateTime.Now);
        Check("改名后保留同一蓝牙设备的上次电量", offline is { LastKnownPercent: 0, Percent: -1, IsOnline: false });

        var observed = new DateTime(2026, 12, 17, 9, 30, 0, DateTimeKind.Local);
        var states = BluetoothBatteryProvider.ReadPairedAsync([
            new("charging", "Mouse", true), new("not-charging", "Keyboard", true),
            new("observed", "Headset", true)], (endpoint, _) =>
            {
                BluetoothBatteryProvider.Level? level = endpoint.Id switch
                {
                    "charging" => new(60, DeviceKind.Mouse, true),
                    "not-charging" => new(50, DeviceKind.Keyboard, false),
                    _ => new(40, DeviceKind.Other, null, observed),
                };
                return Task.FromResult(level);
            }, CancellationToken.None).GetAwaiter().GetResult();
        Check("GATT 充电状态写入现有 DeviceReading",
            states[0] is { IsOnline: true, ChargeStateKnown: true, IsCharging: true,
                StatusText: BatteryStatusText.Charging } &&
            states[1] is { IsOnline: true, ChargeStateKnown: true, IsCharging: false,
                StatusText: BatteryStatusText.Discharging } &&
            states[2] is { IsOnline: true, ChargeStateKnown: false, IsCharging: false,
                StatusText: BatteryStatusText.ChargeUnknown } && states[2].UpdatedAt == observed);

        var cacheClock = new ManualTimeProvider();
        var cachedProvider = new BluetoothBatteryProvider(cacheClock);
        int cacheReads = 0;
        Task<BluetoothBatteryProvider.Level?> CachedRead(CancellationToken _)
        {
            cacheReads++;
            return Task.FromResult<BluetoothBatteryProvider.Level?>(
                new(42, DeviceKind.Mouse, true, observed));
        }
        var cacheFirst = cachedProvider.ReadCachedAsync("mouse", CachedRead,
            CancellationToken.None).GetAwaiter().GetResult();
        cacheClock.Advance(TimeSpan.FromMilliseconds(1900));
        var cacheHit = cachedProvider.ReadCachedAsync("mouse", CachedRead,
            CancellationToken.None).GetAwaiter().GetResult();
        Check("GATT 成功结果在短 TTL 内复用并保留采样时间",
            cacheReads == 1 && cacheHit == cacheFirst && cacheHit?.ObservedAt == observed);
        cacheClock.Advance(TimeSpan.FromMilliseconds(200));
        var cacheExpired = cachedProvider.ReadCachedAsync("mouse", CachedRead,
            CancellationToken.None).GetAwaiter().GetResult();
        Check("GATT 成功缓存过期后重新读取", cacheReads == 2 && cacheExpired?.Percent == 42);

        int failureReads = 0;
        Task<BluetoothBatteryProvider.Level?> FailedRead(CancellationToken _)
        {
            failureReads++;
            return Task.FromResult<BluetoothBatteryProvider.Level?>(null);
        }
        var failureFirst = cachedProvider.ReadCachedAsync("keyboard", FailedRead,
            CancellationToken.None).GetAwaiter().GetResult();
        cacheClock.Advance(TimeSpan.FromMilliseconds(900));
        var failureHit = cachedProvider.ReadCachedAsync("keyboard", FailedRead,
            CancellationToken.None).GetAwaiter().GetResult();
        Check("GATT 失败结果在短 TTL 内复用", failureFirst == null && failureHit == null &&
            failureReads == 1);
        cacheClock.Advance(TimeSpan.FromMilliseconds(200));
        _ = cachedProvider.ReadCachedAsync("keyboard", FailedRead,
            CancellationToken.None).GetAwaiter().GetResult();
        Check("GATT 失败缓存过期后重新读取", failureReads == 2);

        var timedProvider = new BluetoothBatteryProvider(cacheClock, TimeSpan.FromMilliseconds(40));
        var timedOut = timedProvider.ReadCachedAsync("timeout",
            async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return (BluetoothBatteryProvider.Level?)null;
            },
            CancellationToken.None).GetAwaiter().GetResult();
        Check("GATT 单设备独立超时返回无响应", timedOut == null);

        var limitedProvider = new BluetoothBatteryProvider(cacheClock, TimeSpan.FromSeconds(5));
        int active = 0;
        int peak = 0;
        var fourEntered = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<BluetoothBatteryProvider.Level?> Hold(CancellationToken token)
        {
            int current = Interlocked.Increment(ref active);
            int seen;
            while (current > (seen = Volatile.Read(ref peak)) &&
                   Interlocked.CompareExchange(ref peak, current, seen) != seen) { }
            if (current == BluetoothBatteryProvider.MaxConcurrentReads)
                fourEntered.TrySetResult();
            try
            {
                await release.Task.WaitAsync(token);
                return new(55, DeviceKind.Other);
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        }
        var limited = Enumerable.Range(0, BluetoothBatteryProvider.MaxConcurrentReads + 4)
            .Select(i => limitedProvider.ReadCachedAsync("limited-" + i, Hold, CancellationToken.None))
            .ToArray();
        fourEntered.Task.WaitAsync(TimeSpan.FromSeconds(1)).GetAwaiter().GetResult();
        release.SetResult();
        _ = Task.WhenAll(limited).GetAwaiter().GetResult();
        Check("GATT 并发读取不超过固定上限",
            peak == BluetoothBatteryProvider.MaxConcurrentReads &&
            limited.All(task => task.Result is { Percent: 55 }));
    }

    private static void TestDevicePresence()
    {
        Console.WriteLine("\n[短暂掉读与断连确认]");
        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Local);
        var live = new DeviceReading { Key = "usb:one", Name = "同名设备", IsOnline = true, Percent = 8, UpdatedAt = now };
        var peer = new DeviceReading { Key = "usb:two", Name = live.Name, IsOnline = true, Percent = 65, UpdatedAt = now };
        var retry = new List<DeviceReading> { peer };
        DevicePresence.Reconcile([live, peer], retry, now.AddMinutes(2));
        var missing = retry.Single(r => r.Key == live.Key);
        Check("设备漏枚举仅保留本机上次读数和排序", missing is { IsRetrying: true, IsOnline: false, Percent: -1,
            DisplayPercent: 8 } && missing.LastKnownAt == now && TaskbarCapsule.OrderByPriority(retry)[0] == missing && peer.Percent == 65);
        Check("重试期间不触发提醒", NotificationPolicy.Evaluate(missing, new(), new(), now).Kind == BatteryAlertKind.None);
        var data = new TimelineData();
        BatteryTimeline.Record(data, [live, peer], now);
        BatteryTimeline.Record(data, retry, now.AddMinutes(2));
        Check("单次超时不写缓存电量或离线断点", data.Samples[live.Key] is [{ Percent: 8 }]);
        DevicePresence.Reconcile(retry, [live, peer], now.AddMinutes(2).AddSeconds(2));
        BatteryTimeline.Record(data, [live, peer], now.AddMinutes(2).AddSeconds(2));
        Check("复查成功即可继续放电段", data.Samples[live.Key] is [{ Percent: 8 }, { Percent: 8 }] &&
            data.Days[live.Key][0].DischargeTicks == TimeSpan.FromSeconds(122).Ticks);
        var noResponse = new DeviceReading { Key = live.Key, Name = live.Name };
        DevicePresence.Reconcile([live], [noResponse], now.AddMinutes(2.5));
        Check("接口在但读取失败也会复查", noResponse.IsRetrying && noResponse.SummaryLine.Contains("上次 8%"));
        var lost = new List<DeviceReading>();
        DevicePresence.Reconcile([noResponse], lost, now.AddMinutes(2.6));
        BatteryTimeline.Record(data, lost, now.AddMinutes(2.6));
        Check("复查仍未发现设备则移除并切断放电段", lost.Count == 0 && data.Samples[live.Key][^1].Percent == -1);
        DevicePresence.Reconcile([live], lost, now.AddHours(1));
        Check("长时间待机后不保留旧读数", lost.Count == 0);
        var asleep = new DeviceReading { Key = live.Key, Reason = OfflineReason.Sleeping };
        var disconnected = new DeviceReading { Key = peer.Key, Reason = OfflineReason.Disconnected };
        DevicePresence.Reconcile([live, peer], [asleep, disconnected], now.AddSeconds(1));
        Check("明确休眠或断开不重试", asleep.IsSleeping && disconnected.StateLabel == "已断开" &&
            asleep.DisplayPercent == -1 && disconnected.DisplayPercent == -1);
        var history = new Dictionary<string, BatteryHistory.Entry>();
        BatteryHistory.ApplyTo(history, [live], now);
        bool save = BatteryHistory.ApplyTo(history, [live], now.AddMinutes(9));
        BatteryHistory.ApplyTo(history, [asleep], now.AddMinutes(9.5));
        Check("相同电量的最后时间准确且保持写盘节流", !save && asleep.LastKnownAt == now.AddMinutes(9) &&
            BatteryHistory.ApplyTo(history, [live], now.AddMinutes(10)));
    }

    private static void TestBatteryTimeline()
    {
        Console.WriteLine("\n[按设备历史与续航预测]");
        var now = new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.FromHours(8));
        var reading = new DeviceReading { Key = "logitech:mouse", Percent = 88, IsOnline = true };
        var samples = Enumerable.Range(0, 73).Select(i => new BatterySample(now.AddHours(-6).AddMinutes(i * 5), 100 - i / 6, false)).ToList();
        var result = BatteryTimeline.Analyze(samples, reading, now);
        Check("连续放电：每小时 2%", Math.Abs((result.RatePerHour ?? 0) - 2) < 0.001);
        CheckEq("连续放电：剩余 44 小时", result.RemainingHours, (double?)44);
        CheckEq("足够长的放电段置信度高", result.Confidence, "高");
        CheckEq("固定 24 个小时桶", result.Hours.Count, 24);
        CheckEq("记录最低电量", result.MinPercent, 88);
        CheckEq("记录最高电量", result.MaxPercent, 100);
        Check("采样前的小时保持空白", result.Hours[0].Percent == -1);
        Check("跨时区以同一时刻分析", BatteryTimeline.Analyze(samples, reading, now.ToUniversalTime()).RatePerHour == result.RatePerHour);
        reading.IsCharging = true;
        CheckEq("充电时暂停预测", BatteryTimeline.Analyze(samples, reading, now).RemainingHours, null);
        reading.IsCharging = false;
        reading.ChargeStateKnown = false;
        CheckEq("未知充电状态暂停预测", BatteryTimeline.Analyze(samples, reading, now).RemainingHours, null);
        reading.ChargeStateKnown = true;
        reading.IsOnline = false;
        reading.Percent = -1;
        var sleeping = BatteryTimeline.Analyze(samples, reading, now.AddHours(3));
        CheckEq("离线不预测", sleeping.RemainingHours, null);
        Check("休眠桶延续最后电量", sleeping.Hours[^1].Percent == 88 && !sleeping.Hours[^1].HasReading);
        Check("分析不改写当前电量", reading.Percent == -1);
        reading.IsOnline = true;
        reading.Percent = 88;
        CheckEq("长读数间断不跨段估算", BatteryTimeline.Analyze(samples, reading, now.AddMinutes(11)).RemainingHours, null);
        var interrupted = samples.Append(new BatterySample(now.AddMinutes(-1), -1, null)).ToList();
        CheckEq("短离线也切断放电段", BatteryTimeline.Analyze(interrupted, reading, now).RemainingHours, null);
        var charging = samples.Append(new BatterySample(now.AddMinutes(-1), 88, true)).ToList();
        CheckEq("曾充电后重新积累", BatteryTimeline.Analyze(charging, reading, now).RemainingHours, null);
        reading.Percent = 90;
        CheckEq("电量回升切断放电段", BatteryTimeline.Analyze(samples, reading, now).RemainingHours, null);
        reading.Percent = 88;
        CheckEq("单一样本不预测", BatteryTimeline.Analyze(samples.TakeLast(1).ToList(), reading, now).RemainingHours, null);
        CheckEq("平坦电量不产生无穷续航", BatteryTimeline.Analyze(samples.Select(s => s with { Percent = 88 }).ToList(), reading, now).RemainingHours, null);
        CheckEq("空记录没有电量区间", BatteryTimeline.Analyze(Array.Empty<BatterySample>(), reading, now).MinPercent, -1);
        var second = samples.Select(s => s with { Percent = s.Percent - 20 }).ToList();
        var other = new DeviceReading { Percent = 68, IsOnline = true, Key = "atk:keyboard" };
        CheckEq("另一设备独立预测 34 小时", BatteryTimeline.Analyze(second, other, now).RemainingHours, (double?)34);
        reading.Percent = 0;
        var emptyBattery = samples.Select(s => s with { Percent = s.Percent - 88 }).ToList();
        CheckEq("0% 真实读数的预计剩余为零", BatteryTimeline.Analyze(emptyBattery, reading, now).RemainingHours, (double?)0);
        reading.Percent = 88;
        var map = new Dictionary<string, List<BatterySample>> { ["logitech:mouse"] = samples };
        var offline = new DeviceReading { Key = "logitech:unknown", Percent = -1 };
        CheckEq("单设备休眠标识回退", BatteryTimeline.ResolveKey(map, offline), "logitech:mouse");
        map["logitech:second"] = second;
        CheckEq("多台同品牌不混用历史", BatteryTimeline.ResolveKey(map, offline), "logitech:unknown");
        var missing = new TimelineData { Samples = { [reading.Key] = new(samples) } };
        BatteryTimeline.Record(missing, Array.Empty<DeviceReading>(), now.AddMinutes(1));
        CheckEq("拔掉接收器记录掉线", missing.Samples[reading.Key][^1].Percent, -1);
        BatteryTimeline.Record(missing, new[] { reading }, now.AddMinutes(2));
        CheckEq("短暂消失后重新积累", BatteryTimeline.Analyze(missing.Samples[reading.Key], reading, now.AddMinutes(2)).RemainingHours, null);
        var placeholders = new TimelineData();
        BatteryTimeline.Record(placeholders, new[] { offline }, now);
        CheckEq("未曾读到的占位设备不挤占历史", placeholders.Samples.Count, 0);
        var path = Path.Combine(Path.GetTempPath(), "battery-timeline-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(map));
            var migrated = BatteryTimeline.Load(path, now, out bool needsSave);
            var loaded = migrated.Samples;
            Check("旧版采样迁移为日汇总并保存", needsSave && migrated.Days[reading.Key] is [{ MinPercent: 88, MaxPercent: 100, Drain: 12 }]);
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(migrated));
            var resumed = BatteryTimeline.Load(path, now, out bool rebuilt);
            var next = new DeviceReading { Key = reading.Key, IsOnline = true, Percent = 87 };
            BatteryTimeline.Record(resumed, [next], now.AddMinutes(1));
            Check("同日重启只累计新降幅", !rebuilt && resumed.Days[reading.Key] is [{ Drain: 13, MinPercent: 87 }]);
            var restored = BatteryTimeline.Load(path, now.AddDays(3), out _);
            Check("重启后保留独立日汇总，原始样本按时清理", restored.Samples.Count == 0 && restored.Days.Count == 2 &&
                restored.Days[reading.Key].SequenceEqual(migrated.Days[reading.Key]));
            CheckEq("重启恢复两个独立设备", loaded.Count, 2);
            CheckEq("重启保留采样时间", loaded["logitech:mouse"][0].At, samples[0].At);
            CheckEq("重启后预测一致", BatteryTimeline.Analyze(loaded["logitech:mouse"], new DeviceReading { Percent = 88, IsOnline = true }, now).RemainingHours, (double?)44);
            var oldDay = new BatteryDay(DateOnly.FromDateTime(now.Date), 10, 90) { Drain = 30, ChargeStarts = 2 };
            var oldData = new TimelineData { Days = { [reading.Key] = [oldDay] }, Samples = { [reading.Key] =
                [new(now.AddMinutes(-10), 20, false), new(now.AddMinutes(-8), 21, true), new(now, 30, false)] } };
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(oldData));
            var upgraded = BatteryTimeline.Load(path, now, out bool filled);
            Check("旧日汇总只补充充电明细", filled && upgraded.Days[reading.Key] is [{ Drain: 30, ChargeStarts: 2,
                LastCharge: { SawStart: true, SawEnd: true, StartPercent: 21, LastPercent: 30 } }]);
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(upgraded));
            var saved = BatteryTimeline.Load(path, now.AddDays(3), out _);
            Check("原始样本过期后仍保留充电时长和电量", saved.Samples.Count == 0 &&
                saved.Days[reading.Key].SequenceEqual(upgraded.Days[reading.Key]));
            File.WriteAllText(path, "corrupt fixture");
            CheckEq("坏历史文件降级为空", BatteryTimeline.Load(path, now, out _).Samples.Count, 0);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
        var oversized = new Dictionary<string, List<BatterySample>>
        {
            ["test"] = Enumerable.Range(0, 7000).Select(i => new BatterySample(now.AddSeconds(-i), 50, false)).ToList(),
            ["old"] = new() { new(now.AddHours(-49), 60, false) },
            ["future"] = new() { new(now.AddHours(1), 60, false) },
            ["invalid"] = new() { new(now, 101, false) }
        };
        BatteryTimeline.Prune(new TimelineData { Samples = oversized }, now);
        CheckEq("每台设备样本有上限", oversized["test"].Count, BatteryTimeline.MaxSamples);
        CheckEq("清理过期、未来、非法读数", oversized.Count, 1);
        var many = Enumerable.Range(0, 70).ToDictionary(i => "test:" + i, i => new List<BatterySample> { new(now.AddMinutes(-i), 50, false) });
        BatteryTimeline.Prune(new TimelineData { Samples = many }, now);
        CheckEq("设备数量有上限", many.Count, BatteryTimeline.MaxDevices);
    }

    private static void TestBatteryTrend()
    {
        Console.WriteLine("\n[30 天日趋势]");
        var now = new DateTimeOffset(2028, 3, 1, 0, 12, 0, TimeSpan.FromHours(8));
        var data = new TimelineData();
        var mouse = new DeviceReading { Key = "ble:test", IsOnline = true };
        void Record(DateTimeOffset at, int percent, bool? charging)
        {
            mouse.Percent = percent;
            mouse.IsOnline = percent >= 0;
            mouse.ChargeStateKnown = charging.HasValue;
            mouse.IsCharging = charging == true;
            BatteryTimeline.Record(data, [mouse], at);
        }
        Record(now.AddDays(-30), 98, false);
        Record(now.AddDays(-29), 97, false);
        Record(now.AddDays(-5), 70, null);
        Record(now.AddDays(-5).AddMinutes(1), 68, null);
        Record(now.AddMinutes(-13), 60, false);
        Record(now.AddMinutes(-12), 58, false);
        Record(now.AddMinutes(-11), 59, true);
        Record(now.AddMinutes(-10), 62, true);
        Record(now.AddMinutes(-9), 62, false);
        Record(now.AddMinutes(-8), -1, null);
        Record(now.AddMinutes(-7), 40, false);
        Record(now, 38, false);
        Record(now, 38, false);
        var days = BatteryTrend.Window(data.Days[mouse.Key], now);
        Check("30 个自然日包含今天和闰日，最早只保留 29 天前", days.Count == 30 && days[0].MinPercent == 97 &&
            days[^2].Date == new DateOnly(2028, 2, 29) && data.Days[mouse.Key].Count == 4);
        Check("长间断和无读数日期留空", days[1].MinPercent == -1 && days[^2].Drain == null);
        Check("充电未知时保留观察到的降幅，充电次数和放电时长未知", days[^6] is { Drain: 2, ChargeStarts: null, DischargeTicks: 0 });
        Check("跨午夜降幅计入后一天，充电和掉线不虚增耗电", days[^1] is { Drain: 4, MinPercent: 38, MaxPercent: 62, ChargeStarts: 1 });
        var analysis = BatteryTimeline.Analyze(data.Samples[mouse.Key], mouse, now, data.Days[mouse.Key]);
        Check("小时耗电跳过离线时的下降，单独统计回升", analysis.Hours[^1] is { Drain: 4, Gain: 4, LastReading.Percent: 38 });
        Check("小时悬停含充放电状态与观察降幅", BatteryHistoryChart.Describe(analysis.Hours[^1]).Contains("放电中") &&
            BatteryHistoryChart.Describe(analysis.Hours[^1]).Contains("本小时耗电 4%"));
        Check("空白小时不编造读数", BatteryHistoryChart.Describe(analysis.Hours[0]).Contains("暂无记录"));
        Check("日详情显示放电时长及最近充电", BatteryHistoryChart.Describe(days[^1]).Contains("放电 8 分钟") &&
            BatteryHistoryChart.Describe(days[^1]).Contains("充电时长 2 分钟"));
        var later = BatteryTimeline.Analyze(data.Samples[mouse.Key], mouse, now.AddHours(2));
        Check("沿用柱只标示原读数和原采样时间", later.Hours[^1] is { HasReading: false, Drain: null, Gain: null } &&
            BatteryHistoryChart.Describe(later.Hours[^1]).Contains("沿用 38%") && later.Hours[^1].LastReading?.At == now);
        var cycle = BatteryTrend.Aggregate([new(now.AddMinutes(-20), 20, false), new(now.AddMinutes(-16), 21, true),
            new(now.AddMinutes(-10), 28, true), new(now.AddMinutes(-5), 33, false), new(now, 32, false),
            new(now.AddDays(1), 28, false), new(now.AddDays(1).AddMinutes(10), 27, false)]);
        var charge = BatteryTrend.LatestCharge(cycle);
        Check("跨午夜充电只计一次，累计充电后实际放电时长", cycle.Sum(d => d.ChargeStarts) == 1 &&
            charge is { SawStart: true, SawEnd: true, StartPercent: 21, LastPercent: 33 } &&
            charge.Last - charge.Start == TimeSpan.FromMinutes(11) && charge.UsageTicks == TimeSpan.FromMinutes(15).Ticks);
        var partial = BatteryTrend.Aggregate([new(now.AddMinutes(-30), 12, true), new(now.AddMinutes(-29), -1, null),
            new(now.AddMinutes(-3), 32, true), new(now, 35, false)]);
        Check("掉线前后的两次充电观察不拼接", BatteryTrend.LatestCharge(partial) is { SawStart: false, SawEnd: true, StartPercent: 32 });
        var fast = Enumerable.Range(0, 13).Select(i => new BatterySample(now.AddHours(-1).AddMinutes(i * 5), 50 - i, false)).ToList();
        var baseline = Enumerable.Range(2, 3).Select(i => new BatteryDay(DateOnly.FromDateTime(now.AddDays(-i).Date), 50, 98)
            { DischargeTicks = TimeSpan.FromHours(2).Ticks, DischargeDrop = i == 4 ? 48 : 4 }).ToList();
        Check("历史至少三天且使用中位数比较偏快", BatteryTimeline.Analyze(fast, mouse, now, baseline) is
            { FastDrain: true, RatePerHour: 12, UsualRate: 2 });
        Check("样本不足或状态未知不判断耗电偏快", !BatteryTimeline.Analyze(fast, mouse, now, baseline[..2]).FastDrain &&
            !BatteryTimeline.Analyze(fast.Select(s => s with { Charging = null }).ToList(), mouse, now, baseline).FastDrain);
        var slow = fast.Select(s => s with { Percent = s.At == now ? 38 : 39 }).ToList();
        Check("只掉一格时标注低置信度", BatteryTimeline.Analyze(slow, mouse, now, baseline) is { Confidence: "低", FastDrain: false });
        CheckEq("短暂观察不推算典型续航", BatteryTrend.TypicalHours(days), null);
        var discharge = BatteryTrend.Aggregate(Enumerable.Range(0, 7).Select(i =>
            new BatterySample(now.AddHours(-2).AddMinutes(10 * i), 100 - i, false)));
        Check("按持续放电时间和实际下降量折算典型续航", Math.Abs((BatteryTrend.TypicalHours(discharge) ?? 0) - 100.0 / 6) < 0.001);
        BatteryTimeline.Record(data, [], now.AddDays(30));
        CheckEq("整月未读到电量，清理过期日汇总", data.Days.Count, 0);
    }

    private static void TestTrayPromotion()
    {
        string path = @"Software\battery-tray\PromotionTests\" + Guid.NewGuid().ToString("N");
        const string executable = @"C:\fixture\battery-tray.exe";
        try
        {
            using (var root = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path))
            {
                using var mine = root.CreateSubKey("mine");
                mine.SetValue("ExecutablePath", executable.ToUpperInvariant());
                using var other = root.CreateSubKey("other");
                other.SetValue("ExecutablePath", @"C:\other\battery-tray.exe");
                other.SetValue("IsPromoted", 0);
            }
            Check("安装后可匹配当前路径并显示图标", TrayVisibilityService.TryPromote(path, executable));
            using var target = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path + @"\mine");
            using var otherTarget = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path + @"\other");
            CheckEq("当前应用设置为显示", target?.GetValue("IsPromoted"), 1);
            CheckEq("其它路径的应用保持原状", otherTarget?.GetValue("IsPromoted"), 0);
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(path, false); }
    }

    private static void TestDevelopmentMode()
    {
        Console.WriteLine("\n[本地开发隔离与退出信号]");
        string? previousMode = Environment.GetEnvironmentVariable("BATTERY_TRAY_DEVELOPMENT");
        string? previousDirectory = Environment.GetEnvironmentVariable("BATTERY_TRAY_DATA_DIRECTORY");
        string testDirectory = Path.Combine(Path.GetTempPath(), "battery-tray-dev-" + Guid.NewGuid().ToString("N"));
        string? previousAutostart = AutoStartService.RegisteredCommand;
        try
        {
            Environment.SetEnvironmentVariable("BATTERY_TRAY_DEVELOPMENT", "1");
            Environment.SetEnvironmentVariable("BATTERY_TRAY_DATA_DIRECTORY", testDirectory);
            Check("开发标志生效", AppIdentity.IsDevelopment);
            CheckEq("开发配置目录独立", AppIdentity.DataDirectory, testDirectory);
            CheckEq("开发设置存入独立目录", BatterySettings.ConfigPath, Path.Combine(testDirectory, "settings.json"));
            Check("开发版不启用开机启动", !AutoStartService.Enable() && !AutoStartService.IsEnabled());
            Check("开发版不关闭安装版自启", !AutoStartService.Disable());
            Check("开发版跳过安装器选择", AutoStartService.ConsumeInstallerChoice() == null);
            Check("开发版启动不登记构建路径", !AutoStartService.ResolveInitialState(true, true));
            CheckEq("安装版自启命令保留", AutoStartService.RegisteredCommand, previousAutostart);
            CheckEq("开发退出信号独立", ApplicationLifetime.ExitEventName, @"Local\battery-tray.dev.exit");
            Environment.SetEnvironmentVariable("BATTERY_TRAY_DATA_DIRECTORY", "relative-data");
            Check("相对目录使用开发默认位置", AppIdentity.DataDirectory.EndsWith("battery-tray-dev", StringComparison.Ordinal));
            Environment.SetEnvironmentVariable("BATTERY_TRAY_DEVELOPMENT", null);
            CheckEq("安装版忽略开发目录", AppIdentity.DataDirectory, Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "battery-tray"));
            CheckEq("安装版退出信号独立", ApplicationLifetime.ExitEventName, @"Local\battery-tray.exit");
            string eventName = @"Local\battery-tray-test-exit-" + Guid.NewGuid().ToString("N");
            Check("缺少退出实例时返回未运行", !ApplicationLifetime.TryRequestExit(eventName));
            using var signal = new EventWaitHandle(false, EventResetMode.ManualReset, eventName);
            Check("退出请求送达实例", ApplicationLifetime.TryRequestExit(eventName) && signal.WaitOne(0));
        }
        finally
        {
            Environment.SetEnvironmentVariable("BATTERY_TRAY_DEVELOPMENT", previousMode);
            Environment.SetEnvironmentVariable("BATTERY_TRAY_DATA_DIRECTORY", previousDirectory);
        }
    }

    private static void TestCapsulePlacement()
    {
        Console.WriteLine("\n[任务栏胶囊定位]");
        var wholeScreen = new UnmanagedMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        Check("全屏客户区隐藏任务栏胶囊", TaskbarInterop.CoversMonitor(wholeScreen, wholeScreen));
        var workspace = new UnmanagedMethods.RECT { Right = 1920, Bottom = 1032 };
        Check("最大化到工作区保留胶囊", !TaskbarInterop.CoversMonitor(wholeScreen, workspace));
        var rounded = new UnmanagedMethods.RECT { Top = 1, Right = 1919, Bottom = 1079 };
        Check("全屏允许物理像素取整误差", TaskbarInterop.CoversMonitor(wholeScreen, rounded));
        var partial = new UnmanagedMethods.RECT { Left = 100, Top = 100, Right = 1820, Bottom = 980 };
        Check("非全屏窗口不隐藏任务栏胶囊", !TaskbarInterop.CoversMonitor(wholeScreen, partial));
        Check("任务栏溢出面板不误判为全屏窗口", TaskbarInterop.IsTaskbarSurfaceClass(UnmanagedMethods.OverflowPanelClassName));
        Check("普通前台应用不按任务栏窗口忽略", !TaskbarInterop.IsTaskbarSurfaceClass("ApplicationWindow"));
        var bar = new UnmanagedMethods.RECT { Left = 0, Top = 1032, Right = 1920, Bottom = 1080 };
        CheckEq("任务栏内垂直居中", TaskbarInterop.Place(bar, 400, 36, 0).y, 1038);
        Check("非法位置值使用默认位置", TaskbarInterop.Place(bar, 400, 36, double.NaN).x > 0);
        var leftMonitor = new UnmanagedMethods.RECT { Left = -1920, Top = 0, Right = 0, Bottom = 1080 };
        Check("副屏全屏不影响主屏胶囊", !TaskbarInterop.CoversMonitor(wholeScreen, leftMonitor) &&
            TaskbarInterop.CoversMonitor(leftMonitor, leftMonitor));
        var leftBar = new UnmanagedMethods.RECT { Left = -1920, Top = 1032, Right = 0, Bottom = 1080 };
        var left = TaskbarInterop.Place(leftBar, 400, 36, 0.5);
        Check("负坐标任务栏内定位", left.x >= -1920 && left.x + 400 <= 0);
        var topBar = new UnmanagedMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 48 };
        CheckEq("顶部任务栏内垂直居中", TaskbarInterop.Place(topBar, 400, 36, 0).y, 6);
        var verticalBar = new UnmanagedMethods.RECT { Left = 0, Top = 0, Right = 48, Bottom = 1080 };
        CheckEq("垂直任务栏内部水平居中", TaskbarInterop.Place(verticalBar, 36, 200, 0.5).x, 6);
        CheckEq("垂直任务栏内部上端留白", TaskbarInterop.Place(verticalBar, 36, 200, 0).y, 8);
        var settings = System.Text.Json.JsonSerializer.Deserialize<BatterySettings>("{\"taskbar_capsules\":false,\"capsule_position_mode\":\"above\",\"capsule_position\":0.25}");
        Check("胶囊设置可恢复", settings is { TaskbarCapsules: false, CapsulePosition: 0.25 });
        CheckEq("新配置默认贴近托盘左侧", new BatterySettings().CapsulePosition, 1.0);
        var insetBar = new UnmanagedMethods.RECT { Left = 100, Top = 1032, Right = 1820, Bottom = 1080 };
        foreach (double position in new[] { 0, 0.5, 1 })
        {
            var placed = TaskbarInterop.Place(insetBar, 400, 36, position);
            Check("胶囊四边在任务栏内部 " + position, placed.x >= insetBar.Left && placed.x + 400 <= insetBar.Right &&
                placed.y >= insetBar.Top && placed.y + 36 <= insetBar.Bottom);
        }
        foreach (int count in new[] { 2, 3, 12 })
        {
            double origin = count * TaskbarCapsule.CapsulePitch - TaskbarCapsule.CalculateStackWidth(count);
            CheckEq($"{count} 台设备最右侧无需平移", TaskbarCapsule.FoldedOffset(count - 1, origin), 0.0);
            CheckEq($"{count} 台设备靠左受限时首张保持原位", TaskbarCapsule.FoldedOffset(0, 0), 0.0);
            Check($"{count} 台设备从横向堆叠原位展开", Enumerable.Range(0, count).All(i =>
                3 + TaskbarCapsule.CapsulePitch * i + TaskbarCapsule.FoldedOffset(i, origin) ==
                origin + TaskbarCapsule.CalculateStackCapsuleX(i)));
        }
        CheckEq("三设备堆叠横向错位宽度", TaskbarCapsule.CalculateStackWidth(3), 118.0);
        CheckEq("低电量卡片位于堆叠左侧", TaskbarCapsule.CalculateStackCapsuleX(0), 3.0);
        CheckEq("后层设备从统一堆叠间距展开", TaskbarCapsule.CalculateStackCapsuleX(2), 27.0);
        CheckEq("胶囊为完整电量数字增加内宽", TaskbarCapsule.CapsulePitch - TaskbarCapsule.CapsuleWidth, 6.0);
        var capsuleBounds = new System.Windows.Rect(0, 0, 240, 36);
        Check("展开后外侧点击触发收起", TaskbarCapsule.ShouldCollapseForOutsideClick(
            capsuleBounds, new System.Windows.Point(241, 18), insideCard: false));
        Check("展开后胶囊内点击保持展开", !TaskbarCapsule.ShouldCollapseForOutsideClick(
            capsuleBounds, new System.Windows.Point(120, 18), insideCard: false));
        Check("切换详情卡片趋势时保持展开", !TaskbarCapsule.ShouldCollapseForOutsideClick(
            capsuleBounds, new System.Windows.Point(120, -180), insideCard: true));
        var tray = new UnmanagedMethods.RECT { Left = 1571, Top = 1032, Right = 1920, Bottom = 1080 };
        var safeArea = TaskbarInterop.ExcludeNotificationArea(bar, new[] { tray }, 8);
        CheckEq("预留右侧通知区域与间隔", safeArea.Right, 1563);
        var currentCapsule = new UnmanagedMethods.RECT { Left = 1400, Top = 1038, Right = 1510, Bottom = 1074 };
        Check("托盘子控件短暂不可见时保留安全位置", TaskbarInterop.CanKeepCurrentCapsulePosition(true,
            currentCapsule, bar, default));
        Check("可见通知区域覆盖胶囊时不保留位置", !TaskbarInterop.CanKeepCurrentCapsulePosition(true,
            currentCapsule, bar, new UnmanagedMethods.RECT { Left = 1450, Top = 1032, Right = 1920, Bottom = 1080 }));
        Check("当前胶囊隐藏时不重用旧位置", !TaskbarInterop.CanKeepCurrentCapsulePosition(false,
            currentCapsule, bar, default));
        var docked = TaskbarInterop.Place(safeArea, 150, 36, 1);
        CheckEq("只保留 8 像素通知区间隔", tray.Left - docked.x - 150, 8);
        foreach (double anchor in new[] { 0.5, 1 })
        {
            var foldedPosition = TaskbarInterop.Place(safeArea, 150, 36, anchor);
            var expandedPosition = TaskbarInterop.Place(safeArea, 500, 36, anchor);
            CheckEq("展开向左延伸且右边缘固定 " + anchor, foldedPosition.x + 150, expandedPosition.x + 500);
        }
        foreach (double position in new[] { -1, 0, 0.95, 1, 2 })
        {
            var placed = TaskbarInterop.Place(safeArea, 400, 36, position);
            var capsule = new UnmanagedMethods.RECT { Left = placed.x, Top = placed.y, Right = placed.x + 400, Bottom = placed.y + 36 };
            Check("拖动与默认位置不覆盖托盘 " + position, !TaskbarInterop.Intersects(capsule, tray) && capsule.Right <= safeArea.Right);
        }
        var enlargedTray = tray;
        enlargedTray.Left = 1350;
        CheckEq("通知图标增加时让出更多空间", TaskbarInterop.ExcludeNotificationArea(bar, new[] { enlargedTray }, 8).Right, 1342);
        var trayOnLeftMonitor = new UnmanagedMethods.RECT { Left = -349, Top = 1032, Right = 0, Bottom = 1080 };
        CheckEq("负坐标屏幕避开托盘", TaskbarInterop.ExcludeNotificationArea(leftBar, new[] { trayOnLeftMonitor }, 8).Right, -357);
        var leftTray = new UnmanagedMethods.RECT { Left = 0, Top = 1032, Right = 250, Bottom = 1080 };
        CheckEq("左侧通知区域也可避让", TaskbarInterop.ExcludeNotificationArea(bar, new[] { leftTray }, 8).Left, 258);
        var floatingOverflow = new UnmanagedMethods.RECT { Left = 1500, Top = 700, Right = 1920, Bottom = 1000 };
        CheckEq("托盘展开面板不误判为栏内占用", TaskbarInterop.ExcludeNotificationArea(bar, new[] { floatingOverflow }, 8).Right, 1920);
        var verticalTray = new UnmanagedMethods.RECT { Left = 0, Top = 900, Right = 48, Bottom = 1080 };
        CheckEq("垂直任务栏避让底部通知区", TaskbarInterop.ExcludeNotificationArea(verticalBar, new[] { verticalTray }, 8).Bottom, 892);
        var clock = new UnmanagedMethods.RECT { Left = 1840, Top = 1032, Right = 1910, Bottom = 1080 };
        CheckEq("合并托盘时钟区域", TaskbarInterop.ExcludeNotificationArea(bar, new[] { tray, clock }, 8).Right, 1563);
        string configDir = Path.Combine(Path.GetTempPath(), "battery-tray-capsule-settings-" + Guid.NewGuid().ToString("N"));
        string configPath = Path.Combine(configDir, "settings.json");
        Directory.CreateDirectory(configDir);
        try
        {
            File.WriteAllText(configPath, "{\"capsule_placement_version\":7,\"capsule_position_mode\":\"above\",\"capsule_position\":0.31,\"autostart\":true,\"interval\":45,\"taskbar_capsules\":false,\"enabled_sources\":[\"atk\"]}");
            string original = File.ReadAllText(configPath);
            var preview = BatterySettings.Load(configPath, persistMigration: false);
            Check("布局自检读取旧模式但不落盘", preview.CapsulePosition == 0.31 && File.ReadAllText(configPath) == original);
            var migrated = BatterySettings.Load(configPath);
            string migratedJson = File.ReadAllText(configPath);
            Check("旧版上方模式已清理", !migratedJson.Contains("capsule_position_mode"));
            Check("迁移保留任意版本、位置和其它设置", migrated is
                {
                    CapsulePlacementVersion: 7,
                    CapsulePosition: 0.31,
                    Autostart: true,
                    Interval: 45,
                    TaskbarCapsules: false
                } && !migratedJson.Contains("enabled_sources"));
            var saved = System.Text.Json.JsonSerializer.Deserialize<BatterySettings>(migratedJson);
            Check("迁移结果落盘", saved is { CapsulePlacementVersion: 7, CapsulePosition: 0.31 });
            Check("重复加载保持迁移结果", BatterySettings.Load(configPath) is
                { CapsulePlacementVersion: 7, CapsulePosition: 0.31 });
            File.WriteAllText(configPath, "{\"capsule_placement_version\":99,\"capsule_position_mode\":\"above\",\"capsule_position\":0.95,\"interval\":60}");
            var future = BatterySettings.Load(configPath);
            Check("任意版本旧模式清理且保留显式位置", future is
                { CapsulePlacementVersion: 99, CapsulePosition: 0.95, Interval: 60 } &&
                !File.ReadAllText(configPath).Contains("capsule_position_mode"));
            File.WriteAllText(configPath, "{\"capsule_position_mode\":\"above\",\"capsule_position\":2,\"capsule_placement_version\":1}");
            Check("异常位置恢复为默认且清理模式", BatterySettings.Load(configPath) is
                { CapsulePosition: 1, CapsulePlacementVersion: 2 } &&
                !File.ReadAllText(configPath).Contains("capsule_position_mode"));
            File.WriteAllText(configPath, "{\"capsule_position_mode\":\"inside\",\"capsule_position\":0.95,\"capsule_placement_version\":1}");
            Check("旧默认位置改为贴近托盘左侧并清理模式", BatterySettings.Load(configPath) is
                { CapsulePosition: 1, CapsulePlacementVersion: 2 } &&
                !File.ReadAllText(configPath).Contains("capsule_position_mode"));
            File.WriteAllText(configPath, "{\"capsule_position\":0.95,\"capsule_placement_version\":2,\"interval\":60}");
            Check("新版本显式位置不被误迁移", BatterySettings.Load(configPath) is
                { CapsulePosition: 0.95, CapsulePlacementVersion: 2, Interval: 60 });
            File.WriteAllText(configPath, "{\"acrylic_enabled\":false,\"interval\":60}");
            var solid = BatterySettings.Load(configPath);
            Check("旧版关闭毛玻璃保留纯色及其他偏好", solid.Material == WindowMaterial.Solid && solid.Interval == 60);
            File.WriteAllText(configPath, "{\"acrylic_enabled\":true}");
            CheckEq("旧版启用毛玻璃保留亚克力", BatterySettings.Load(configPath).Material, WindowMaterial.Acrylic);
            solid.Material = WindowMaterial.Mica;
            solid.Save(configPath);
            Check("重启恢复 Mica 且不再写旧开关", BatterySettings.Load(configPath).Material == WindowMaterial.Mica &&
                !File.ReadAllText(configPath).Contains("acrylic_enabled"));
        }
        finally
        {
            File.Delete(configPath);
            Directory.Delete(configDir);
        }
        var devices = new List<DeviceReading>
        {
            new() { Name = "offline", Percent = -1 },
            new() { Name = "high", Percent = 90, IsOnline = true },
            new() { Name = "lowest", Percent = 10, IsOnline = true },
            new() { Name = "empty", Percent = 0, IsOnline = true }
        };
        var ordered = TaskbarCapsule.OrderByPriority(devices);
        CheckEq("0% 设备在最上层", ordered[0].Name, "empty");
        CheckEq("按电量递增排列", ordered[1].Name, "lowest");
        CheckEq("离线设备最后显示", ordered[^1].Name, "offline");
    }

    /// <summary>
    /// 「这次读取到底有没有读到东西」的判定自检。
    ///
    /// 存在理由：这是「鼠标在用却显示离线」那次修复的核心判定。
    /// 罗技读取路径原先单次失败就直接标离线，实测间隔 2 秒连跑 30 次有 7 次
    /// 整轮无应答（约 23%），而紧接着重试几乎必定成功。是否重试全靠这个函数
    /// 判断，它判错了修复就等于没做 —— 而且不会报错，只会安静地继续误报离线。
    /// </summary>
    private static void TestReaderOutputDetection()
    {
        Console.WriteLine();
        Console.WriteLine("[读取器输出判定]");

        // 正常读数
        Check("读到电量算有效",
                LogitechProvider.ContainsReading("PRO X Wireless: 76% · 放电中 · 满"));
        Check("充电中也算有效",
                LogitechProvider.ContainsReading("PRO X Wireless: 55% · 充电中（慢充）"));

        // 读取器读不到时打印的提示语 —— 这是最容易误判成「有内容」的一种
        Check("提示语不算有效读数",
                !LogitechProvider.ContainsReading("未读到电量（鼠标可能正在休眠，动一下再试）"));
        Check("空输出不算有效读数",
                !LogitechProvider.ContainsReading(""));
        Check("纯空白不算有效读数",
                !LogitechProvider.ContainsReading("   \n  \n"));

        // 越界百分比不应被当成有效读数（否则会重试无意义，还会显示错值）
        Check("超过100不算有效读数",
                !LogitechProvider.ContainsReading("PRO X Wireless: 150% · 放电中"));

        // 设备名含数字与百分号的坑：电量只在冒号之后找
        Check("设备名含百分号仍能识别",
                LogitechProvider.ContainsReading("G502 100% Edition: 76% · 放电中"));

        // 多行输出里只要有一行可解析就算读到
        Check("多行中有一行有效即可",
                LogitechProvider.ContainsReading("未读到电量\nPRO X Wireless: 76% · 放电中"));
    }

    // ───────────── 无电池设备排除 ─────────────

    /// <summary>
    /// 「纯有线、无电池」的设备不得被当成电量设备列出来。
    ///
    /// 存在理由：ATK provider 的入选依据是「厂商 ID 属于 ATK」，这对无线设备
    /// 成立，对 USB 供电的有线键盘毫无意义。实测插上 RS 63 Air（373B:126B，
    /// 纯有线无电池）之后，它被当成电量设备列出，且因为读不到电量而显示
    /// 「已休眠/离线」——一句纯粹的假话，还会让用户去找一根不需要的充电线。
    /// 更糟的是它和 Z87 共用产品名，列表里出现两条一模一样的条目。
    ///
    /// 同时钉住反面：**不能**因为「读不到电量」就排除设备。真正有电池的
    /// 设备休眠时同样读不到，那样会让它们彻底从列表里消失。
    /// </summary>
    private static void TestWiredDeviceExclusion()
    {
        Console.WriteLine();
        Console.WriteLine("[无电池设备排除]");

        var wired = new Hid.HidInterface { VendorId = 0x373B, ProductId = 0x126B };
        Check("RS 63 Air（纯有线）被排除",
                AtkProvider.IsKnownWiredNoBattery(wired));

        var wireless = new Hid.HidInterface { VendorId = 0x373B, ProductId = 0x1012 };
        Check("Z87 接收器（无线）不被排除",
                !AtkProvider.IsKnownWiredNoBattery(wireless));

        // 同厂商但未知 PID：必须保留，不能凭「ATK 厂商」一刀切
        var unknown = new Hid.HidInterface { VendorId = 0x373B, ProductId = 0x9999 };
        Check("未知型号不被误排除",
                !AtkProvider.IsKnownWiredNoBattery(unknown));

        // 同 PID 但别的厂商：也不该命中
        var otherVendor = new Hid.HidInterface { VendorId = 0x1234, ProductId = 0x126B };
        Check("撞 PID 的其他厂商不受影响",
                !AtkProvider.IsKnownWiredNoBattery(otherVendor));
    }

    private static void TestAppIdentityMigration()
    {
        Console.WriteLine("\n[应用改名与配置迁移]");
        CheckEq("应用名", AppIdentity.Name, "battery-tray");
        CheckEq("主程序文件名", AppIdentity.ExecutableName, "battery-tray.exe");
        CheckEq("旧版单实例兼容", AppIdentity.MutexName, "multi_tray_SingleInstance");
        CheckEq("通知应用身份稳定", AppIdentity.AppUserModelId, "yixing233.BatteryTray");
        Check("通知应用身份不含空白", !AppIdentity.AppUserModelId.Any(char.IsWhiteSpace));

        string modelKeyPath = @"Software\battery-tray\Tests\AppUserModelId\" + Guid.NewGuid().ToString("N");
        try
        {
            using var modelKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(modelKeyPath)!;
            Check("首次写入通知身份与图标",
                AppIdentity.ApplyUserModelRegistration(modelKey, AppIdentity.Name, @"C:\fixture\app.png"));
            CheckEq("通知显示名", modelKey.GetValue("DisplayName"), "battery-tray");
            CheckEq("通知来源图标指向固定文件", modelKey.GetValue("IconUri"), @"C:\fixture\app.png");
            Check("相同的身份信息不重复写入",
                !AppIdentity.ApplyUserModelRegistration(modelKey, AppIdentity.Name, @"C:\fixture\app.png"));
            Check("图标位置变化时更新身份",
                AppIdentity.ApplyUserModelRegistration(modelKey, AppIdentity.Name, @"C:\fixture\updated.png"));
            CheckEq("更新后的来源图标", modelKey.GetValue("IconUri"), @"C:\fixture\updated.png");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(modelKeyPath, false);
        }

        string root = Path.Combine(Path.GetTempPath(), "battery-tray-migration-" + Guid.NewGuid());
        string oldDir = Path.Combine(root, AppIdentity.LegacyName);
        string newDir = Path.Combine(root, AppIdentity.Name);
        try
        {
            AppIdentity.MigrateLegacyData(root);
            Check("没有旧文件时不创建新目录", !Directory.Exists(newDir));
            Directory.CreateDirectory(oldDir);
            File.WriteAllText(Path.Combine(oldDir, "settings.json"), "旧设置");
            File.WriteAllText(Path.Combine(oldDir, "battery-history.json"), "旧电量记录");
            File.WriteAllText(Path.Combine(oldDir, "unrelated.txt"), "其它文件");
            AppIdentity.MigrateLegacyData(root);
            CheckEq("迁移旧设置", File.ReadAllText(Path.Combine(newDir, "settings.json")), "旧设置");
            CheckEq("迁移电量记录", File.ReadAllText(Path.Combine(newDir, "battery-history.json")), "旧电量记录");
            Check("保留旧文件", File.Exists(Path.Combine(oldDir, "settings.json")));
            Check("仅迁移指定文件", !File.Exists(Path.Combine(newDir, "unrelated.txt")));

            File.WriteAllText(Path.Combine(newDir, "settings.json"), "新设置");
            File.Delete(Path.Combine(newDir, "battery-history.json"));
            AppIdentity.MigrateLegacyData(root);
            CheckEq("已有新设置优先", File.ReadAllText(Path.Combine(newDir, "settings.json")), "新设置");
            CheckEq("部分迁移可补齐", File.ReadAllText(Path.Combine(newDir, "battery-history.json")), "旧电量记录");
            AppIdentity.MigrateLegacyData(root);
            CheckEq("重复迁移保持新设置", File.ReadAllText(Path.Combine(newDir, "settings.json")), "新设置");
        }
        finally
        {
            // 只清理本测试创建的目录与文件。
            foreach (string dir in new[] { oldDir, newDir })
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.GetFiles(dir)) File.Delete(file);
                Directory.Delete(dir);
            }
            if (Directory.Exists(root)) Directory.Delete(root);
        }
    }

    // ───────────── 断言辅助 ─────────────

    private static void Check(string label, bool condition)
    {
        if (condition) { _passed++; }
        else { _failed++; _failures.Add(label); }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref _ticks);
        public void Advance(TimeSpan duration) => Interlocked.Add(ref _ticks, duration.Ticks);
    }

    private static void CheckEq(string label, object? actual, object? expected)
    {
        bool ok = Equals(actual, expected);
        if (ok) { _passed++; }
        else
        {
            _failed++;
            _failures.Add($"{label} (实际={actual}, 期望={expected})");
        }
    }

    // ───────────── 迈从 ─────────────

    private static void TestMchose()
    {
        Console.WriteLine("\n[迈从 MCHOSE]");

        // 请求帧构造：头固定为 55 65 01，其余为 0
        var req = Protocols.BuildMchoseRequest(64);
        CheckEq("请求长度", req.Length, 64);
        CheckEq("请求[0]", req[0], (byte)0x55);
        CheckEq("请求[1]", req[1], (byte)0x65);
        CheckEq("请求[2]", req[2], (byte)0x01);
        CheckEq("请求[3..] 全为 0", req[3], (byte)0x00);
        CheckEq("请求末字节为 0", req[63], (byte)0x00);

        // 长度不足时应拒绝而不是产生越界
        bool threw = false;
        try { Protocols.BuildMchoseRequest(2); }
        catch (ArgumentOutOfRangeException) { threw = true; }
        Check("长度 2 应抛异常", threw);

        // 正常响应：电量 82，状态 1
        var good = new byte[] { 0x55, 0x65, 82, 0x01 };
        Check("正常帧解析成功", Protocols.TryParseMchose(good, out int p1, out byte s1));
        CheckEq("电量", p1, 82);
        CheckEq("状态码", s1, (byte)0x01);

        // 边界：0 与 100 都应接受（0 可能真的意味着耗尽）
        Check("电量 0 可解析", Protocols.TryParseMchose(
            new byte[] { 0x55, 0x65, 0, 0x00 }, out int p0, out _));
        CheckEq("电量 0 值", p0, 0);
        Check("电量 100 可解析", Protocols.TryParseMchose(
            new byte[] { 0x55, 0x65, 100, 0x03 }, out int p100, out _));
        CheckEq("电量 100 值", p100, 100);

        // 101 与 255 超出合理范围，必须拒绝（否则会把噪声当电量）
        Check("电量 101 应拒绝", !Protocols.TryParseMchose(
            new byte[] { 0x55, 0x65, 101, 0x00 }, out _, out _));
        Check("电量 255 应拒绝", !Protocols.TryParseMchose(
            new byte[] { 0x55, 0x65, 255, 0x00 }, out _, out _));

        // 帧头不符
        Check("错帧头应拒绝", !Protocols.TryParseMchose(
            new byte[] { 0xAA, 0x65, 50, 0x00 }, out _, out _));
        Check("错第二字节应拒绝", !Protocols.TryParseMchose(
            new byte[] { 0x55, 0x66, 50, 0x00 }, out _, out _));

        // 长度不足与 null
        Check("长度 3 应拒绝", !Protocols.TryParseMchose(
            new byte[] { 0x55, 0x65, 50 }, out _, out _));
        Check("null 应拒绝", !Protocols.TryParseMchose(null, out _, out _));

        // 状态码映射：**基于真机双向采样**，不是猜测。
        //
        // 采样证据（--diag-mchose watch）：
        //   插上充电器、电量 30%，连续 6 次  → [3]=0x00
        //   明确放电使用，连续 15+ 次        → [3]=0x02
        //
        // 历史教训：旧映射把 1/2 当归零为「充电中」、3 当「已充满」，
        // 是照抄上游后凭字面猜的，**两个方向都错了** —— 真实的 0x02 是放电，
        // 界面因此在用户一直放电时永远显示「充电中」。
        CheckEq("充电态文案", Protocols.MchoseStatusText(0x00).text, "充电中");
        Check("充电态判为充电", Protocols.MchoseStatusText(0x00).charging);
        CheckEq("放电态文案", Protocols.MchoseStatusText(0x02).text, "放电中");
        Check("放电态不判为充电", !Protocols.MchoseStatusText(0x02).charging);

        // 常量与映射必须一致（防止将来只改一处）
        CheckEq("充电常量", Protocols.MchoseStatusCharging, (byte)0x00);
        CheckEq("放电常量", Protocols.MchoseStatusDischarging, (byte)0x02);

        // 未观测到的取值一律不下结论，由界面显示「状态未知」。
        // 尤其 0x01/0x03：旧猜测把 3 当「已充满」，无任何依据。
        foreach (byte st in new byte[] { 1, 3, 4, 9, 0xFF })
        {
            var (text, charging) = Protocols.MchoseStatusText(st);
            CheckEq($"未观测状态{st} 不给出文案", text, "");
            Check($"未观测状态{st} 不判为充电", !charging);
        }
    }

    // ───────────── ATK 协议 1 ─────────────

    private static void TestAtk1()
    {
        Console.WriteLine("\n[ATK 协议 1]");

        var req = Protocols.BuildAtk1Request();
        CheckEq("请求长度", req.Length, 17);
        CheckEq("请求[0]=ReportID", req[0], (byte)0x08);
        CheckEq("请求[1]", req[1], (byte)0x04);
        CheckEq("请求[16]", req[16], (byte)0x49);

        var req2 = Protocols.BuildAtk1Request(0x5A);
        CheckEq("自定义 ReportID", req2[0], (byte)0x5A);
        CheckEq("自定义时长不变", req2.Length, 17);

        // 正常响应：电量在 [6]
        var good = new byte[17];
        good[6] = 77;
        Check("正常帧解析成功", Protocols.TryParseAtk1(good, out int p));
        CheckEq("电量", p, 77);

        // 电量 0 视为无效（未充上电的设备不会报 0；报 0 多为空帧）
        var zero = new byte[17];
        Check("电量 0 应判定无效", !Protocols.TryParseAtk1(zero, out _));

        // 超范围
        var over = new byte[17];
        over[6] = 101;
        Check("电量 101 应判定无效", !Protocols.TryParseAtk1(over, out _));
        over[6] = 255;
        Check("电量 255 应判定无效", !Protocols.TryParseAtk1(over, out _));

        // 边界 1 与 100 有效
        var low = new byte[17];
        low[6] = 1;
        Check("电量 1 有效", Protocols.TryParseAtk1(low, out int p1));
        CheckEq("电量 1 值", p1, 1);
        var high = new byte[17];
        high[6] = 100;
        Check("电量 100 有效", Protocols.TryParseAtk1(high, out int p100));
        CheckEq("电量 100 值", p100, 100);

        // 长度不足与 null
        Check("长度 6 应判定无效", !Protocols.TryParseAtk1(new byte[6], out _));
        Check("null 应判定无效", !Protocols.TryParseAtk1(null, out _));
    }

    // ───────────── ATK 协议 2 ─────────────

    private static void TestAtk2()
    {
        Console.WriteLine("\n[ATK 协议 2]");

        var wireless = Protocols.BuildAtk2Request(wired: false);
        CheckEq("无线请求长度", wireless.Length, 64);
        CheckEq("无线请求[0]=ReportID", wireless[0], (byte)0x08);
        CheckEq("无线请求[1]=0x7D", wireless[1], (byte)0x7D);
        CheckEq("无线请求[2]=0x72", wireless[2], (byte)0x72);
        CheckEq("无线请求[3]=0x02", wireless[3], (byte)0x02);
        CheckEq("无线请求[5]=0x01", wireless[5], (byte)0x01);
        CheckEq("无线请求[6]=0x07", wireless[6], (byte)0x07);
        CheckEq("无线请求[7]=0x01", wireless[7], (byte)0x01);

        var wired = Protocols.BuildAtk2Request(wired: true);
        CheckEq("有线请求[1]=0x7C", wired[1], (byte)0x7C);
        CheckEq("有线请求[5]=0x00", wired[5], (byte)0x00);

        // 正常响应：需 [1]=0x72 且 [5]=0x07，电量在 [7]
        var good = new byte[64];
        good[1] = 0x72;
        good[5] = 0x07;
        good[7] = 55;
        Check("正常帧解析成功", Protocols.TryParseAtk2(good, out int p, out bool rel));
        CheckEq("电量", p, 55);
        Check("标记为可靠", rel);

        // 缺少响应头校验时必须拒绝 —— 这是最容易误判的地方：
        // 只看 [7] 会把任意噪声当成电量
        var noHeader = new byte[64];
        noHeader[7] = 55;
        Check("缺 [1]=0x72 应拒绝", !Protocols.TryParseAtk2(noHeader, out _, out _));

        var noMarker = new byte[64];
        noMarker[1] = 0x72;
        noMarker[7] = 55;
        Check("缺 [5]=0x07 应拒绝", !Protocols.TryParseAtk2(noMarker, out _, out _));

        // 响应头正确但电量不合理
        var badVal = new byte[64];
        badVal[1] = 0x72;
        badVal[5] = 0x07;
        badVal[7] = 0;
        Check("电量 0 应拒绝", !Protocols.TryParseAtk2(badVal, out _, out _));
        badVal[7] = 101;
        Check("电量 101 应拒绝", !Protocols.TryParseAtk2(badVal, out _, out _));

        // 边界
        badVal[7] = 1;
        Check("电量 1 有效", Protocols.TryParseAtk2(badVal, out int p1, out _));
        CheckEq("电量 1 值", p1, 1);
        badVal[7] = 100;
        Check("电量 100 有效", Protocols.TryParseAtk2(badVal, out int p100, out _));
        CheckEq("电量 100 值", p100, 100);

        // 长度不足与 null
        Check("长度 7 应拒绝", !Protocols.TryParseAtk2(new byte[7], out _, out _));
        Check("null 应拒绝", !Protocols.TryParseAtk2(null, out _, out _));
    }

    // ───────────── 回显防护 ─────────────

    /// <summary>
    /// 实测本机 ATK Z87 键盘（373B:1012）会把请求帧**原样回送**：
    ///     发送 04 7D 72 02 00 01 07 01 … → 收到 04 7D 72 02 00 01 07 01 …
    /// 若不识别这种回显，请求里的字节会被当成电量
    /// （回显的 [7]=0x01 会被误报成「1%」）。
    /// 这里验证：回显被拒绝，而正常应答不被误伤。
    /// </summary>
    private static void TestEchoRejection()
    {
        Console.WriteLine("\n[回显防护]");

        // 本机 ATK 的真实回显样本（无线帧）
        var sent = Protocols.BuildAtk2Request(wired: false, reportId: 0x04);
        var echo = (byte[])sent.Clone();
        Check("回显应被识别", IsEcho(sent, echo));

        // 关键：若不做回显判定，这个回显会被当成什么？
        // 回显 [1]=0x7D 而协议2要求 [1]=0x72，因此响应头校验已经能挡住它 ——
        // 这是第二道防线，值得单独确认。
        var resp = Protocols.TryParseAtk2(echo, out int pct, out bool rel);
        Check("回显不应被协议2接受", !resp);
        Check("回显不应给出电量", pct == -1);
        Check("回显不应标记为可靠", !rel);

        // 首字节（Report ID）被设备改写时，仍应认出是回显
        var echo2 = (byte[])sent.Clone();
        echo2[0] = 0x00;
        Check("Report ID 被改写仍应识别为回显", IsEcho(sent, echo2));

        // 正常应答不应被误判为回显
        var good = new byte[64];
        good[1] = 0x72;
        good[5] = 0x07;
        good[7] = 55;
        Check("正常应答不应被当成回显", !IsEcho(sent, good));

        // 只有首字节不同、其余相同的短帧不应触发（长度不足 3 无法判定）
        Check("过短帧不判定为回显", !IsEcho(new byte[] { 0x01, 0x02 },
                                            new byte[] { 0x01, 0x02 }));

        // 协议1 的回显：写 [1]=0x04 后读回同样的 0x04
        var atk1 = Protocols.BuildAtk1Request(0x5A);
        var atk1Echo = (byte[])atk1.Clone();
        Check("协议1 回显应被识别", IsEcho(atk1, atk1Echo));
        Check("协议1 全零回显不含电量",
            !Protocols.TryParseAtk1(new byte[17], out _));
    }

    /// <summary>与 AtkProvider.LooksLikeEcho 相同的判定（忽略首字节）。</summary>
    private static bool IsEcho(byte[] sent, byte[] received)
    {
        int n = Math.Min(sent.Length, received.Length);
        if (n <= 2) return false;
        for (int i = 1; i < n; i++)
        {
            if (sent[i] != received[i]) return false;
        }
        return true;
    }

    // ───────────── ATK Z87 键盘 ─────────────

    /// <summary>
    /// 用抓包实录的字节验证 Z87 键盘协议。
    ///
    /// 真机实测的唯一成功样本（`--diag-atk` 实录，64 字节中的前 10 字节）：
    ///     04 11 00 1A 00 00 00 00 64 02 …
    /// 索引       0  1  2  3  4  5  6  7  8  9
    /// 首字节 0x04 等于 Report ID，故载荷整体后移一位（b=1）：
    ///   [b+2]=[3]=0x1A 命令码 ✓   [b+7]=[8]=0x64(100) 电量   [b+8]=[9]=0x02 状态
    /// </summary>
    private static void TestAtkKeyboard()
    {
        Console.WriteLine("\n[ATK Z87 键盘]");

        // 真机实录样本：按抓包逐字节构造，不做任何「看起来合理」的假设
        var real = new byte[64];
        real[0] = 0x04; real[1] = 0x11; real[2] = 0x00; real[3] = 0x1A;
        real[8] = 0x64; real[9] = 0x02;

        Check("真机样本应解析成功", Protocols.TryParseAtkKbdPower(real, out int p, out bool chg));
        CheckEq("真机样本电量", p, 100);
        CheckEq("真机样本状态", chg, true);

        // 缓冲区首字节被驱动剥掉（无 Report ID）时也应能解析：b=0
        var noRid = new byte[63];
        Array.Copy(real, 1, noRid, 0, 63);
        Check("无 Report ID 前缀也应解析",
            Protocols.TryParseAtkKbdPower(noRid, out int p2, out _));
        CheckEq("无 Report ID 前缀电量", p2, 100);

        // 放电态：[b+8]==0 不得标成充电中
        var discharging = (byte[])real.Clone();
        discharging[9] = 0x00;
        Check("放电态应解析成功",
            Protocols.TryParseAtkKbdPower(discharging, out int p3, out bool chg3));
        CheckEq("放电态电量", p3, 100);
        CheckEq("放电态不应标充电", chg3, false);

        // 命令码不符：设备拒绝命令时会把 [2] 回成 0xFF（驱动源码里 0xFF = error）
        var rejected = (byte[])real.Clone();
        rejected[3] = 0xFF;
        Check("命令码 0xFF 应拒绝", !Protocols.TryParseAtkKbdPower(rejected, out _, out _));

        // 前导帧的应答（命令码 0x1B）不应被当成电量帧。
        // 实测 LED 帧应答：04 01 00 1B 18 00 00 00 00 01 … → [8]=0x00 [9]=0x01
        var ledFrame = new byte[64];
        ledFrame[0] = 0x04; ledFrame[1] = 0x01; ledFrame[3] = 0x1B;
        ledFrame[4] = 0x18; ledFrame[9] = 0x01;
        Check("LED 前导帧不应被当成电量",
            !Protocols.TryParseAtkKbdPower(ledFrame, out _, out _));

        // 边界：0% 视为无效（未充上电的设备不会报 0）
        var zero = (byte[])real.Clone();
        zero[8] = 0x00;
        Check("电量 0 应视为无效", !Protocols.TryParseAtkKbdPower(zero, out _, out _));

        // 越界截断
        var over = (byte[])real.Clone();
        over[8] = 0xFF;
        Check("越界电量应解析但截断为 100",
            Protocols.TryParseAtkKbdPower(over, out int p4, out _));
        CheckEq("越界电量截断值", p4, 100);

        // 长度不足与 null
        Check("长度 8 应拒绝", !Protocols.TryParseAtkKbdPower(new byte[8], out _, out _));
        Check("null 应拒绝", !Protocols.TryParseAtkKbdPower(null, out _, out _));
    }

    /// <summary>
    /// 验证 17 帧前导序列复现抓包。
    ///
    /// 抓包实录（每条载荷首 3 字节）：
    ///   01 00 1b / 02 00 1b / … 0e 00 1b / 0f 00 03 / 10 00 03 / 11 00 1a
    /// LED 帧 [4..5] 为 16 位小端偏移，逐帧 +0x18。
    /// </summary>
    private static void TestAtkKeyboardSequence()
    {
        Console.WriteLine("\n[ATK Z87 前导序列]");

        var frames = Protocols.BuildAtkKbdSequence();

        CheckEq("帧数应为 17", frames.Count, 17);
        CheckEq("帧长应为 64", frames[0].Length, Protocols.AtkKbdFrameLength);

        // 序号：1..17 全局递增
        for (int i = 0; i < frames.Count; i++)
            CheckEq($"第 {i + 1} 帧序号", frames[i][1], (byte)(i + 1));

        // 报告号恒为 4，[2] 恒为 0
        Check("报告号恒为 4", frames.All(f => f[0] == 4));
        Check("保留字节恒为 0", frames.All(f => f[2] == 0x00));

        // 前 14 帧是 LED 矩阵，命令码 0x1B，偏移逐帧 +0x18
        for (int i = 0; i < 14; i++)
        {
            var f = frames[i];
            CheckEq($"LED 帧 {i + 1} 命令码", f[3], (byte)0x1B);
            CheckEq($"LED 帧 {i + 1} [4]", f[4], (byte)0x18);
            int offset = i * 0x18;
            int got = f[5] | (f[6] << 8);
            CheckEq($"LED 帧 {i + 1} 偏移", got, offset);
        }

        // 抓包逐字核对关键帧
        CheckEq("第 1 帧载荷 [2..4]", $"00 {frames[0][3]:X2} {frames[0][4]:X2}", "00 1B 18");
        CheckEq("第 2 帧偏移", frames[1][5], (byte)0x18);
        CheckEq("第 14 帧偏移低字节", frames[13][5], (byte)0x38);
        CheckEq("第 14 帧偏移高字节", frames[13][6], (byte)0x01);

        // 第 15/16 帧是键盘信息（cmd 0x03）
        CheckEq("第 15 帧命令码", frames[14][3], (byte)0x03);
        CheckEq("第 15 帧 [4]", frames[14][4], (byte)0x18);
        CheckEq("第 16 帧命令码", frames[15][3], (byte)0x03);
        CheckEq("第 16 帧 [4]", frames[15][4], (byte)0x0E);
        CheckEq("第 16 帧 [5]", frames[15][5], (byte)0x18);

        // 最后一帧才是电量命令
        CheckEq("末帧命令码", frames[16][3], Protocols.AtkKbdPowerCmd);

        // 自定义帧长（诊断用 32）也应成立
        var thin = Protocols.BuildAtkKbdSequence(32);
        CheckEq("自定义帧长帧数", thin.Count, 17);
        CheckEq("自定义帧长", thin[0].Length, 32);
        CheckEq("自定义帧长末帧命令码", thin[16][3], Protocols.AtkKbdPowerCmd);
    }

    // ───────────── 档位文案 ─────────────

    private static void TestLevelText()
    {
        Console.WriteLine("\n[档位文案]");
        CheckEq("-1 未知", Protocols.LevelText(-1), "未知");
        CheckEq("0 极低", Protocols.LevelText(0), "极低");
        CheckEq("5 极低", Protocols.LevelText(5), "极低");
        CheckEq("6 偏低", Protocols.LevelText(6), "偏低");
        CheckEq("20 偏低", Protocols.LevelText(20), "偏低");
        CheckEq("21 一般", Protocols.LevelText(21), "一般");
        CheckEq("50 一般", Protocols.LevelText(50), "一般");
        CheckEq("51 良好", Protocols.LevelText(51), "良好");
        CheckEq("80 良好", Protocols.LevelText(80), "良好");
        CheckEq("81 充足", Protocols.LevelText(81), "充足");
        CheckEq("100 充足", Protocols.LevelText(100), "充足");
    }

    // ───────────── 低电量通知去重 ─────────────

    private static void TestNotifyDedup()
    {
        Console.WriteLine("\n[低电量通知]");

        // 正常触发：低于阈值、未充电、与上次不同
        Check("15% 阈值20 应通知",
            Protocols.ShouldNotify(15, false, 20, -1));
        // 已通知过同一电量，不再重复
        Check("15% 已通知过则不再通知",
            !Protocols.ShouldNotify(15, false, 20, 15));
        // 电量继续下降，应再次通知
        Check("降到 12% 应再次通知",
            Protocols.ShouldNotify(12, false, 20, 15));
        // 充电中不通知
        Check("充电中不通知",
            !Protocols.ShouldNotify(15, true, 20, -1));
        // 高于阈值不通知
        Check("25% 超阈值不通知",
            !Protocols.ShouldNotify(25, false, 20, -1));
        // 恰好等于阈值应通知
        Check("恰好 20% 应通知",
            Protocols.ShouldNotify(20, false, 20, -1));
        // 未读到电量不通知
        Check("-1 不通知",
            !Protocols.ShouldNotify(-1, false, 20, -1));
        // 严重阈值也走同一逻辑
        Check("5% 严重阈值应通知",
            Protocols.ShouldNotify(5, false, 10, -1));
    }

    private static void TestNotificationPolicy()
    {
        Console.WriteLine("\n[提醒策略]");
        Check("静默时段跨午夜生效", NotificationPolicy.IsQuietTime(
            new TimeSpan(23, 30, 0), 22 * 60, 8 * 60));
        Check("静默时段结束后恢复", !NotificationPolicy.IsQuietTime(
            new TimeSpan(8, 0, 0), 22 * 60, 8 * 60));
        Check("静默起止相同表示不启用", !NotificationPolicy.IsQuietTime(
            new TimeSpan(12, 0, 0), 60, 60));

        var settings = new BatterySettings
        {
            LowThreshold = 20,
            CriticalThreshold = 10,
            NotifyCooldownMinutes = 30,
            NotifyChargeComplete = true,
        };
        var tracked = new Dictionary<string, NotificationPolicy.TrackedAlert>();
        var now = new DateTime(2026, 12, 16, 12, 0, 0);
        var low = new DeviceReading { Kind = DeviceKind.Mouse, Name = "PRO X Wireless", Key = "logitech:mouse", Percent = 15, IsOnline = true };
        var first = NotificationPolicy.Evaluate(low, settings, tracked, now);
        CheckEq("低电量触发提醒", first.Kind, BatteryAlertKind.Low);
        Check("低电量提醒含设备类别、读数和型号", first.Title == "鼠标电量偏低 · 15%" &&
            first.Message == "PRO X Wireless · 建议及时充电");
        var estimated = new DeviceReading
        {
            Kind = DeviceKind.Headset, Name = "V9 PRO", Key = "headset", IsOnline = true,
            Percent = 8, IsEstimated = true, Analysis = new BatteryAnalysis { RemainingHours = 0.5 }
        };
        var critical = NotificationPolicy.Evaluate(estimated, settings, tracked, now);
        Check("严重提醒标明估算电量及续航", critical.Title == "耳机电量告急 · 约 8%" &&
            critical.Message == "V9 PRO · 续航约 30 分钟，请尽快充电");
        estimated.Name = new string('A', 46) + "🎧 Wireless";
        estimated.Percent = 0;
        var empty = NotificationPolicy.Evaluate(estimated, settings, tracked, now);
        Check("长设备名截断时保留完整字符与充电建议，零电量不显示续航", empty.Message == new string('A', 46) + "… · 请尽快充电");
        tracked[low.Key] = new(low.Percent, now, false);

        var blocked = NotificationPolicy.Evaluate(low, settings, tracked, now.AddMinutes(10));
        CheckEq("同电量不重复提醒", blocked.Kind, BatteryAlertKind.None);
        var lower = new DeviceReading { Name = "mouse", Key = "logitech:mouse", Percent = 12, IsOnline = true };
        CheckEq("冷却时间内电量下降也暂缓", NotificationPolicy.Evaluate(
            lower, settings, tracked, now.AddMinutes(10)).Kind, BatteryAlertKind.None);
        CheckEq("冷却结束后电量下降重新提醒", NotificationPolicy.Evaluate(
            lower, settings, tracked, now.AddMinutes(31)).Kind, BatteryAlertKind.Low);
        Check("静默与全屏延后不改写去重状态", NotificationPolicy.Evaluate(
            lower, settings, tracked, now.AddMinutes(31)).Kind == BatteryAlertKind.Low);

        var chargingFull = new DeviceReading
        {
            Name = "mouse", Key = "logitech:mouse", Percent = 100, IsOnline = true, IsCharging = true,
        };
        var seen = NotificationPolicy.Evaluate(chargingFull, settings, tracked, now.AddHours(1));
        Check("记录充满前的充电状态", seen.Kind == BatteryAlertKind.None && seen.SawChargingFull);
        tracked[chargingFull.Key] = new(chargingFull.Percent, seen.ChargingFullSince, true);
        var full = new DeviceReading
        {
            Name = "mouse", Key = "logitech:mouse", Percent = 100, IsOnline = true, IsCharging = false,
        };
        CheckEq("充满后拔电提醒", NotificationPolicy.Evaluate(
            full, settings, tracked, now.AddHours(1).AddMinutes(1)).Kind,
            BatteryAlertKind.ChargeComplete);
        CheckEq("严重阈值提醒", NotificationPolicy.Evaluate(
            new DeviceReading { Name = "mouse", Key = "logitech:mouse", Percent = 5, IsOnline = true },
            settings, new(), now).Kind, BatteryAlertKind.Critical);

        var pinnedDevices = new List<DeviceReading>
        {
            new() { Name = "high", Key = "a", Percent = 90, IsOnline = true },
            new() { Name = "low", Key = "b", Percent = 10, IsOnline = true },
        };
        CheckEq("固定设备排在最低电量前", TaskbarCapsule.OrderByPriority(pinnedDevices, new[] { "a" })[0].Key, "a");
        CheckEq("未固定时仍按电量排序", TaskbarCapsule.OrderByPriority(pinnedDevices)[0].Key, "b");

        var normalized = System.Text.Json.JsonSerializer.Deserialize<BatterySettings>(
            "{\"notify_cooldown_minutes\":-5,\"tray_display_mode\":\"invalid\",\"pinned_device_keys\":[\"a\",\"a\",\"\"]}");
        Check("异常提醒与显示设置会恢复默认", normalized != null && normalized.NormalizeNotificationSettings() &&
            normalized.NotifyCooldownMinutes == 30 && normalized.TrayDisplayMode == "lowest" &&
            normalized.PinnedDeviceKeys.SequenceEqual(new[] { "a" }));
    }

    private static void TestTimeInput()
    {
        Console.WriteLine("\n[时间输入]");
        Check("HH:mm 正常解析", TimeInput.TryParse("22:30", out int minutes) && minutes == 22 * 60 + 30);
        Check("允许一位小时", TimeInput.TryParse("8:05", out minutes) && minutes == 8 * 60 + 5);
        Check("全角冒号可解析", TimeInput.TryParse("08：00", out minutes) && minutes == 8 * 60);
        Check("前后空白可忽略", TimeInput.TryParse("  09:15 ", out minutes) && minutes == 9 * 60 + 15);
        Check("小时越界拒绝", !TimeInput.TryParse("24:00", out _));
        Check("分钟越界拒绝", !TimeInput.TryParse("08:60", out _));
        Check("缺分钟拒绝", !TimeInput.TryParse("08", out _));
        Check("非法字符拒绝", !TimeInput.TryParse("ab:cd", out _));
        Check("空输入拒绝", !TimeInput.TryParse("", out _));
        CheckEq("格式化补零", TimeInput.Format(8 * 60), "08:00");
    }

    // ───────────── 休眠前电量记忆 ─────────────

    /// <summary>
    /// 纯逻辑自检：不碰文件系统，直接喂合成的读数列表。
    ///
    /// 需求（用户逐字）：「设备休眠的时候增加小字显示休眠之前的最后一次电量」。
    /// 这里要守住三件事：
    ///   1) 在线读数会被记住，离线时能取回；
    ///   2) 回填只写 LastKnownPercent，**绝不动 Percent**（否则大号数字
    ///      会用旧值冒充当前值，比不显示更糟）；
    ///   3) 键对不上时只有唯一候选才回退，多个候选宁可放弃。
    /// </summary>
    private static void TestBatteryHistory()
    {
        Console.WriteLine("\n[休眠前电量]");

        var now = new DateTime(2026, 1, 10, 12, 0, 0);

        // ── 1. 在线读到 → 记住 → 离线回填 ──
        var map = new Dictionary<string, BatteryHistory.Entry>();
        var online = new List<DeviceReading>
        {
            new() { Name = "PRO X Wireless", Key = "logitech:PRO X Wireless",
                    Percent = 77, IsOnline = true }
        };
        Check("在线读数应触发落盘", BatteryHistory.ApplyTo(map, online, now));
        CheckEq("在线读数被记住", map["logitech:PRO X Wireless"].Percent, 77);

        var offline = new List<DeviceReading>
        {
            new() { Name = "罗技设备", Key = "logitech:unknown",
                    Percent = -1, IsOnline = false }
        };
        BatteryHistory.ApplyTo(map, offline, now.AddMinutes(30));
        CheckEq("唯一候选可回退（键从设备名退化成 unknown）",
                offline[0].LastKnownPercent, 77);
        CheckEq("回填时不动当前读数", offline[0].Percent, -1);
        CheckEq("休眠时显示唯一匹配的罗技型号", offline[0].Name, online[0].Name);
        CheckEq("休眠与唤醒沿用同一个设备标识", offline[0].Key, online[0].Key);
        Check("HasLastKnown 成立", offline[0].HasLastKnown);
        CheckEq("小字文案",
                BatteryHistory.Describe(offline[0].LastKnownPercent,
                                        offline[0].LastKnownAt, now.AddHours(2)),
                "上次 77% · 2 小时前");

        // ── 2. 有多个候选时不猜 ──
        var map2 = new Dictionary<string, BatteryHistory.Entry>
        {
            ["logitech:A"] = new() { Percent = 50, At = now },
            ["logitech:B"] = new() { Percent = 60, At = now },
        };
        var amb = new List<DeviceReading>
        {
            new() { Name = "罗技设备", Key = "logitech:unknown",
                    Percent = -1, IsOnline = false }
        };
        BatteryHistory.ApplyTo(map2, amb, now);
        CheckEq("多候选不张冠李戴", amb[0].LastKnownPercent, -1);
        CheckEq("多个罗技型号时保留通用名称", amb[0].Name, "罗技设备");
        Check("多候选时 HasLastKnown 为假", !amb[0].HasLastKnown);

        // ── 3. 精确命中优先于回退 ──
        var map3 = new Dictionary<string, BatteryHistory.Entry>
        {
            ["logitech:A"] = new() { Percent = 50, At = now },
            ["logitech:B"] = new() { Percent = 60, At = now },
        };
        var exact = new List<DeviceReading>
        {
            new() { Name = "A", Key = "logitech:A", Percent = -1, IsOnline = false }
        };
        BatteryHistory.ApplyTo(map3, exact, now);
        CheckEq("精确命中取自己的记录", exact[0].LastKnownPercent, 50);

        // ── 4. 过期记录不再使用 ──
        var stale = new Dictionary<string, BatteryHistory.Entry>
        {
            ["logitech:A"] = new() { Percent = 50, At = now },
        };
        var later = new List<DeviceReading>
        {
            new() { Name = "A", Key = "logitech:A", Percent = -1, IsOnline = false }
        };
        BatteryHistory.ApplyTo(stale, later,
            now.AddDays(BatteryHistory.MaxAgeDays + 1));
        CheckEq("超过 MaxAgeDays 不再回填", later[0].LastKnownPercent, -1);
        Check("过期记录被清出表", !stale.ContainsKey("logitech:A"));

        // ── 5. 在线时绝不使用历史值（哪怕表里有） ──
        var map5 = new Dictionary<string, BatteryHistory.Entry>
        {
            ["logitech:A"] = new() { Percent = 50, At = now },
        };
        var live = new List<DeviceReading>
        {
            new() { Name = "A", Key = "logitech:A", Percent = 90, IsOnline = true }
        };
        BatteryHistory.ApplyTo(map5, live, now.AddMinutes(1));
        Check("在线设备不回填历史", live[0].LastKnownPercent == -1);
        Check("在线设备 HasLastKnown 为假", !live[0].HasLastKnown);
        CheckEq("在线读数覆盖旧记录", map5["logitech:A"].Percent, 90);

        // ── 6. 没有记忆的离线设备仍显示 --% ──
        var empty = new List<DeviceReading>
        {
            new() { Name = "X", Key = "mchose:xxx", Percent = -1, IsOnline = false }
        };
        BatteryHistory.ApplyTo(new Dictionary<string, BatteryHistory.Entry>(),
                               empty, now);
        CheckEq("无记忆时不回填", empty[0].LastKnownPercent, -1);
        Check("无记忆时 HasLastKnown 为假", !empty[0].HasLastKnown);

        // ── 7. 时间文案 ──
        CheckEq("刚刚", BatteryHistory.FormatAge(now.AddSeconds(-20), now), "刚刚");
        CheckEq("分钟", BatteryHistory.FormatAge(now.AddMinutes(-5), now), "5 分钟前");
        CheckEq("小时", BatteryHistory.FormatAge(now.AddHours(-3), now), "3 小时前");
        CheckEq("天", BatteryHistory.FormatAge(now.AddDays(-2), now), "2 天前");
        CheckEq("未来时间按刚刚处理",
                BatteryHistory.FormatAge(now.AddMinutes(5), now), "刚刚");
        CheckEq("无时间戳时只显示电量",
                BatteryHistory.Describe(42, null, now), "上次 42%");

        var typedHistory = new Dictionary<string, BatteryHistory.Entry>();
        var keyboard = LogitechProvider.ParseReaderOutput("Mystery: 67% · 放电中 · [type=0]", []);
        BatteryHistory.ApplyTo(typedHistory, keyboard, now);
        typedHistory = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, BatteryHistory.Entry>>(
            System.Text.Json.JsonSerializer.Serialize(typedHistory))!;
        var sleepingKeyboard = new List<DeviceReading> { DeviceReading.Offline("罗技设备", DeviceKind.Other, "HID++") };
        sleepingKeyboard[0].Key = "logitech:unknown";
        BatteryHistory.ApplyTo(typedHistory, sleepingKeyboard, now.AddMinutes(1));
        Check("休眠和重启保留上报的类型", sleepingKeyboard[0] is { Name: "Mystery", Kind: DeviceKind.Keyboard, Percent: -1, LastKnownPercent: 67 });
        var samePercent = new List<DeviceReading> { new() { Key = keyboard[0].Key, Kind = DeviceKind.Mouse, IsOnline = true, Percent = 67 } };
        Check("电量未变时也保存类型更新", BatteryHistory.ApplyTo(typedHistory, samePercent, now.AddMinutes(2)) &&
            typedHistory[keyboard[0].Key].Kind == DeviceKind.Mouse);
        var legacy = System.Text.Json.JsonSerializer.Deserialize<BatteryHistory.Entry>("{\"percent\":50,\"at\":\"2026-01-10T12:00:00\"}");
        Check("旧历史兼容可选类型字段", legacy is { Percent: 50, Kind: null });
    }

    // ───────────── 检查更新 ─────────────

    /// <summary>
    /// 检查更新的版本比较自检。
    ///
    /// 只选择当前应用的安装包，并验证版本比较、HTML 解析与 HTTP 查询流程。
    /// </summary>
    private static void TestInstallerStartupChoice()
    {
        string path = @"Software\battery-tray\Tests\" + Guid.NewGuid().ToString("N");
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path);
            Check("未安装选择时保持原有设置", AutoStartService.ConsumeInstallerChoice(path) == null);
            key.SetValue("PendingAutostart", "1");
            Check("安装器勾选自启可读取", AutoStartService.ConsumeInstallerChoice(path) == true);
            Check("安装器选择只应用一次", AutoStartService.ConsumeInstallerChoice(path) == null);
            key.SetValue("PendingAutostart", "0");
            Check("安装器取消自启可读取", AutoStartService.ConsumeInstallerChoice(path) == false);
            key.SetValue("PendingAutostart", "");
            Check("未勾选复选框可读取", AutoStartService.ConsumeInstallerChoice(path) == false);
            key.SetValue("PendingAutostart", "invalid");
            Check("异常安装器值保持原有设置", AutoStartService.ConsumeInstallerChoice(path) == null);
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKey(path, false); }
    }

    private static void TestUpdateChecker()
    {
        Console.WriteLine("\n[检查更新]");
        CheckEq("解析绝对地址 tag", UpdateChecker.ParseTagFromLocation(
            "https://github.com/yixing233/logi-tray/releases/tag/v1.4.0"), "v1.4.0");
        CheckEq("解析相对地址 tag", UpdateChecker.ParseTagFromLocation(
            "/yixing233/logi-tray/releases/tag/v1.4.0?expanded=true"), "v1.4.0");
        Check("空地址没有 tag", UpdateChecker.ParseTagFromLocation(null) == null);

        var assets = new List<string>
        {
            "multi-tray-v9.9.9-setup.exe",
            "logi-tray-v9.9.9-setup.exe",
            "logi-tray-lite-v9.9.9-setup.exe",
            "battery-tray-preview-v9.9.9-setup.exe",
            "battery-tray-v1.2.5.zip",
            "battery-tray-v1.2.5-setup.exe",
        };
        CheckEq("只选择 battery-tray 安装包", UpdateChecker.ParseAssetVersion(assets, AppIdentity.Name), "1.2.5");
        Check("同版本没有更新", UpdateChecker.CompareVersions(
            UpdateChecker.ParseAssetVersion(assets, AppIdentity.Name), "1.2.5") == 0);
        Check("新版可以被识别", UpdateChecker.CompareVersions(
            UpdateChecker.ParseAssetVersion(assets, AppIdentity.Name), "1.2.4") > 0);
        Check("旧应用安装包不参与更新", UpdateChecker.ParseAssetVersion(
            new[] { "multi-tray-v9.9.9-setup.exe", "logi-tray-v9.9.9-setup.exe" }, AppIdentity.Name) == null);
        Check("旧 ZIP 不参与更新", UpdateChecker.ParseAssetVersion(
            new[] { "battery-tray-v9.9.9.zip" }, AppIdentity.Name) == null);
        Check("相近名称不参与更新", UpdateChecker.ParseAssetVersion(
            new[] { "battery-tray-preview-v9.9.9-setup.exe" }, AppIdentity.Name) == null);
        Check("空列表没有资产版本", UpdateChecker.ParseAssetVersion(null, AppIdentity.Name) == null);
        Check("空前缀没有资产版本", UpdateChecker.ParseAssetVersion(assets, null) == null);
        CheckEq("识别 MSI 安装包", UpdateChecker.ParseAssetVersion(
            new[] { "battery-tray-v1.8.1-setup.msi" }, AppIdentity.Name), "1.8.1");
        Check("其它品牌 MSI 不参与更新", UpdateChecker.ParseAssetVersion(
            new[] { "multi-tray-v9.9.9-setup.msi" }, AppIdentity.Name) == null);
        Check("相近名称 MSI 不参与更新", UpdateChecker.ParseAssetVersion(
            new[] { "battery-tray-preview-v9.9.9-setup.msi" }, AppIdentity.Name) == null);
        Check("MSI 文件名必须完整匹配", UpdateChecker.ParseAssetVersion(
            new[] { "battery-tray-v1.8.1-setup.msi.backup" }, AppIdentity.Name) == null);

        string html = "<li><span>battery-tray-v1.2.5-setup.exe</span></li>"
                    + "<li><span>multi-tray-v9.9.9-setup.exe</span></li>"
                    + "<li><span>battery-tray-v1.2.5-setup.exe</span></li>"
                    + "<li><span>battery-tray-v1.8.1-setup.msi</span></li>";
        var names = UpdateChecker.ParseAssetNames(html);
        CheckEq("资产名去重", names.Count, 3);
        Check("抽到当前应用资产", names.Contains("battery-tray-v1.2.5-setup.exe"));
        Check("抽到 MSI 资产", names.Contains("battery-tray-v1.8.1-setup.msi"));
        Check("无资产页面返回空列表", UpdateChecker.ParseAssetNames("<html></html>").Count == 0);
        Check("1.10.0 > 1.9.0", UpdateChecker.CompareVersions("1.10.0", "1.9.0") > 0);
        Check("2.0.0 > 1.99.99", UpdateChecker.CompareVersions("2.0.0", "1.99.99") > 0);
        CheckEq("缺位补 0", UpdateChecker.CompareVersions("1.2", "1.2.0"), 0);
        Check("null 视为 0.0.0", UpdateChecker.CompareVersions(null, "0.0.0") == 0);
        Check("查询失败保持未解析状态", !new UpdateChecker.ReleaseLookup { Tag = "v1.4.0" }.AssetsResolved);
        TestUpdateCheckerHttpFlow();
    }

    /// <summary>
    /// 用一个进程内的最小 HTTP 桩服务器跑通 LookupAsync 的两步请求：
    /// /releases/latest 必须返回 302（客户端禁止自动跟随），
    /// 再用 Location 里的 tag 去取 /releases/expanded_assets/&lt;tag&gt; 的 HTML。
    /// </summary>
    private static void TestUpdateCheckerHttpFlow()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            listener.Start();
        }
        catch
        {
            Check("HTTP 端到端（桩服务器启动失败，跳过）", true);
            return;
        }

        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var stop = new CancellationTokenSource();

        var server = new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = listener.AcceptTcpClient();
                }
                catch
                {
                    return;
                }

                try
                {
                    using (client)
                    using (var stream = client.GetStream())
                    {
                        // 读到请求行即可
                        var buf = new byte[4096];
                        int n = stream.Read(buf, 0, buf.Length);
                        string req = Encoding.ASCII.GetString(buf, 0, n);
                        string path = req.Split(' ').Length > 1 ? req.Split(' ')[1] : "";

                        string response;
                        if (path.StartsWith("/releases/latest", StringComparison.Ordinal))
                        {
                            // 关键：302 且 Location 含 /releases/tag/
                            response = "HTTP/1.1 302 Found\r\n"
                                     + $"Location: http://127.0.0.1:{port}/releases/tag/v1.4.0\r\n"
                                     + "Content-Length: 0\r\nConnection: close\r\n\r\n";
                        }
                        else if (path.StartsWith("/releases/expanded_assets/v1.4.0", StringComparison.Ordinal))
                        {
                            // 旧应用与相近名称排在当前应用前面，仍应选择当前资产。
                            const string body =
                                "<li><span class=\"text-bold\">multi-tray-v9.9.9-setup.exe</span></li>" +
                                "<li><span class=\"text-bold\">battery-tray-preview-v9.9.9-setup.exe</span></li>" +
                                "<li><span class=\"text-bold\">battery-tray-v1.2.0-setup.exe</span></li>";
                            response = "HTTP/1.1 200 OK\r\n"
                                     + "Content-Type: text/html; charset=utf-8\r\n"
                                     + $"Content-Length: {Encoding.UTF8.GetByteCount(body)}\r\n"
                                     + "Connection: close\r\n\r\n" + body;
                        }
                        else
                        {
                            response = "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                        }

                        var bytes = Encoding.UTF8.GetBytes(response);
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush();
                    }
                }
                catch
                {
                    // 单个连接失败不影响断言
                }
            }
        })
        { IsBackground = true };
        server.Start();

        string saved = UpdateChecker.BaseUrl;
        try
        {
            UpdateChecker.BaseUrl = $"http://127.0.0.1:{port}";

            var lookup = UpdateChecker.LookupAsync("battery-tray", "self-test", 5)
                .GetAwaiter().GetResult();

            Check("端到端：能取到发布信息", lookup != null);
            CheckEq("端到端：从 302 解析出 tag", lookup?.Tag, "v1.4.0");
            Check("端到端：资产列表已解析", lookup?.AssetsResolved == true);
            CheckEq("端到端：多品牌版版本号", lookup?.AssetVersion, "1.2.0");
            CheckEq("端到端：资产文件名", lookup?.AssetName, "battery-tray-v1.2.0-setup.exe");
            Check("端到端：不误判为有新版本",
                    UpdateChecker.CompareVersions(lookup?.AssetVersion, "1.2.0") <= 0);

            var missing = UpdateChecker.LookupAsync("missing-tray", "self-test", 5)
                .GetAwaiter().GetResult();
            Check("端到端：没有对应资产仍视为已解析", missing?.AssetsResolved == true);
            Check("端到端：没有对应资产时版本为空", missing?.AssetVersion == null);
        }
        finally
        {
            UpdateChecker.BaseUrl = saved;
            stop.Cancel();
            try { listener.Stop(); } catch { }
        }
    }
}
