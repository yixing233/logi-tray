using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>
/// 单设备详情气泡：Fluent 亚克力悬浮窗。
/// 按设备展示当前状态、续航预测、小时记录与日趋势。
/// </summary>
public sealed class DeviceCardWindow : Window
{
    // 紧凑卡片宽度，便于紧邻任务栏显示。
    private const double CardWidth = 328;
    private const int SpacingAboveTaskbar = 8;
    private const double RangeResizeDurationMs = 200;

    private readonly ScrollViewer _scroll;
    private readonly Grid _pages = new() { ClipToBounds = true };
    private sealed class CardPage : StackPanel
    {
        private (double model, double status, double analysis, double bar) _start;

        internal CardPage()
        {
            Margin = new Thickness(20, 18, 20, 18);
            VerticalAlignment = VerticalAlignment.Top;
        }

        internal required string Key { get; init; }
        internal required TextBlock Model { get; init; }
        internal Grid Status { get; } = new();
        internal DeviceCardWidgets.BatteryBar? Bar { get; set; }
        internal FrameworkElement? Analysis { get; set; }

        internal void BeginFade(CardPage? source)
        {
            _start = (source?.Model.Opacity ?? 0, source?.Status.Opacity ?? 0,
                source?.Analysis?.Opacity ?? 0, source?.Bar?.Opacity ?? 0);
        }

        internal void FadeTo(double target, double progress, double percent)
        {
            // 型号、当前读数和记录依次交接，反向时从各自当前的透明度继续。
            double Blend(double start, double delay) => start + (target - start) *
                TaskbarCapsule.EaseTransitionProgress((progress - delay) / 0.48);
            double delay = target == 0 ? 0.06 : 0.22;
            Model.Opacity = Blend(_start.model, delay);
            Status.Opacity = Blend(_start.status, delay + 0.07);
            if (Analysis != null) Analysis.Opacity = Blend(_start.analysis, delay + 0.14);
            if (Bar != null)
            {
                Bar.SetPercent(percent);
                Bar.Opacity = _start.bar + (target - _start.bar) * progress;
            }
        }
    }

    private CardPage _page;
    private CardPage? _outgoing;
    private StackPanel _actions;
    private readonly DeviceRefresh? _standaloneRefresh;
    private readonly Action _requestRefresh;
    private readonly Action _onOpenSettings;
    private readonly Stopwatch _switchClock = new();
    internal Func<Point, bool>? IsDeviceCapsuleAt { get; init; }

    /// <summary>检测卡片外部点击并收起窗口的定时器。</summary>
    private readonly DispatcherTimer _outsideClickTimer;

    private DeviceReading? _reading;
    private bool _showDailyTrend;
    internal string DeviceKey { get; private set; }

    internal static string GetDeviceKey(DeviceReading reading) => string.IsNullOrEmpty(reading.Key)
        ? $"{reading.Kind}:{reading.Name}" : reading.Key;
    private bool _wasPrimaryDown;
    private bool _adjusting;
    private bool _toggling;
    private IntPtr _handle;
    private UnmanagedMethods.RECT _switchFrom;
    private UnmanagedMethods.RECT _switchTo;
    private UnmanagedMethods.RECT _lastBounds;
    private double _switchFromPercent;
    private double _switchToPercent;
    private double _switchDurationMs;
    private bool _linearHeight;

    /// <summary>
    /// 托盘图标的屏幕 X（物理像素）。卡片水平居中对齐到它，
    /// 而不是固定贴在屏幕右下角 —— 后者会让卡片离图标很远（用户反馈过）。
    /// </summary>
    private double _anchorX = double.NaN;

    /// <summary>是否已有有效锚点。</summary>
    private bool HasAnchor => !double.IsNaN(_anchorX);

