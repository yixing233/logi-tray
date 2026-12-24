using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>
/// battery-tray：多品牌键盘、鼠标与耳机电量托盘工具。
/// 使用 WPF 亚克力界面，支持电量显示、休眠前电量与低电量预警。
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        bool enableRefreshDiagnostics = args.Contains("--diag-refresh", StringComparer.Ordinal);
        if (args.Length > 0)
        {
            // 命令行模式下强制 UTF-8 输出。
            //
            // 只设 Console.OutputEncoding 不够：本项目是 WinExe（GUI 子系统），
            // 设置 OutputEncoding 会让 .NET 重建 stdout 写入器且拿不到有效句柄，
            // 结果是**输出被整个吞掉**（实测重定向时 0 字节）。
            // 因此用 SetOut 接管 stdout。详见 ConsoleSession。
            ConsoleSession.UseUtf8Output();

            switch (args[0])
            {
                case "--test-protocols":
                    return ProtocolTests.Run();
                case "--quit":
                    return ApplicationLifetime.TryRequestExit() ? 0 : 3;
                case "--list":
                    return ListDevices();
                case "--diag-atk":
                case "--probe-atk":
                case "--probe-atk-web":
                case "--probe-z87":
                case "--probe-proto1":
                case "--probe-transport":
                    return AtkDiagnostics.Run();
                case "--diag-mchose":
                    return MchoseDiagnostics.Run(args.Length > 1 && args[1] == "watch");
                case "--diag-refresh":
                    break;
                case "--check-update":
                    return CheckUpdate();
                case "--show-details":
                    return ShowDetailsOnce();
                case "--show-settings":
                    return ShowSettingsOnce();
                case "--help":
                case "-h":
                    PrintHelp();
                    return 0;
            }
        }

        // 单实例：多开会导致托盘出现两个图标、通知重复
        using var mutex = new Mutex(true, AppIdentity.MutexName, out bool created);
        if (!created) return 0;

        AppIdentity.ConfigureNotificationIdentity();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        AppIdentity.MigrateLegacyData();
        using var refreshDiagnostics = enableRefreshDiagnostics ? RefreshDiagnostics.Enable() : null;
        bool configExisted = System.IO.File.Exists(BatterySettings.ConfigPath);
        var settings = BatterySettings.Load();
        DeviceReader.Configure(settings);
        if (AutoStartService.ConsumeInstallerChoice() is bool selectedAutostart)
        {
            settings.Autostart = selectedAutostart;
            AutoStartService.Apply(selectedAutostart);
            settings.Save();
            configExisted = true;
        }
        AutoStartService.MigrateLegacyEntry(settings.Autostart, configExisted);
        settings.Autostart = AutoStartService.ResolveInitialState(settings.Autostart, configExisted);
        ThemeService.SetThemeMode(settings.ThemeMode);
        ThemeService.SetMaterial(settings.Material);

        var context = new TrayContext(settings, app);
        using var exitSignal = new EventWaitHandle(false, EventResetMode.ManualReset, ApplicationLifetime.ExitEventName);
        var exitWait = ThreadPool.RegisterWaitForSingleObject(exitSignal, (_, _) =>
        {
            if (!app.Dispatcher.HasShutdownStarted) app.Dispatcher.BeginInvoke(context.ExitApp);
        }, null, Timeout.Infinite, executeOnlyOnce: true);

        app.Startup += (_, _) =>
        {
            context.Start();
            if (args.Contains("--after-install", StringComparer.Ordinal))
                _ = TrayVisibilityService.PromoteAfterInstallAsync();
        };

        try { app.Run(); }
        finally
        {
            exitWait.Unregister(null);
            context.Dispose();
        }
        return 0;
    }

    private static int ShowDetailsOnce()
    {
        AppIdentity.MigrateLegacyData();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var settings = BatterySettings.Load();
        DeviceReader.Configure(settings);
        ThemeService.SetThemeMode(settings.ThemeMode);
        ThemeService.SetMaterial(settings.Material);

        var readings = DeviceReader.ReadAll();
        var win = new DeviceCardWindow(TaskbarCapsule.OrderByPriority(readings).FirstOrDefault(), () => { });
        win.Closed += (_, _) => app.Shutdown();
        app.Startup += (_, _) =>
        {
            // 没有托盘点击锚点，用当前光标位置（离通知区域很近）
            UnmanagedMethods.GetCursorPos(out var pt);
            win.ToggleNear(pt.X, pt.Y);
        };
        app.Run();
        return 0;
    }

    private static int ShowSettingsOnce()
    {
        AppIdentity.MigrateLegacyData();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var settings = BatterySettings.Load();
        DeviceReader.Configure(settings);
        ThemeService.SetThemeMode(settings.ThemeMode);
        ThemeService.SetMaterial(settings.Material);

        var win = new BatterySettingsWindow(settings, DeviceReader.ReadAll());
        win.Closed += (_, _) => app.Shutdown();
        app.Startup += (_, _) => win.Show();
        app.Run();
        return 0;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("battery-tray —— 多品牌键鼠耳机电量托盘工具");
        Console.WriteLine();
        Console.WriteLine("用法:");
        Console.WriteLine("  battery-tray.exe                启动托盘程序");
        Console.WriteLine("  battery-tray.exe --list         列出检测到的设备与当前电量后退出");
        Console.WriteLine("  battery-tray.exe --diag-atk     诊断 ATK 设备（打印原始收发字节）");
        Console.WriteLine("  battery-tray.exe --diag-mchose  诊断迈从设备（打印原始收发字节）");
        Console.WriteLine("  battery-tray.exe --diag-mchose watch  持续采样，用于确认充电状态字节");
        Console.WriteLine("  battery-tray.exe --diag-refresh  启动托盘并写入刷新性能诊断日志");
        Console.WriteLine("  battery-tray.exe --check-update 检查更新（打印本版资产版本号与比较结果）");
        Console.WriteLine("  battery-tray.exe --test-protocols  运行协议解析层自检（无需硬件）");
        Console.WriteLine("  battery-tray.exe --show-details    直接打开设备电量窗口");
        Console.WriteLine("  battery-tray.exe --show-settings   直接打开设置窗口");
        Console.WriteLine("  battery-tray.exe --quit            正常退出当前实例并保存记录");
        Console.WriteLine("  battery-tray.exe --help         显示本帮助");
    }

    /// <summary>列出设备与电量，便于用户在无界面情况下确认哪台设备能读到。</summary>
    private static int ListDevices()
    {
        AppIdentity.MigrateLegacyData();
        DeviceReader.Configure(BatterySettings.Load());
        var readings = DeviceReader.ReadAll();

        Console.WriteLine();
        Console.WriteLine("检测到的设备");
        Console.WriteLine(new string('=', 66));

        if (readings.Count == 0)
        {
            Console.WriteLine("未检测到任何受支持的设备。");
            Console.WriteLine();
            Console.WriteLine("支持范围:");
            Console.WriteLine("  * 罗技 HID++ 键鼠和部分 G 系列耳机");
            Console.WriteLine("  * 迈从 MCHOSE 耳机、鼠标和键盘");
            Console.WriteLine("  * ATK / VXE / VGN 鼠标和键盘");
            Console.WriteLine("  * 支持标准 GATT 电量服务的已配对蓝牙 LE 设备");
            return 2;
        }

        foreach (var r in readings)
        {
            string pct = r.Percent >= 0 ? $"{r.Percent,3}%" : "  --";
            // 状态词与提示行共用同一个来源，避免控制台与托盘两种说法。
            string state = r.StateLabel;
            if (r.HasLastKnown)
            {
                state += $"（上次 {r.LastKnownPercent}%，"
                       + $"{BatteryHistory.FormatAge(r.LastKnownAt!.Value, DateTime.Now)}）";
            }
            Console.WriteLine($"  {pct}  {r.Name}");
            Console.WriteLine($"        {KindText(r.Kind)} · {state} · 来源 {r.Source}");
        }

        Console.WriteLine();
        int readable = readings.Count(r => r.Percent >= 0);
        Console.WriteLine($"共 {readings.Count} 台设备，其中 {readable} 台读到电量。");
        if (readable == 0)
        {
            Console.WriteLine();
            Console.WriteLine("均未读到电量。常见原因:");
            Console.WriteLine("  * 无线设备处于休眠，动一下设备或按键唤醒后重试");
            Console.WriteLine("  * 耳机/键盘未通过其无线接收器连接");
            Console.WriteLine("  * 蓝牙设备已断开或未开放标准电量服务");
        }
        return readable > 0 ? 0 : 2;
    }

    /// <summary>
    /// 命令行版的检查更新：打印「最新发布的 tag」与「属于本版的资产版本号」，
    /// 让用户不必开设置窗口就能确认检查更新是否正常。
    ///
    /// 存在理由：GitHub 网页抓取在真实网络里会因代理/墙而失败，而这些失败
    /// 在 GUI 里只显示一句提示、看不到细节。这里把每一步都打出来。
    /// </summary>
    private static int CheckUpdate()
    {
        Console.WriteLine();
        Console.WriteLine("检查更新");
        Console.WriteLine(new string('=', 66));
        Console.WriteLine($"仓库      {UpdateChecker.RepoUrl}");
        Console.WriteLine($"本版标识  {AppIdentity.Name}");

        string current = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion ?? "1.0.0";
        int plus = current.IndexOf('+');
        if (plus > 0) current = current.Substring(0, plus);
        Console.WriteLine($"当前版本  {current}");
        Console.WriteLine();

        var lookup = UpdateChecker.LookupAsync(AppIdentity.Name, "battery-tray-update-check")
            .GetAwaiter().GetResult();

        if (lookup == null)
        {
            Console.WriteLine("结果: 未能获取版本信息（网络不可达，或仓库还没有任何发布）");
            return 2;
        }

        Console.WriteLine($"最新发布  {lookup.Tag}");

        if (!lookup.AssetsResolved)
        {
            Console.WriteLine("结果: 拿到了 tag，但资产列表没取到 —— 无法判断本版是否有新包");
            return 2;
        }

        Console.WriteLine($"本版资产  {lookup.AssetName ?? "(该发布中没有本版的包)"}");

        if (string.IsNullOrWhiteSpace(lookup.AssetVersion))
        {
            Console.WriteLine($"结果: 已是最新版本 {current}（该发布未包含本版资产）");
            return 0;
        }

        Console.WriteLine($"资产版本  {lookup.AssetVersion}");
        int cmp = UpdateChecker.CompareVersions(lookup.AssetVersion, current);
        if (cmp > 0)
        {
            Console.WriteLine($"结果: 发现新版本 {lookup.AssetVersion}（当前 {current}）");
            Console.WriteLine($"下载页: {UpdateChecker.RepoUrl}/releases/latest");
            return 1;
        }

        Console.WriteLine($"结果: 已是最新版本 {current}");
        return 0;
    }

    private static string KindText(DeviceKind k) => k switch
    {
        DeviceKind.Mouse => "鼠标",
        DeviceKind.Keyboard => "键盘",
        DeviceKind.Headset => "耳机",
        _ => "设备",
    };
}