    public DeviceCardWindow(DeviceReading? reading, Action onOpenSettings, Action? requestRefresh = null)
    {
        _reading = reading;
        DeviceKey = reading == null ? "" : GetDeviceKey(reading);
        if (requestRefresh == null)
        {
            _standaloneRefresh = new DeviceRefresh(UpdateData, initial: reading);
            requestRefresh = _standaloneRefresh.Request;
        }
        _requestRefresh = requestRefresh;
        _onOpenSettings = onOpenSettings;

        FontFamily = ThemeService.BodyFont;
        FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        // 保留原生 WS_CAPTION 供 DWM 合成 Mica，标题栏由 WindowChrome 自绘。
        WindowStyle = WindowStyle.SingleBorderWindow;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = false;
        // 亚克力要求根背景透明，否则不透明底会盖住毛玻璃层
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.Height;
        Topmost = true;
        Width = CardWidth;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        ThemeService.ConfigureWindowChrome(this);

        FluentStylesLoader.Load(Resources);
        ThemeService.ApplyThemeResources(Resources);

        _scroll = new ScrollViewer
        {
            Content = ThemeService.CreateWindowSurface(_pages),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height - 24),
            PanningMode = PanningMode.VerticalOnly
        };
        Content = _scroll;
        MemoryOptimizer.Track(this);

        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            ThemeService.ApplyBackdrop(this);
        };
        ContentRendered += (_, _) => ThemeService.ApplyBackdrop(this);
        SizeChanged += (_, _) => AdjustVerticalPosition();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
                    AdjustVerticalPosition);
            }
            else StopSwitchAnimation();
        };

        _outsideClickTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(50)
        };
        _outsideClickTimer.Tick += OutsideClickTick;
        // 不在这里 Start：定时器只在卡片可见时才需要跑，
        // 常驻空转会让隐藏状态下也每 50ms 醒一次（无谓的 CPU 唤醒）。
        // 由 ToggleNear 在显示时启动、隐藏时停止。

        ThemeService.ThemeChanged += OnThemeChanged;

        _page = CreatePage();
        _actions = CreateActions();
        _pages.Children.Add(_page);
        _pages.Children.Add(_actions);

        Closed += (_, _) =>
        {
            _standaloneRefresh?.Dispose();
            _outsideClickTimer.Stop();
            StopSwitchAnimation();
            ThemeService.ThemeChanged -= OnThemeChanged;
        };
    }

    /// <summary>刷新数据并就地重建内容（不重建窗口，避免消息循环被切断）。</summary>
    public void UpdateData(List<DeviceReading> readings)
    {
        bool wasRetrying = _reading?.IsRetrying == true;
        var matching = readings.Find(r => GetDeviceKey(r) == DeviceKey);
        if (matching != null) _reading = matching;
        else if (_reading is { } previous && (previous.IsOnline || previous.Reason != OfflineReason.Disconnected))
        {
            var offline = DeviceReading.Offline(previous.Name, previous.Kind, previous.Source);
            offline.Key = previous.Key;
            offline.Reason = OfflineReason.Disconnected;
            offline.LastKnownPercent = previous.Percent >= 0 ? previous.Percent : previous.LastKnownPercent;
            offline.LastKnownAt = previous.Percent >= 0 ? previous.UpdatedAt : previous.LastKnownAt;
            offline.Analysis = new BatteryAnalysis { Hours = previous.Analysis.Hours, Days = previous.Analysis.Days,
                MinPercent = previous.Analysis.MinPercent, MaxPercent = previous.Analysis.MaxPercent,
                ForecastText = "设备已断开，暂停预测", LastCharge = previous.Analysis.LastCharge };
            _reading = offline;
        }
        if (_outgoing != null) StartSwitch();
        else
        {
            Build();
            bool retryChanged = wasRetrying != (_reading?.IsRetrying == true);
            if (IsSwitchAnimating || (retryChanged && IsVisible && SystemParameters.ClientAreaAnimation))
                StartSwitch(rangeOnly: true);
            else AdjustVerticalPosition();
        }
    }

    /// <summary>显示指定设备；设备切换时复用同一张详情卡片并平滑滑向新胶囊。</summary>
    internal void ShowReading(DeviceReading reading, double screenX, double screenY, bool animate)
    {
        if (_toggling) return;
        string key = GetDeviceKey(reading);
        if (IsVisible && key == DeviceKey)
        {
            HideBubble();
            return;
        }

        _anchorX = screenX;
        bool changed = !ReferenceEquals(_reading, reading);
        DeviceKey = key;
        _reading = reading;
        if (IsVisible && animate && ActualHeight > 0)
        {
            StartSwitch();
            return;
        }

        StopSwitchAnimation();
        if (changed)
        {
            Build();
            _scroll.ScrollToTop();
        }
        if (IsVisible) AdjustVerticalPosition();
        else ToggleNear(screenX, screenY);
    }

    internal bool IsSwitchAnimating => _switchClock.IsRunning;

    private void OnRangeChanged(bool daily)
    {
        _showDailyTrend = daily;
        if (!IsVisible) return;
        if (SystemParameters.ClientAreaAnimation) StartSwitch(rangeOnly: true);
        else StopSwitchAnimation();
    }

    private void StartSwitch(bool rangeOnly = false)
    {
        // 连点时取当前显示的尺寸和读数，避免先落到上一次动画的终点。
        if (!UnmanagedMethods.GetWindowRect(_handle, out _switchFrom))
        {
            StopSwitchAnimation();
            if (!rangeOnly) Build();
            AdjustVerticalPosition();
            return;
        }
        _lastBounds = _switchFrom;
        _switchFromPercent = _page.Bar?.Percent ?? _outgoing?.Bar?.Percent ?? 0;
        if (!IsSwitchAnimating)
        {
            SizeToContent = SizeToContent.Manual;
            _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            CompositionTarget.Rendering += OnSwitchFrame;
        }
        // 先移开旧页，以免收缩时它撑高新页。时间范围切换只替换图表区。
        if (_outgoing != null) _pages.Children.Remove(_outgoing);
        if (!rangeOnly) SwitchPage();
        else if (_outgoing != null) _page.BeginFade(_page);

        // 连点时外层约束可能相同。先让图表的尺寸变化传递到父级，避免复用上一页的测量缓存。
        if (rangeOnly) _scroll.UpdateLayout();
        _scroll.Measure(new Size(CardWidth, double.PositiveInfinity));
        double height = _scroll.DesiredSize.Height;
        var dpi = VisualTreeHelper.GetDpi(this);
        _linearHeight = rangeOnly;
        if (_outgoing == null)
        {
            // 同一设备固定左右边缘和底边，反向点击时从当前物理高度继续。
            _switchTo = _switchFrom;
            _switchTo.Top = _switchTo.Bottom - (int)Math.Round(height * dpi.DpiScaleY);
            _switchDurationMs = RangeResizeDurationMs;
        }
        else
        {
            var destination = CalculatePosition(height);
            _switchTo.Left = (int)Math.Round(destination.X * dpi.DpiScaleX);
            _switchTo.Top = (int)Math.Round(destination.Y * dpi.DpiScaleY);
            _switchTo.Bottom = (int)Math.Round((destination.Y + height) * dpi.DpiScaleY);
            _switchToPercent = _page.Bar?.Percent ?? 0;
            _outgoing.BeginFade(_outgoing);
            _pages.Children.Insert(0, _outgoing);
            double travel = Math.Max(Math.Abs(_switchTo.Left - _switchFrom.Left) / dpi.DpiScaleX,
                Math.Abs(_switchTo.Top - _switchFrom.Top) / dpi.DpiScaleY);
            _switchDurationMs = Math.Clamp(180 + travel * 0.45, 200, 290);
        }
        _switchClock.Restart();
        if (_outgoing == null && _switchTo.Top == _switchFrom.Top) StopSwitchAnimation();
        else ApplySwitchContent(0);
    }

    private void SwitchPage()
    {
        _scroll.ScrollToTop();
        var returning = _outgoing?.Key == DeviceKey ? _outgoing : _page.Key == DeviceKey ? _page : null;
        var previous = _page;
        if (_outgoing != null && (returning == _page || returning == null && _outgoing.Status.Opacity > _page.Status.Opacity))
            previous = _outgoing;
        Build();
        _page.BeginFade(returning);
        _outgoing = previous;
        _outgoing.IsHitTestVisible = false;
    }

    private void OnSwitchFrame(object? sender, EventArgs e) =>
        ApplySwitchFrame(_switchClock.Elapsed.TotalMilliseconds / _switchDurationMs);

    internal void ApplySwitchFrame(double progress)
    {
        if (!IsSwitchAnimating || _adjusting) return;
        progress = Math.Clamp(progress, 0, 1);
        double eased = TaskbarCapsule.EaseTransitionProgress(progress);
        ApplySwitchContent(eased);

        // 同一次原生调用完成平移和变高。分别取整上下边缘，底边始终对齐任务栏。
        static int Pixel(int from, int to, double t) => (int)Math.Round(from + (to - from) * t);
        double vertical = _linearHeight ? progress : eased;
        int left = Pixel(_switchFrom.Left, _switchTo.Left, eased);
        int top = Pixel(_switchFrom.Top, _switchTo.Top, vertical);
        int bottom = Pixel(_switchFrom.Bottom, _switchTo.Bottom, vertical);
        if (left != _lastBounds.Left || top != _lastBounds.Top || bottom != _lastBounds.Bottom)
        {
            // WPF 在处理窗口缩放消息时可能同步触发 Rendering，避免同一帧重复定位。
            _adjusting = true;
            try
            {
                UnmanagedMethods.SetWindowPos(_handle, IntPtr.Zero, left, top, _switchFrom.Right - _switchFrom.Left,
                    bottom - top, UnmanagedMethods.SWP_NOACTIVATE | UnmanagedMethods.SWP_NOZORDER);
                _lastBounds.Left = left;
                _lastBounds.Top = top;
                _lastBounds.Bottom = bottom;
            }
            finally { _adjusting = false; }
        }
        if (progress >= 1) StopSwitchAnimation();
    }

    private void ApplySwitchContent(double progress)
    {
        if (_outgoing == null) return;
        double percent = _switchFromPercent + (_switchToPercent - _switchFromPercent) * progress;
        _outgoing.FadeTo(0, progress, percent);
        _page.FadeTo(1, progress, percent);
    }

    private void StopSwitchAnimation()
    {
        if (!IsSwitchAnimating) return;
        CompositionTarget.Rendering -= OnSwitchFrame;
        _switchClock.Reset();
        ApplySwitchContent(1);
        if (_outgoing != null) _pages.Children.Remove(_outgoing);
        _outgoing = null;
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        SizeToContent = SizeToContent.Height;
    }

    private void Build()
    {
        _pages.Children.Remove(_page);
        _page = CreatePage();
        _pages.Children.Insert(0, _page);
    }

    private CardPage CreatePage()
    {
        string model = string.IsNullOrWhiteSpace(_reading?.Name) ? "设备详情" : _reading.Name;
        Title = $"battery-tray · {model}";
        var page = new CardPage
        {
            Key = DeviceKey,
            Model = new TextBlock
            {
                Text = model, ToolTip = model, TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 18, FontFamily = ThemeService.DisplayFont, FontWeight = FontWeights.SemiBold,
                Foreground = ThemeService.PrimaryTextBrush, VerticalAlignment = VerticalAlignment.Center
            }
        };
        page.Children.Add(new Border { Height = 30, Margin = new Thickness(0, 0, 72, 6), Child = page.Model });

        if (_reading == null)
        {
            page.Children.Add(InformationTip.Label("未检测到设备",
                "支持罗技、迈从、ATK / VXE / VGN 及带标准电量服务的蓝牙 LE 设备。连接或唤醒设备后可立即刷新。",
                11, "ThemeTextSecondary"));
        }
        else
        {
            AddDeviceGroup(page, _reading);
        }
        return page;
    }

    /// <summary>
    /// 刷新图标的字形。
    ///
    /// 不使用 LucideIcons.Refresh（U+E0AC）：那个字形渲染出来是
    /// 一个带刻度的圆盘，语义更像「仪表」，不像「刷新」。
    /// U+E145 是标准的顺时针循环箭头 —— 码点由逐格渲染对照确认
    /// （字形名表被裁剪，无法从字体里查名字，只能画出来看）。
    /// </summary>
    private const string RefreshGlyph = "\ue145";

    private StackPanel CreateActions()
    {
        var bar = new StackPanel
        {
            Margin = new Thickness(0, 18, 20, 0), Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top
        };

        var refresh = CreateIconButton(RefreshGlyph, "立即刷新");
        refresh.Click += (_, _) => _requestRefresh();
        bar.Children.Add(refresh);

        var settings = CreateIconButton(LucideIcons.Settings, "打开设置");
        settings.Click += (_, _) =>
        {
            // 先收起卡片再打开设置，避免两个窗口重叠。
            HideBubble();
            _onOpenSettings();
        };
        bar.Children.Add(settings);

        return bar;
    }

    /// <summary>标题栏用的图标按钮（透明底，悬停时科技蓝微光）。</summary>
    private static Button CreateIconButton(string glyph, string tooltip)
    {
        var btn = new Button
        {
            Content = glyph,
            FontFamily = ThemeService.LucideFont,
            FontSize = 13,
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            ToolTip = tooltip,
            Cursor = Cursors.Hand,
            Focusable = false,
            Style = DeviceCardWidgets.CreateIconButtonStyle()
        };
        // 图标按钮之间留一点间距，避免贴在一起
        btn.Margin = new Thickness(2, 0, 0, 0);
        return btn;
    }

    /// <summary>设备状态和当前电量下方直接显示续航与电量记录。</summary>
    private void AddDeviceGroup(CardPage page, DeviceReading r)
    {
        string kind = r.Kind switch
        {
            DeviceKind.Mouse => "鼠标",
            DeviceKind.Keyboard => "键盘",
            DeviceKind.Headset => "耳机",
            _ => "设备"
        };
        string state = r.IsOnline
            ? (!r.ChargeStateKnown ? "充电状态未知" : r.IsCharging ? "正在充电" : "正常放电中")
            : r.StateLabel;
        if (r.IsOnline && r.IsEstimated) state += " · 电量推算";
        if (r.Key.StartsWith(BluetoothBatteryProvider.KeyPrefix, StringComparison.Ordinal)) kind = "蓝牙" + kind;
        Brush accent = r.Percent >= 0
            ? ThemeService.GetBatteryBrush(r.Percent, r.IsCharging)
            : ThemeService.FaintTextBrush;
        var row = page.Status;
        if (r.HasLastKnown && r.LastKnownAt is DateTime last)
            row.ToolTip = $"上次读数：{last:yyyy/MM/dd HH:mm:ss} · {r.LastKnownPercent}%";
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var status = new StackPanel { Orientation = Orientation.Horizontal };
        if (r.IsOnline && r.IsCharging)
        {
            status.Children.Add(new TextBlock { Text = LucideIcons.Zap, FontFamily = ThemeService.LucideFont,
                FontSize = 13, Foreground = ThemeService.TechBlueBrush, Margin = new Thickness(0, 1, 5, 0) });
        }
        status.Children.Add(new TextBlock { Text = $"{kind} · {state}", FontSize = 11,
            Foreground = r.IsCharging ? ThemeService.TechBlueBrush : ThemeService.SecondaryTextBrush });
        details.Children.Add(status);
        if (!r.IsOnline && r.HasLastKnown)
        {
            details.Children.Add(new TextBlock
            {
                Text = r.IsRetrying && r.LastKnownAt is DateTime at ? $"上次读数 · {at:HH:mm:ss}"
                    : BatteryHistory.Describe(r.LastKnownPercent, r.LastKnownAt, DateTime.Now),
                FontSize = 10.5, Foreground = ThemeService.FaintTextBrush,
                Margin = new Thickness(0, 5, 8, 0), TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        row.Children.Add(details);
        var value = new TextBlock
        {
            Text = r.DisplayPercent >= 0 ? $"{r.DisplayPercent}%" : "--%", FontSize = 30,
            FontFamily = ThemeService.DisplayFont, FontWeight = FontWeights.SemiBold,
            Foreground = r.Percent >= 0 ? ThemeService.PrimaryTextBrush : ThemeService.FaintTextBrush,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0)
        };
        Grid.SetColumn(value, 1);
        row.Children.Add(value);
        page.Children.Add(row);
        if (r.DisplayPercent >= 0)
        {
            page.Bar = new DeviceCardWidgets.BatteryBar(r.DisplayPercent, accent);
            page.Children.Add(page.Bar);
        }
        page.Analysis = BatteryAnalysisView.Create(r.Analysis, _showDailyTrend, OnRangeChanged);
        page.Children.Add(page.Analysis);
    }

    private void OnThemeChanged()
    {
        Dispatcher.Invoke(() =>
        {
            StopSwitchAnimation();
            ThemeService.ApplyBackdrop(this);
            // 必须重新注入画刷：只重建控件树而资源字典仍是旧主题时，
            // 动态绑定的文字会保持旧色（深色模式下表现为黑字）
            ThemeService.ApplyThemeResources(Resources);
            _pages.Children.Remove(_actions);
            _actions = CreateActions();
            _pages.Children.Add(_actions);
            Build();
        });
    }

    /// <summary>
    /// 点击卡片外部收起。
    ///
    /// 必须用 GetAsyncKeyState 直读物理按键，**不能用 WPF 的 Mouse.LeftButton**：
    /// 卡片是 ShowActivated=false（不抢焦点），窗口未激活时 WPF 的鼠标状态
    /// 一直是 Released，于是「点了外面」永远检测不到、卡片永远关不掉。
    /// 使用 GetAsyncKeyState 检测鼠标按键状态。
    ///
    /// 判定同时用两种信号，缺一不可：
    ///   1. 0x8000 当前是否按下 —— 检测「按下沿」；
    ///   2. 0x0001 自上次调用以来是否按过 —— 补漏。
    /// 只看按下沿会漏掉「按下与抬起都落在两次轮询之间」的快速点击，
    /// 用户表现为「点了外面没反应」。
    /// </summary>
    private void OutsideClickTick(object? sender, EventArgs e)
    {
        if (!IsVisible) return;
        if (TaskbarInterop.IsFullscreenOnWindowMonitor(_handle))
        {
            HideBubble();
            return;
        }

        short state = UnmanagedMethods.GetAsyncKeyState(UnmanagedMethods.VK_LBUTTON);
        bool isDown = (state & 0x8000) != 0;
        bool pressedSinceLast = (state & 0x0001) != 0;

        bool justPressed = (isDown && !_wasPrimaryDown) || pressedSinceLast;
        _wasPrimaryDown = isDown;

        if (!justPressed) return;

        if (!UnmanagedMethods.GetCursorPos(out var pt)) return;
        HandleOutsidePress(new Point(pt.X, pt.Y));
    }

    internal bool ContainsScreenPoint(Point screenPoint)
    {
        // 与 GetCursorPos 同用屏幕物理像素，切换趋势时按当前帧的窗口边界判断。
        return IsVisible && UnmanagedMethods.GetWindowRect(_handle, out var bounds) &&
            screenPoint.X >= bounds.Left && screenPoint.X < bounds.Right &&
            screenPoint.Y >= bounds.Top && screenPoint.Y < bounds.Bottom;
    }

    internal void HandleOutsidePress(Point screenPoint)
    {
        // 按下胶囊到 Click（松开）之间，保留旧卡片作为平移起点。
        if (!ContainsScreenPoint(screenPoint) && IsDeviceCapsuleAt?.Invoke(screenPoint) != true) HideBubble();
    }

    /// <summary>
    /// 在托盘图标上方切换显示/收起。
    ///
    /// 复用同一个窗口实例：收起走 Hide() 而不是 Close()。
    /// Close() 会销毁窗口、下次必须 new 一个，既慢又会让 WPF 反复重建整棵
    /// 视觉树与渲染资源（用户反馈「每次都像新开一个窗口」）。
    /// </summary>
    public void ToggleNear(double screenX, double screenY)
    {
        if (_toggling) return;
        _toggling = true;
        try
        {
            if (IsVisible)
            {
                HideBubble();
                return;
            }
            _anchorX = screenX;
            // 创建 HWND 期间测量 Window 会触发 WPF GetWindowMinMax 的 FailFast。
            // 在显示前只量内容，让 WPF 在 Show 中完成窗口本身的布局。
            var content = (FrameworkElement)Content;
            content.Measure(new Size(CardWidth, double.PositiveInfinity));
            PositionAtAnchor(content.DesiredSize.Height);
            Show();

            _wasPrimaryDown = (UnmanagedMethods.GetAsyncKeyState(UnmanagedMethods.VK_LBUTTON) & 0x8000) != 0;
            _outsideClickTimer.Start();
        }
        finally { _toggling = false; }
    }

    internal void HideBubble()
    {
        Hide();
        _outsideClickTimer.Stop();
    }

    /// <summary>
    /// 把卡片摆到托盘图标正上方。
    ///
    /// 水平方向**以锚点（托盘图标的 X）居中**，而不是固定贴屏幕右边 ——
    /// 后者会让卡片离图标很远，用户看到的卡片出现在右下角落，与图标脱节。
    /// 锚点由 TrayContext 在托盘图标被按下时记录，是图标真实位置；
    /// 右键菜单弹出后菜单自身会位移，那时再取光标就晚了。
    ///
    /// Win32 返回的锚点与溢出面板矩形是物理像素，而 WPF 的窗口位置与
    /// 工作区是 DIP，混用会让高 DPI 下锚点被当成 DIP 而钳到屏幕边缘。
    /// </summary>
    private void AdjustVerticalPosition()
    {
        if (IsVisible && !IsSwitchAnimating) PositionAtAnchor(ActualHeight > 0 ? ActualHeight : DesiredSize.Height);
    }

    private void PositionAtAnchor(double height)
    {
        if (_adjusting || height <= 0) return;

        _adjusting = true;
        try
        {
            var destination = CalculatePosition(height);
            Left = destination.X;
            Top = destination.Y;
        }
        catch
        {
            // 定位失败保持原位置，不影响功能
        }
        finally
        {
            _adjusting = false;
        }
    }

    private Point CalculatePosition(double height)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        var wa = SystemParameters.WorkArea;
        double minLeft = wa.Left + 8;
        double maxLeft = wa.Right - CardWidth - 8;
        double anchorDipX = HasAnchor ? _anchorX / scaleX : (wa.Right - 40);
        double left = Math.Clamp(anchorDipX - CardWidth / 2.0, minLeft, maxLeft);
        double top = Math.Max(wa.Top + 8, wa.Bottom - SpacingAboveTaskbar - height);

        if (UnmanagedMethods.TryGetOverflowPanelRect(out var panel))
        {
            double pl = panel.Left / scaleX, pr = panel.Right / scaleX;
            double pt = panel.Top / scaleY, pb = panel.Bottom / scaleY;
            bool vOverlap = top < pb && top + height > pt;
            bool hOverlap = left < pr && left + CardWidth > pl;
            if (vOverlap && hOverlap)
            {
                left = Math.Clamp((pl + pr) / 2 - CardWidth / 2, minLeft, maxLeft);
                top = Math.Max(wa.Top + 8, pt - SpacingAboveTaskbar - height);
            }
        }
        return new Point(left, top);
    }
}