/// <summary>
/// 托盘运行上下文：定时轮询、刷新图标、触发低电量通知、承载菜单。
///
/// 托盘图标本身仍用 WinForms 的 NotifyIcon（WPF 没有等价物），
/// 但所有窗口都是 WPF 亚克力窗口。
/// </summary>
internal sealed class TrayContext : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _tray;
    private readonly DispatcherTimer _timer;
    private readonly DeviceRefresh _refresh;
    private bool _detailsPending;
    private bool _openingSettings;
    private bool _openingUsbStorage;
    private readonly BatterySettings _settings;
    private readonly Application _app;
    private readonly DeviceEventMonitor _deviceEvents;

    private List<DeviceReading> _readings = new();
    private System.Drawing.Icon? _currentIcon;
    private string? _iconSignature;
    private string? _tooltipText;
    private DateTimeOffset? _lastReadingsChangeAt;
    private bool _dark;
    private bool _exiting;
    private bool _disposed;
    private DeviceCardWindow? _deviceCard;
    private BatterySettingsWindow? _settingsWindow;
    private UsbStorageWindow? _usbStorageWindow;
    private System.Windows.Forms.ToolStripMenuItem? _usbStorageMenuItem;
    private TaskbarCapsule? _capsules;

    /// <summary>各设备上次已通知的电量，用于避免同一电量反复提醒。</summary>
    private readonly Dictionary<string, NotificationPolicy.TrackedAlert> _lastNotified = new();
    private readonly Dictionary<string, AlertDecision> _pendingAlerts = new();

    /// <summary>
    /// 托盘图标被按下那一刻的光标位置（物理像素），作为卡片锚点。
    ///
    /// 为什么在 MouseDown 时就记下来：右键菜单弹出时会为避开屏幕边缘而位移，
    /// 那时再取光标得到的是**菜单项**坐标，卡片会被锚到错误位置。
    /// 在按下与菜单 Opening 两处记录，保持同一锚点。
    /// </summary>
    private int _anchorX;
    private int _anchorY;
    private bool _hasAnchor;

    public TrayContext(BatterySettings settings, Application app)
    {
        _settings = settings;
        _app = app;
        _dark = ResolveDark();
        _refresh = new DeviceRefresh(ApplyReadings);

        _tray = new System.Windows.Forms.NotifyIcon
        {
            ContextMenuStrip = BuildMenu(),
        };
        _tray.MouseDown += (_, _) => CaptureAnchor();
        _tray.MouseClick += OnTrayClick;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Max(5, _settings.Interval)),
        };
        _timer.Tick += (_, _) => _refresh.Poll();
        ThemeService.ThemeChanged += OnThemeChanged;
        _deviceEvents = new DeviceEventMonitor(_app.Dispatcher, _refresh.DeviceChanged, OnDisplaySettingsChanged);
    }

    /// <summary>记录托盘图标的锚点（此刻菜单尚未弹出，光标就在图标上）。</summary>
    private void CaptureAnchor()
    {
        if (UnmanagedMethods.GetCursorPos(out var pt))
        {
            _anchorX = pt.X;
            _anchorY = pt.Y;
            _hasAnchor = true;
        }
    }

    /// <summary>锚点 X；没有有效锚点时退回当前光标。</summary>
    private int AnchorX
    {
        get
        {
            if (_hasAnchor) return _anchorX;
            UnmanagedMethods.GetCursorPos(out var pt);
            return pt.X;
        }
    }

    /// <summary>锚点 Y；没有有效锚点时退回当前光标。</summary>
    private int AnchorY
    {
        get
        {
            if (_hasAnchor) return _anchorY;
            UnmanagedMethods.GetCursorPos(out var pt);
            return pt.Y;
        }
    }

    /// <summary>在 WPF 消息循环启动后开始轮询。</summary>
    public void Start()
    {
        UpdateIcon();
        _tray.Visible = true;
        _tray.Text = "battery-tray · 正在读取设备电量";
        Refresh();
        _timer.Start();
    }

    private bool ResolveDark() => _settings.ThemeMode switch
    {
        "dark" => true,
        "light" => false,
        _ => AppPalette.IsSystemDark(),
    };

    private void OnThemeChanged()
    {
        if (_exiting || _disposed) return;
        if (!_app.Dispatcher.CheckAccess())
        {
            _app.Dispatcher.BeginInvoke(OnThemeChanged);
            return;
        }
        _dark = ThemeService.CurrentTheme == AppTheme.Dark;
        UpdateIcon();
    }

    private System.Windows.Forms.ContextMenuStrip BuildMenu()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip { ShowImageMargin = false };
        // 菜单弹出前再记一次锚点，避免按下与弹出之间有鼠标移动
        menu.Opening += (_, _) => CaptureAnchor();

        var devicesMenu = new System.Windows.Forms.ToolStripMenuItem("设备详情");
        menu.Opening += (_, _) =>
        {
            foreach (var item in devicesMenu.DropDownItems.Cast<System.Windows.Forms.ToolStripItem>().ToArray()) item.Dispose();
            devicesMenu.DropDownItems.Clear();
            foreach (var reading in TaskbarCapsule.OrderByPriority(_readings, _settings.PinnedDeviceKeys))
            {
                string value = reading.DisplayStatus;
                bool pinned = _settings.PinnedDeviceKeys.Contains(reading.Key, StringComparer.Ordinal);
                string label = $"{(pinned ? "★ " : "")}{reading.Name} · {value}";
                devicesMenu.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem(label, null,
                    (_, _) => ShowDeviceDetails(reading, AnchorX, AnchorY)));
                var pinItem = new System.Windows.Forms.ToolStripMenuItem(
                    pinned ? "取消固定" : "固定到最前", null, (_, _) => TogglePinned(reading));
                devicesMenu.DropDownItems.Add(pinItem);
            }
            devicesMenu.Enabled = devicesMenu.DropDownItems.Count > 0;
        };
        menu.Items.Add(devicesMenu);
        _usbStorageMenuItem = new System.Windows.Forms.ToolStripMenuItem(
            "USB 存储监控", null, (_, _) => ShowUsbStorage())
        {
            Visible = _settings.UsbStorageMonitorEnabled,
        };
        menu.Items.Add(_usbStorageMenuItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem(
            "立即刷新", null, (_, _) => Refresh()));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem(
            "设置", null, (_, _) => ShowSettings()));
        var themes = new System.Windows.Forms.ToolStripMenuItem("外观主题");
        foreach (var (mode, label) in new[] { ("system", "跟随系统"), ("light", "浅色模式"), ("dark", "深色模式") })
        {
            var item = new System.Windows.Forms.ToolStripMenuItem(label) { Tag = mode };
            item.Click += (_, _) =>
            {
                _settings.ThemeMode = mode;
                _settings.Save();
                ThemeService.SetThemeMode(mode);
            };
            themes.DropDownItems.Add(item);
        }
        menu.Opening += (_, _) =>
        {
            foreach (System.Windows.Forms.ToolStripMenuItem item in themes.DropDownItems)
                item.Checked = item.Tag as string == ThemeService.ConfiguredThemeMode;
        };
        menu.Items.Add(themes);
        var capsules = new System.Windows.Forms.ToolStripMenuItem("显示电量胶囊");
        capsules.Click += (_, _) =>
        {
            _settings.TaskbarCapsules = !_settings.TaskbarCapsules;
            _settings.Save();
            SyncCapsules();
        };
        menu.Opening += (_, _) => capsules.Checked = _settings.TaskbarCapsules;
        menu.Items.Add(capsules);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem(
            "退出", null, (_, _) => ExitApp()));

        return menu;
    }

    private void Refresh()
    {
        if (!_exiting && !_disposed) _refresh.Request();
    }

    private void ApplyReadings(List<DeviceReading> readings)
    {
        if (_exiting || _disposed) return;
        var started = Stopwatch.StartNew();
        try
        {
            bool changed = !HaveSameRefreshState(_readings, readings);
            if (changed) _lastReadingsChangeAt = DateTimeOffset.UtcNow;
            _readings = readings;
            UpdateRefreshSchedule();
            UpdateIcon();
            UpdateTooltip();
            CheckNotifications();
            SyncCapsules();

            if (_deviceCard is { IsVisible: true } card) card.UpdateData(_readings);
            _settingsWindow?.UpdateDevices(_readings);
            RefreshDiagnostics.SnapshotPublished(
                0,
                "poll",
                started.Elapsed,
                readings.Count,
                changed ? readings.Count : 0,
                complete: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Failed to display device readings: {ex}");
        }
    }

    private void UpdateRefreshSchedule()
    {
        TimeSpan? sinceChange = _lastReadingsChangeAt is { } changedAt
            ? DateTimeOffset.UtcNow - changedAt
            : null;
        var activity = new RefreshActivity(
            HasChargingDevices: _readings.Any(r => r.IsOnline && r.IsCharging),
            HasRetryingDevices: _readings.Any(r => r.IsRetrying),
            IsInspecting: (_deviceCard?.IsVisible == true) || (_settingsWindow?.IsVisible == true),
            SinceLastChange: sinceChange);
        _timer.Interval = RefreshScheduler.NextDelay(
            _settings.Interval, activity, _settings.AdaptiveRefreshEnabled);
        RefreshDiagnostics.ScheduleUpdated(0, "tray", "snapshot", _timer.Interval);
    }

    private static bool HaveSameRefreshState(IReadOnlyList<DeviceReading> left, IReadOnlyList<DeviceReading> right)
    {
        if (left.Count != right.Count) return false;
        for (int i = 0; i < left.Count; i++)
        {
            var a = left[i];
            var b = right[i];
            if (!StringComparer.Ordinal.Equals(a.Key, b.Key) ||
                a.IsOnline != b.IsOnline || a.Percent != b.Percent ||
                a.IsCharging != b.IsCharging || a.ChargeStateKnown != b.ChargeStateKnown ||
                !StringComparer.Ordinal.Equals(a.StatusText, b.StatusText)) return false;
        }
        return true;
    }

    private void UpdateIcon()
    {
        long rotationEpoch = _settings.TrayDisplayMode == "kind"
            ? Environment.TickCount64 / 15000
            : -1;
        string signature = BuildIconSignature(_readings, _dark, _settings.TrayDisplayMode,
            _settings.LowThreshold, rotationEpoch);
        if (_currentIcon != null && signature == _iconSignature) return;

        var icon = TrayIconRenderer.Render(_readings, _dark, _settings.TrayDisplayMode, _settings.LowThreshold);

        // 先赋值再销毁旧图标：顺序反了会出现瞬间无图标
        var previous = _currentIcon;
        _currentIcon = icon;
        _iconSignature = signature;
        _tray.Icon = icon;
        previous?.Dispose();
    }

    private static string BuildIconSignature(IReadOnlyList<DeviceReading> readings, bool dark,
        string displayMode, int lowThreshold, long rotationEpoch)
    {
        var signature = new StringBuilder(64 + readings.Count * 30);
        signature.Append(dark ? 'D' : 'L')
            .Append('|').Append(displayMode)
            .Append('|').Append(lowThreshold)
            .Append('|').Append(rotationEpoch)
            .Append('|').Append(readings.Count);
        foreach (var reading in readings)
        {
            signature.Append('|')
                .Append(reading.IsOnline ? '1' : '0')
                .Append(':').Append(reading.DisplayPercent)
                .Append(':').Append(reading.Percent)
                .Append(':').Append(reading.IsCharging ? '1' : '0')
                .Append(':').Append((int)reading.Kind);
        }
        return signature.ToString();
    }

    private void SyncCapsules()
    {
        if (_exiting || _disposed) return;
        if (!_settings.TaskbarCapsules)
        {
            _capsules?.Dispose();
            _capsules = null;
            return;
        }
        if (_capsules == null)
        {
            _capsules = new TaskbarCapsule(_settings, ShowDeviceDetails, ShowSettings, () =>
            {
                _settings.TaskbarCapsules = false;
                _settings.Save();
                SyncCapsules();
            })
            {
                IsDeviceCardAt = point => _deviceCard?.ContainsScreenPoint(point) == true
            };
        }
        _capsules.UpdateReadings(_readings);
    }

    private void UpdateTooltip()
    {
        var lines = _readings.OrderBy(r => r.DisplayPercent >= 0 ? r.DisplayPercent : int.MaxValue)
            .Select(r => r.SummaryLine);
        string text = _readings.Count == 0 ? "battery-tray · 未检测到设备" : "battery-tray\n" + string.Join("\n", lines);
        text = text.Length > 120 ? text[..120] : text;
        if (text == _tooltipText) return;
        _tray.Text = text;
        _tooltipText = text;
    }

    /// <summary>
    /// 低电量预警。
    ///
    /// 只在电量与上次已通知的值不同、且未充电时才提醒，
    /// 避免同一个电量每轮都弹一次（低电量提醒最常见的骚扰来源）。
    /// </summary>
    private void CheckNotifications()
    {
        var now = DateTime.Now;
        bool fullscreen = _capsules is { IsVisible: true }
            ? _capsules.IsFullscreenOnMonitor
            : TaskbarInterop.IsForegroundFullscreen();
        bool quiet = _settings.QuietHoursEnabled && NotificationPolicy.IsQuietTime(
            now.TimeOfDay, _settings.QuietStartMinutes, _settings.QuietEndMinutes);
        bool deferred = quiet || (_settings.SuppressFullscreenNotifications && fullscreen);

        foreach (var r in _readings)
        {
            _lastNotified.TryGetValue(r.Key, out var previous);
            var decision = NotificationPolicy.Evaluate(r, _settings, _lastNotified, now);
            if (decision.SawChargingFull)
            {
                _lastNotified[r.Key] = new(100, decision.ChargingFullSince, true);
                _pendingAlerts.Remove(r.Key);
                continue;
            }
            if (decision.Kind == BatteryAlertKind.None)
            {
                // 电量仍高于阈值，清掉之前的延后项，避免条件恢复后误发旧提醒。
                if (r.IsOnline && r.Percent > _settings.LowThreshold) _pendingAlerts.Remove(r.Key);
                if (r.IsOnline && !r.IsCharging && r.Percent >= 0 && r.ChargeStateKnown &&
                    previous.Percent != r.Percent)
                    _lastNotified[r.Key] = new(r.Percent, previous.LastAt, false);
                continue;
            }
            if (deferred)
            {
                if (decision.Kind != BatteryAlertKind.ChargeComplete)
                    _pendingAlerts[r.Key] = decision;
                continue;
            }
            _pendingAlerts.Remove(r.Key);

            BatteryNotifications.Show(_tray, r, decision);
            _lastNotified[r.Key] = new(r.Percent, now, r.ChargeStateKnown ? r.IsCharging : null);
        }

        if (!deferred)
        {
            foreach (var key in _pendingAlerts.Keys.ToList())
            {
                var reading = _readings.FirstOrDefault(r => r.Key == key);
                if (reading is { IsRetrying: true }) continue;
                if (reading == null || !reading.IsOnline || reading.Percent < 0 || reading.IsCharging)
                {
                    _pendingAlerts.Remove(key);
                    continue;
                }
                // 延后期间如果电量变化，以最新读数为准重新生成文案。
                var latest = NotificationPolicy.Evaluate(reading, _settings, new Dictionary<string, NotificationPolicy.TrackedAlert>(), now);
                if (latest.Kind == BatteryAlertKind.None) { _pendingAlerts.Remove(key); continue; }
                BatteryNotifications.Show(_tray, reading, latest);
                _lastNotified[key] = new(reading.Percent, now, reading.ChargeStateKnown ? reading.IsCharging : null);
                _pendingAlerts.Remove(key);
            }
        }

        var keys = _readings.Where(x => x.IsOnline || x.IsRetrying).Select(x => x.Key).ToHashSet();
        foreach (var stale in _lastNotified.Keys.Where(k => !keys.Contains(k)).ToList())
            _lastNotified.Remove(stale);
        foreach (var stale in _pendingAlerts.Keys.Where(k => !keys.Contains(k)).ToList())
            _pendingAlerts.Remove(stale);
    }

    private void OnDisplaySettingsChanged()
    {
        if (_exiting || _disposed) return;
        _dark = ResolveDark();
        UpdateRefreshSchedule();
        UpdateIcon();
        UpdateTooltip();
    }

    private void OnTrayClick(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        if (e.Button == System.Windows.Forms.MouseButtons.Left)
        {
            ShowDetails();
        }
    }

    /// <summary>
    /// 托盘左键默认打开最低电量设备的独立气泡。
    /// </summary>
    private void ShowDetails()
    {
        var selected = TaskbarCapsule.OrderByPriority(_readings, _settings.PinnedDeviceKeys).FirstOrDefault();
        if (selected != null) ShowDeviceDetails(selected, AnchorX, AnchorY);
    }

    private void ShowDeviceDetails(DeviceReading reading, double anchorX, double anchorY)
    {
        // NotifyIcon 的原生消息可能在 WPF 创建 HWND 的等待过程中再次进入。
        // 退出原生点击回调后再开窗，直到 Show 返回前只处理一次。
        if (_detailsPending || _exiting || _disposed) return;
        _detailsPending = true;
        _app.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            try
            {
                if (!_exiting && !_disposed) ToggleDeviceDetails(reading, anchorX, anchorY);
            }
            finally { _detailsPending = false; }
        }));
    }

    private void ToggleDeviceDetails(DeviceReading reading, double anchorX, double anchorY)
    {
        if (_deviceCard == null)
        {
            _deviceCard = new DeviceCardWindow(reading, ShowSettings, Refresh)
            {
                IsDeviceCapsuleAt = point => _capsules?.IsDeviceCapsuleAt(point) == true
            };
            _deviceCard.Closed += (_, _) => _deviceCard = null;
        }
        _deviceCard.ShowReading(reading, anchorX, anchorY, SystemParameters.ClientAreaAnimation);
    }

    private void TogglePinned(DeviceReading reading)
    {
        if (string.IsNullOrEmpty(reading.Key)) return;
        if (_settings.PinnedDeviceKeys.Contains(reading.Key, StringComparer.Ordinal))
            _settings.PinnedDeviceKeys.Remove(reading.Key);
        else
            _settings.PinnedDeviceKeys.Add(reading.Key);
        _settings.NormalizeNotificationSettings();
        _settings.Save();
        SyncCapsules();
    }

    private void ShowSettings()
    {
        if (_exiting || _disposed || _openingSettings) return;
        if (_settingsWindow != null)
        {
            if (_settingsWindow.IsLoaded) _settingsWindow.Activate();
            return;
        }
        _openingSettings = true;
        try
        {
            _settingsWindow = new BatterySettingsWindow(_settings, _readings);
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                if (_exiting) return;
                // 配置已由设置窗口自行落盘，这里只同步运行期状态
                _dark = ResolveDark();
                ThemeService.SetThemeMode(_settings.ThemeMode);
                ThemeService.SetMaterial(_settings.Material);
                DeviceReader.Configure(_settings);
                if (_usbStorageMenuItem != null)
                    _usbStorageMenuItem.Visible = _settings.UsbStorageMonitorEnabled;
                if (!_settings.UsbStorageMonitorEnabled) _usbStorageWindow?.Close();
                UpdateRefreshSchedule();
                SyncCapsules();
                Refresh();
            };
            _settingsWindow.Show();
            _settingsWindow?.Activate();
        }
        finally { _openingSettings = false; }
    }

    private void ShowUsbStorage()
    {
        if (_exiting || _disposed || _openingUsbStorage || !_settings.UsbStorageMonitorEnabled) return;
        if (_usbStorageWindow != null)
        {
            if (!_usbStorageWindow.IsVisible) _usbStorageWindow.Show();
            _usbStorageWindow.Activate();
            return;
        }

        _openingUsbStorage = true;
        try
        {
            _usbStorageWindow = new UsbStorageWindow();
            _usbStorageWindow.Closed += (_, _) => _usbStorageWindow = null;
            _usbStorageWindow.Show();
            _usbStorageWindow.Activate();
        }
        finally { _openingUsbStorage = false; }
    }

    internal void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _refresh.Dispose();
        _deviceEvents.Dispose();
        ThemeService.ThemeChanged -= OnThemeChanged;
        _timer.Stop();
        _tray.Visible = false;
        _settingsWindow?.Close();
        _usbStorageWindow?.Close();
        _capsules?.Dispose();
        _deviceCard?.Close();
        _app.Shutdown();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _refresh.Dispose();
        _deviceEvents.Dispose();
        ThemeService.ThemeChanged -= OnThemeChanged;
        BatteryTimeline.Flush();
        MemoryOptimizer.Stop();
        _timer.Stop();
        _tray.Dispose();
        _currentIcon?.Dispose();
        _capsules?.Dispose();
        _deviceCard?.Close();
        _usbStorageWindow?.Close();
    }
}
