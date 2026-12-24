using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>
/// battery-tray 设置窗口：低电量提醒、外观与后台运行。
/// </summary>
public sealed class BatterySettingsWindow : Window
{
    private const double WindowWidth = 784;

    private readonly BatterySettings _settings;
    private readonly Grid _rootPanel;
    private readonly ScrollViewer _scroll = new();
    private UIElement? _settingsPage;
    private Button _aboutButton = null!;
    private Button _cancelButton = null!;
    private Button _saveButton = null!;
    private bool _showingAbout;

    /// <summary>标题栏文字：主页面显示「设置」，关于页显示「关于」。</summary>
    private TextBlock _titleText = null!;

    /// <summary>返回按钮，仅在关于页可见。</summary>
    private Button _backButton = null!;

    /// <summary>页面宿主：主设置页与关于页在此切换。</summary>
    private ContentControl _pageHost = null!;

    /// <summary>关于页上的「检查更新」按钮与状态文字。</summary>
    private Button? _checkUpdateButton;
    private TextBlock? _updateStatusText;
    private bool _updateCheckRunning;

    private Slider _lowSlider = null!;
    private Slider _criticalSlider = null!;
    private TextBlock _lowValue = null!;
    private TextBlock _criticalValue = null!;
    private CheckBox _notifyToggle = null!;
    private CheckBox _autostartToggle = null!;
    private WindowMaterial _material;
    private string _themeMode;
    private CheckBox _capsuleToggle = null!;
    private CheckBox _quietToggle = null!;
    private CheckBox _fullscreenToggle = null!;
    private CheckBox _chargeCompleteToggle = null!;
    private CheckBox _adaptiveRefreshToggle = null!;
    private CheckBox _usbStorageMonitorToggle = null!;
    private CheckBox _bluetoothChargeStateToggle = null!;
    private string _trayMode;
    private int _cooldownMinutes;
    private readonly List<(CheckBox box, string key, TextBlock model, TextBlock level)> _pinnedBoxes = new();
    private readonly StackPanel _deviceChoices = new() { Margin = new Thickness(16, 12, 16, 14) };
    private System.Windows.Controls.TextBox _quietStart = null!;
    private System.Windows.Controls.TextBox _quietEnd = null!;
    private TextBlock _quietError = null!;
    private TextBlock _thresholdError = null!;
    private readonly IReadOnlyList<DeviceReading> _knownDevices;

    private int _interval;

    public BatterySettingsWindow(BatterySettings settings, IReadOnlyList<DeviceReading>? knownDevices = null)
    {
        _settings = settings;
        _knownDevices = knownDevices ?? Array.Empty<DeviceReading>();
        _interval = Math.Max(5, settings.Interval);
        _themeMode = settings.ThemeMode;
        _material = settings.Material;
        _trayMode = settings.TrayDisplayMode;
        _cooldownMinutes = settings.NotifyCooldownMinutes;

        Title = "battery-tray · 设置";
        FontFamily = ThemeService.BodyFont;
        FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        // 保留原生 WS_CAPTION 供 DWM 合成 Mica，标题栏由 WindowChrome 自绘。
        WindowStyle = WindowStyle.SingleBorderWindow;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = false;
        Background = Brushes.Transparent;
        Width = Math.Min(WindowWidth, SystemParameters.WorkArea.Width - 32);
        Height = Math.Min(720, SystemParameters.WorkArea.Height - 32);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        ThemeService.ConfigureWindowChrome(this);

        FluentStylesLoader.Load(Resources);
        ThemeService.ApplyThemeResources(Resources);

        _rootPanel = new Grid { Margin = new Thickness(22, 16, 22, 18) };
        _rootPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _rootPanel.RowDefinitions.Add(new RowDefinition());
        _rootPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Content = ThemeService.CreateWindowSurface(_rootPanel);
        MemoryOptimizer.Track(this);

        Build();

        SourceInitialized += (_, _) => ThemeService.ApplyBackdrop(this);
        ContentRendered += (_, _) => ThemeService.ApplyBackdrop(this);
        ThemeService.ThemeChanged += OnThemeChanged;
        Closed += (_, _) =>
        {
            ThemeService.ThemeChanged -= OnThemeChanged;
            // 取消或直接关闭时恢复配置中的外观；保存时配置已更新。
            ThemeService.SetThemeMode(_settings.ThemeMode);
            ThemeService.SetMaterial(_settings.Material);
        };

        // 只在标题文字上拖动，避免关闭与返回按钮触发拖动。
        _titleText.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
            e.Handled = true;
        };

        KeyDown += (_, e) =>
        {
            // 去掉系统菜单后，仍允许用 Alt+F4 关闭设置并撤销预览。
            if (e.Key == Key.Escape || (e.SystemKey == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt))
            {
                e.Handled = true;
                Close();
            }
        };
    }

    private void OnThemeChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnThemeChanged));
            return;
        }
        ThemeService.ApplyThemeResources(Resources);
        ThemeService.ApplyBackdrop(this);
    }

    private void Build()
    {
        var header = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _backButton = new Button
        {
            Content = new TextBlock { Text = LucideIcons.ArrowLeft, FontFamily = ThemeService.LucideFont, FontSize = 16 },
            Width = 32, Height = 32, Padding = new Thickness(0), Margin = new Thickness(0, 0, 12, 0),
            ToolTip = "返回设置", Visibility = Visibility.Collapsed
        };
        _backButton.SetResourceReference(Button.StyleProperty, "FluentSecondaryButtonStyle");
        _backButton.Click += (_, _) => ShowSettingsPage();
        header.Children.Add(_backButton);

        _titleText = new TextBlock { Text = "设置", FontSize = 22, FontFamily = ThemeService.DisplayFont,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _titleText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
        Grid.SetColumn(_titleText, 1);
        header.Children.Add(_titleText);
        var close = new Button
        {
            Content = new TextBlock { Text = LucideIcons.X, FontFamily = ThemeService.LucideFont, FontSize = 15 },
            Width = 32, Height = 32, Padding = new Thickness(0), ToolTip = "关闭", VerticalAlignment = VerticalAlignment.Top
        };
        close.SetResourceReference(Button.StyleProperty, "FluentSecondaryButtonStyle");
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 2);
        header.Children.Add(close);
        _rootPanel.Children.Add(header);
        _settingsPage = BuildSettingsPage();
        _pageHost = new ContentControl { Content = _settingsPage, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        _scroll.Content = _pageHost;
        _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _scroll.PanningMode = PanningMode.VerticalOnly;
        _scroll.Focusable = false;
        Grid.SetRow(_scroll, 1);
        _rootPanel.Children.Add(_scroll);

        var footer = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        Grid.SetRow(footer, 2);
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _aboutButton = new Button { Content = "关于", Height = 38, HorizontalAlignment = HorizontalAlignment.Left };
        _aboutButton.SetResourceReference(Button.StyleProperty, "FluentSecondaryButtonStyle");
        _aboutButton.Click += (_, _) => { if (_showingAbout) ShowSettingsPage(); else ShowAboutPage(); };
        footer.Children.Add(_aboutButton);
        _cancelButton = new Button { Content = "取消", Height = 38, MinWidth = 72, Margin = new Thickness(0, 0, 10, 0) };
        _cancelButton.SetResourceReference(Button.StyleProperty, "FluentSecondaryButtonStyle");
        _cancelButton.SetResourceReference(Button.BorderBrushProperty, "ThemeCardBorder");
        _cancelButton.SetResourceReference(Button.BackgroundProperty, "ThemeCardBackground");
        _cancelButton.Click += (_, _) => Close();
        Grid.SetColumn(_cancelButton, 1);
        footer.Children.Add(_cancelButton);
        _saveButton = new Button { Content = "保存设置", Height = 38, MinWidth = 108, IsDefault = true };
        _saveButton.SetResourceReference(Button.StyleProperty, "FluentPrimaryButtonStyle");
        _saveButton.Click += (_, _) => Save();
        Grid.SetColumn(_saveButton, 2);
        footer.Children.Add(_saveButton);
        _rootPanel.Children.Add(footer);
    }

    /// <summary>切回设置主页面。</summary>
    private void ShowSettingsPage()
    {
        _titleText.Text = "设置";
        _backButton.Visibility = Visibility.Collapsed;
        _showingAbout = false;
        _pageHost.Content = _settingsPage;
        _aboutButton.Content = "关于";
        _cancelButton.Visibility = Visibility.Visible;
        _saveButton.Visibility = Visibility.Visible;
        _saveButton.IsDefault = true;
        _scroll.ScrollToTop();
    }

    /// <summary>切到「关于」二级页面。</summary>
    private void ShowAboutPage()
    {
        _titleText.Text = "关于";
        _backButton.Visibility = Visibility.Visible;
        _showingAbout = true;
        _pageHost.Content = BuildAboutPage();
        _aboutButton.Content = "返回设置";
        _cancelButton.Visibility = Visibility.Collapsed;
        _saveButton.Visibility = Visibility.Collapsed;
        _saveButton.IsDefault = false;
        _scroll.ScrollToTop();
    }

    /// <summary>
    /// 供界面自检宿主切到关于页（不经过按钮点击）。
    /// internal 接口仅向 VisualChecks 测试宿主开放。
    /// </summary>
    internal void ShowAboutPageForTest() => ShowAboutPage();

    /// <summary>供界面自检宿主切回设置页。</summary>
    internal void ShowSettingsPageForTest() => ShowSettingsPage();

    /// <summary>主设置页：分组卡片。</summary>
    private UIElement BuildSettingsPage()
    {
        _lowValue = CreateValueBadge();
        _criticalValue = CreateValueBadge();
        _lowSlider = CreatePercentSlider(Math.Clamp(_settings.LowThreshold, 5, 50), 5, 50, v => _lowValue.Text = $"{v:0}%");
        _criticalSlider = CreatePercentSlider(Math.Clamp(_settings.CriticalThreshold, 5, 30), 5, 30, v => _criticalValue.Text = $"{v:0}%", critical: true);
        _lowValue.Text = $"{_lowSlider.Value:0}%";
        _criticalValue.Text = $"{_criticalSlider.Value:0}%";
        _criticalValue.SetResourceReference(TextBlock.ForegroundProperty, "ThemeCritical");
        var thresholds = new Grid();
        thresholds.ColumnDefinitions.Add(new ColumnDefinition());
        thresholds.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        thresholds.ColumnDefinitions.Add(new ColumnDefinition());
        thresholds.Children.Add(CreateSliderRow("低电量提醒阈值", _lowSlider, _lowValue, "5%", "50%"));
        var divider = new Border { Width = 1, Margin = new Thickness(0, 14, 0, 14) };
        divider.SetResourceReference(Border.BackgroundProperty, "ThemeCardBorder");
        Grid.SetColumn(divider, 1);
        thresholds.Children.Add(divider);
        var critical = CreateSliderRow("严重低电量阈值", _criticalSlider, _criticalValue, "5%", "30%");
        Grid.SetColumn(critical, 2);
        thresholds.Children.Add(critical);
        _thresholdError = CreateErrorText();
        _lowSlider.ValueChanged += (_, _) => ValidateThresholds();
        _criticalSlider.ValueChanged += (_, _) => ValidateThresholds();
        _notifyToggle = CreateToggle(_settings.NotifyEnabled);
        _quietToggle = CreateToggle(_settings.QuietHoursEnabled);
        _fullscreenToggle = CreateToggle(_settings.SuppressFullscreenNotifications);
        _chargeCompleteToggle = CreateToggle(_settings.NotifyChargeComplete);
        var cooldowns = CreateSegments("提醒冷却", _cooldownMinutes,
            [(0, "不限制"), (15, "15 分"), (30, "30 分"), (60, "1 小时"), (120, "2 小时")],
            minutes => _cooldownMinutes = minutes);
        _quietStart = CreateTimeInput(_settings.QuietStartMinutes, "静默开始时间");
        _quietEnd = CreateTimeInput(_settings.QuietEndMinutes, "静默结束时间");
        _quietError = CreateErrorText();
        var quietRange = new Grid { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 268 };
        quietRange.ColumnDefinitions.Add(new ColumnDefinition());
        quietRange.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        quietRange.ColumnDefinitions.Add(new ColumnDefinition());
        quietRange.Children.Add(_quietStart);
        // 用固定宽度且居中的分隔列保证两个输入框到“至”的间距对称，
        // 不受“至”字自身字形宽度和左右边距差异影响。
        var dashHost = new Grid { Width = 28, HorizontalAlignment = HorizontalAlignment.Center };
        dashHost.Children.Add(new TextBlock
        {
            Text = "至",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            // “至”的墨迹在字形框内略偏右，左移 1.5px 做视觉居中。
            Margin = new Thickness(0, 0, 3, 0),
        }.WithResource(TextBlock.ForegroundProperty, "ThemeTextSecondary"));
        Grid.SetColumn(dashHost, 1);
        quietRange.Children.Add(dashHost);
        Grid.SetColumn(_quietEnd, 2);
        quietRange.Children.Add(_quietEnd);
        _quietStart.TextChanged += (_, _) => ValidateQuietInputs();
        _quietEnd.TextChanged += (_, _) => ValidateQuietInputs();
        var alerts = WrapGroupInCard(CreateGroupHeader("电量阈值与提醒"), thresholds, _thresholdError, CreateDivider(),
            CreateToggleRow("启用低电量桌面通知", _notifyToggle),
            CreateToggleRow("设备充满时提醒", _chargeCompleteToggle),
            CreateToggleRow("全屏应用时延后提醒", _fullscreenToggle),
            CreateToggleRow("启用静默时段", _quietToggle),
            CreateChoiceRow("静默时段", quietRange, hint: "时间使用 24 小时制，例如 22:30。静默时段结束后再提醒。"),
            _quietError,
            CreateDivider(), CreateChoiceRow("提醒冷却", cooldowns, minChoiceWidth: 240,
                hint: "同一设备的重复提醒按所选间隔发送。静默时段或全屏应用结束后，再显示延后的提醒。"));

        var intervals = CreateSegments("后台刷新间隔", _interval,
            [(10, "10 秒"), (15, "15 秒"), (30, "30 秒"), (60, "1 分"), (120, "2 分")],
            seconds => _interval = seconds);
        intervals.Margin = new Thickness(16, 8, 16, 0);
        var themes = CreateSegments("外观主题", _themeMode,
            [("system", "跟随系统"), ("light", "浅色"), ("dark", "深色")], mode =>
            {
                _themeMode = mode;
                ThemeService.SetThemeMode(mode);
            });
        var materials = CreateSegments("窗口材质", _material,
            [(WindowMaterial.Solid, "纯色"), (WindowMaterial.Mica, "Mica"), (WindowMaterial.Acrylic, "亚克力")], material =>
            {
                _material = material;
                ThemeService.SetMaterial(material);
            });
        _capsuleToggle = CreateToggle(_settings.TaskbarCapsules);
        _usbStorageMonitorToggle = CreateToggle(_settings.UsbStorageMonitorEnabled);
        var trayModes = CreateSegments("托盘图标", _trayMode,
            [("lowest", "最低电量"), ("kind", "按类型轮换"), ("alert", "仅异常提醒")],
            mode => _trayMode = mode);
        UpdateDevices(_knownDevices);
        var appearance = WrapGroupInCard(CreateGroupHeader("外观与任务栏"),
            CreateChoiceRow("主题", themes), CreateChoiceRow("材质", materials), CreateDivider(),
            CreateToggleRow("显示设备电量胶囊", _capsuleToggle, "点击任务栏堆叠即可展开，点击设备查看详情。点击外侧可收起堆叠。"));
        var trayDisplay = WrapGroupInCard(CreateGroupHeader("托盘与胶囊显示"),
            CreateChoiceRow("托盘图标", trayModes, hint: "最低电量：显示电量最低的在线设备。按类型轮换：轮换显示鼠标、键盘和耳机。仅异常提醒：电量正常时显示对勾。"),
            CreateDivider(),
            CreateToggleRow("启用 USB 存储监控", _usbStorageMonitorToggle,
                "在托盘菜单显示入口。窗口打开时每秒采样 USB 磁盘读写活动。"),
            CreateDivider(), _deviceChoices);

        _autostartToggle = CreateToggle(AutoStartService.IsEnabled());
        _autostartToggle.IsEnabled = !AppIdentity.IsDevelopment;
        var startup = CreateToggleRow("开机自动启动", _autostartToggle);
        _adaptiveRefreshToggle = CreateToggle(_settings.AdaptiveRefreshEnabled);
        var adaptiveRefresh = CreateToggleRow("自适应后台刷新", _adaptiveRefreshToggle,
            "设备充电、状态变化或打开详情时缩短轮询间隔。关闭后使用上方设置的固定间隔。设备事件和掉读重试仍会即时触发。");
        _bluetoothChargeStateToggle = CreateToggle(_settings.BluetoothChargeStateEnabled);
        var bluetoothChargeState = CreateToggleRow("读取蓝牙充电状态", _bluetoothChargeStateToggle,
            "从支持标准 Battery Power State 特征的 BLE 设备读取充电状态。关闭后仍会读取电量。");
        var intervalLabel = new TextBlock { Text = "后台刷新间隔", VerticalAlignment = VerticalAlignment.Center }
            .WithResource(TextBlock.ForegroundProperty, "ThemeTextPrimary");
        var separator = new Border().WithResource(Border.BackgroundProperty, "ThemeCardBorder");
        var background = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        UIElement[] controls = [intervalLabel, intervals, adaptiveRefresh, bluetoothChargeState, separator, startup];
        foreach (var control in controls) background.Children.Add(control);
        var general = WrapInCard(background);
        var page = new Grid();
        var leftColumn = new StackPanel();
        var rightColumn = new StackPanel();
        var singleStack = new StackPanel();
        UIElement[] leftCards = [alerts, general];
        UIElement[] rightCards = [appearance, trayDisplay];
        UIElement[] singleCards = [alerts, appearance, trayDisplay, general];
        void ArrangeSections(bool singleColumn)
        {
            int columns = singleColumn ? 1 : 2;
            if (page.ColumnDefinitions.Count == columns) return;
            leftColumn.Children.Clear();
            rightColumn.Children.Clear();
            singleStack.Children.Clear();
            page.ColumnDefinitions.Clear();
            page.RowDefinitions.Clear();
            for (int i = 0; i < columns; i++) page.ColumnDefinitions.Add(new ColumnDefinition());
            page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.Children.Clear();
            if (singleColumn)
            {
                foreach (var card in singleCards) singleStack.Children.Add(card);
                page.Children.Add(singleStack);
            }
            else
            {
                foreach (var card in leftCards) leftColumn.Children.Add(card);
                foreach (var card in rightCards) rightColumn.Children.Add(card);
                page.Children.Add(leftColumn);
                page.Children.Add(rightColumn);
                Grid.SetColumn(rightColumn, 1);
            }
            alerts.Margin = new Thickness(0, 0, singleColumn ? 0 : 7, 0);
            general.Margin = new Thickness(0, 14, singleColumn ? 0 : 7, 0);
            appearance.Margin = singleColumn ? new Thickness(0, 14, 0, 0) : new Thickness(7, 0, 0, 0);
            trayDisplay.Margin = singleColumn ? new Thickness(0, 14, 0, 0) : new Thickness(7, 14, 0, 0);

            background.ColumnDefinitions.Clear();
            background.RowDefinitions.Clear();
            intervalLabel.Margin = new Thickness(16, 8, 16, 0);
            separator.Margin = new Thickness(16, 8, 16, 0);
            background.ColumnDefinitions.Add(new ColumnDefinition());
            foreach (var control in controls)
                background.RowDefinitions.Add(new RowDefinition { Height = control == separator ? new GridLength(1) : GridLength.Auto });
            for (int i = 0; i < controls.Length; i++)
            {
                Grid.SetColumn(controls[i], 0);
                Grid.SetRow(controls[i], i);
            }
        }
        ArrangeSections(Width < 720);
        SizeChanged += (_, e) => ArrangeSections(e.NewSize.Width < 720);
        return page;
    }

    // ───────────── 关于页 ─────────────

    private const string RepoOwner = "yixing233";
    private const string RepoName = "logi-tray";
    private const string RepoUrl = "https://github.com/" + RepoOwner + "/" + RepoName;
    private const string AuthorName = "yixing233";
    private const string LicenseName = "GPL-3.0";

    /// <summary>「关于」二级页面：图标、名称版本、作者、协议、仓库、检查更新。</summary>
    private UIElement BuildAboutPage()
    {
        _checkUpdateButton = null;
        _updateStatusText = null;
        var page = new StackPanel();
        var hero = new Grid { Margin = new Thickness(0, 8, 0, 30) };
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        hero.Children.Add(new Image { Source = LoadAppIcon(), Width = 84, Height = 84, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 20, 0) });
        var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var product = InformationTip.Label("battery-tray", "多品牌无线鼠标、键盘和耳机电量托盘工具。支持罗技、迈从、ATK / VXE / VGN，以及带标准电量服务的蓝牙 LE 设备。",
            28, weight: FontWeights.SemiBold);
        product.HorizontalAlignment = HorizontalAlignment.Left;
        identity.Children.Add(product);
        identity.Children.Add(new TextBlock { Text = $"版本 {AppVersion()}", FontSize = 11, Foreground = ThemeService.TechBlueBrush, Margin = new Thickness(0, 9, 0, 0) });
        Grid.SetColumn(identity, 1);
        hero.Children.Add(identity);
        page.Children.Add(hero);
        page.Children.Add(CreateGroupHeader("项目信息", insideCard: false));
        var info = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
        info.Children.Add(CreateInfoRow("作者", AuthorName, null, false));
        info.Children.Add(CreateInfoRow("开源协议", LicenseName, null, false));
        info.Children.Add(CreateInfoRow("仓库地址", $"{RepoOwner}/{RepoName}", RepoUrl, true));
        page.Children.Add(WrapInCard(info));
        page.Children.Add(CreateGroupHeader("软件更新", insideCard: false));
        var update = new Grid { Margin = new Thickness(18, 16, 18, 16) };
        update.ColumnDefinitions.Add(new ColumnDefinition());
        update.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _updateStatusText = new TextBlock { Text = "尚未检查", FontSize = 12, Foreground = ThemeService.SecondaryTextBrush, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        update.Children.Add(_updateStatusText);
        _checkUpdateButton = new Button { Content = "检查更新", Height = 36, MinWidth = 104 };
        _checkUpdateButton.SetResourceReference(Button.StyleProperty, "FluentPrimaryButtonStyle");
        _checkUpdateButton.Click += (_, _) => CheckForUpdatesAsync();
        Grid.SetColumn(_checkUpdateButton, 1);
        update.Children.Add(_checkUpdateButton);
        page.Children.Add(WrapInCard(update));
        return page;
    }

    /// <summary>一行「标签：值」，值可选渲染成可点击链接。</summary>
    private UIElement CreateInfoRow(string label, string value, string? linkUrl,
                                    bool isLast)
    {
        var grid = new Grid { Margin = new Thickness(0, 5, 0, isLast ? 5 : 15) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });

        var labelText = new TextBlock
        {
            Text = label,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        labelText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextSecondary");
        Grid.SetColumn(labelText, 0);
        grid.Children.Add(labelText);

        if (linkUrl == null)
        {
            var valueText = new TextBlock
            {
                Text = value,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            valueText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
            Grid.SetColumn(valueText, 1);
            grid.Children.Add(valueText);
        }
        else
        {
            string url = linkUrl;
            var link = new Button
            {
                Content = value,
                FontSize = 12,
                Height = 26,
                Padding = new Thickness(8, 0, 10, 0),
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = url,
            };
            link.SetResourceReference(Button.StyleProperty, "FluentSecondaryButtonStyle");
            link.SetResourceReference(Button.ForegroundProperty, "ThemeAccent");
            link.Click += (_, _) => OpenUrl(url);
            Grid.SetColumn(link, 1);
            grid.Children.Add(link);
        }

        return grid;
    }

    /// <summary>把内容包进一张卡片（与设置页样式一致，但无底部外边距）。</summary>
    private static Border WrapInCard(UIElement child)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Child = child
        };
        border.SetResourceReference(Border.BackgroundProperty, "ThemeCardBackground");
        border.SetResourceReference(Border.BorderBrushProperty, "ThemeCardBorder");
        return border;
    }

    /// <summary>取应用图标。先从磁盘读 app.png（与程序集名无关，最可靠）。</summary>
    private static System.Windows.Media.ImageSource? LoadAppIcon()
    {
        try
        {
            string png = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.png");
            if (File.Exists(png))
            {
                return System.Windows.Media.Imaging.BitmapFrame.Create(
                    new Uri(png),
                    System.Windows.Media.Imaging.BitmapCreateOptions.None,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            }
        }
        catch { }

        // 退回到程序集资源（按本程序集名拼 URI，不能用 GetEntryAssembly）
        try
        {
            string asm = typeof(BatterySettingsWindow).Assembly.GetName().Name ?? "battery-tray";
            return System.Windows.Media.Imaging.BitmapFrame.Create(
                new Uri($"pack://application:,,,/{asm};component/app.png", UriKind.Absolute),
                System.Windows.Media.Imaging.BitmapCreateOptions.None,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        }
        catch { }

        return null;
    }

    /// <summary>取应用版本号（如 1.1.0）。</summary>
    private static string AppVersion()
    {
        try
        {
            var asm = System.Reflection.Assembly.GetExecutingAssembly();
            var info = asm.GetCustomAttributes(
                typeof(System.Reflection.AssemblyInformationalVersionAttribute), false);
            if (info.Length > 0 &&
                info[0] is System.Reflection.AssemblyInformationalVersionAttribute iv &&
                !string.IsNullOrWhiteSpace(iv.InformationalVersion))
            {
                string v = iv.InformationalVersion;
                int plus = v.IndexOf('+');
                return plus > 0 ? v.Substring(0, plus) : v;
            }

            var ver = asm.GetName().Version;
            return ver == null ? "1.0.0" : $"{ver.Major}.{ver.Minor}.{ver.Build}";
        }
        catch
        {
            return "1.0.0";
        }
    }

    /// <summary>用默认浏览器打开链接。</summary>
    private static void OpenUrl(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            // 打不开链接不该影响其它功能
        }
    }

    /// <summary>
    /// 查询 GitHub 最新 release 并与当前版本比较。只做只读 GET，不改本地文件。
    ///
    /// 只比较 battery-tray 安装包的版本，忽略旧版资产与发布 tag 的差异。
    /// </summary>
    private async void CheckForUpdatesAsync()
    {
        if (_updateCheckRunning || _checkUpdateButton == null || _updateStatusText == null)
        {
            return;
        }

        _updateCheckRunning = true;
        var button = _checkUpdateButton;
        var status = _updateStatusText;

        button.IsEnabled = false;
        button.Content = "检查中…";
        status.Text = "正在查询最新版本…";

        try
        {
            var lookup = await UpdateChecker
                .LookupAsync(AppIdentity.Name, "battery-tray-update-check")
                .ConfigureAwait(true);

            if (lookup == null)
            {
                status.Text = "未能获取版本信息，请稍后重试";
                return;
            }

            string current = AppVersion();

            // 资产列表没取到（网络抖动）不能说「已是最新」——那是撒谎。
            if (!lookup.AssetsResolved)
            {
                status.Text = "未能获取版本信息，请稍后重试";
                return;
            }

            // 该发布里没有本版的包（例如只重发了别的版本）：不提示更新，避免
            // 把用户引到一个下不到自己包的页面。
            if (string.IsNullOrWhiteSpace(lookup.AssetVersion))
            {
                status.Text = $"已是最新版本 {current}";
                return;
            }

            if (UpdateChecker.CompareVersions(lookup.AssetVersion, current) > 0)
            {
                status.Text = $"发现新版本 {lookup.AssetVersion}";
                if (MessageBox.Show(this,
                        $"发现新版本 {lookup.AssetVersion}（当前 {current}）。\n\n是否前往下载页面？",
                        "battery-tray 检查更新",
                        MessageBoxButton.YesNo, MessageBoxImage.Information)
                    == MessageBoxResult.Yes)
                {
                    OpenUrl($"{UpdateChecker.RepoUrl}/releases/latest");
                }
            }
            else
            {
                status.Text = $"已是最新版本 {current}";
            }
        }
        catch
        {
            status.Text = "检查更新失败，请确认网络连接";
        }
        finally
        {
            button.Content = "检查更新";
            button.IsEnabled = true;
            _updateCheckRunning = false;
        }
    }

    // ───────────── 组件构造 ─────────────

    private static TextBlock CreateGroupHeader(string text, bool insideCard = true)
    {
        // 使用共享图标按钮样式与配色；分组标题在 DeviceCardWidgets 里有同款，
        // 但设置页需要左对齐的纯标题（不带副标题与按钮），因此这里保持一致的字号与颜色。
        var header = new TextBlock
        {
            Text = text,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Margin = insideCard ? new Thickness(16, 14, 16, 4) : new Thickness(0, 14, 0, 10)
        };
        header.SetResourceReference(TextBlock.ForegroundProperty, "ThemeGroupHeader");
        return header;
    }

    private TextBlock CreateValueBadge()
    {
        var tb = new TextBlock
        {
            FontSize = 24,
            FontFamily = ThemeService.DisplayFont,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 3, 0, 3)
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
        return tb;
    }

    private static Slider CreatePercentSlider(int value, int min, int max,
                                              Action<double> onChanged,
                                              bool critical = false)
    {
        var s = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0)
        };
        s.SetResourceReference(StyleProperty,
            critical ? "FluentCriticalSliderStyle" : "FluentSliderStyle");
        s.ValueChanged += (_, e) => onChanged(e.NewValue);
        return s;
    }

    private static System.Windows.Controls.TextBox CreateTimeInput(int minutes, string accessibleName)
    {
        var input = new System.Windows.Controls.TextBox
        {
            Text = TimeInput.Format(minutes),
            MaxLength = 5,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 84,
        };
        input.SetResourceReference(StyleProperty, "FluentTextBoxStyle");
        System.Windows.Automation.AutomationProperties.SetName(input, accessibleName);
        return input;
    }

    private static TextBlock CreateErrorText() => new TextBlock
    {
        FontSize = 11,
        Margin = new Thickness(16, 0, 16, 8),
        TextWrapping = TextWrapping.Wrap,
        Visibility = Visibility.Collapsed
    }.WithResource(TextBlock.ForegroundProperty, "ThemeCritical");

    private bool ValidateThresholds()
    {
        bool valid = _criticalSlider.Value < _lowSlider.Value;
        _thresholdError.Text = valid ? "" : "请将严重低电量阈值调到低电量提醒阈值以下。";
        _thresholdError.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
        return valid;
    }

    private bool ValidateQuietInputs()
    {
        bool startValid = TimeInput.TryParse(_quietStart.Text, out int start);
        bool endValid = TimeInput.TryParse(_quietEnd.Text, out int end);
        bool equal = startValid && endValid && start == end;
        bool valid = startValid && endValid && !equal;
        string message = !startValid ? "开始时间格式应为 HH:mm，例如 22:30。"
            : !endValid ? "结束时间格式应为 HH:mm，例如 08:00。"
            : equal ? "开始时间和结束时间不能相同。" : "";
        _quietError.Text = message;
        _quietError.Visibility = valid ? Visibility.Collapsed : Visibility.Visible;
        SetTimeInputError(_quietStart, !startValid || equal);
        SetTimeInputError(_quietEnd, !endValid || equal);
        return valid;
    }

    private static void SetTimeInputError(System.Windows.Controls.TextBox input, bool error)
    {
        if (error) input.SetResourceReference(BorderBrushProperty, "ThemeCritical");
        else input.ClearValue(BorderBrushProperty);
    }

    /// <summary>
    /// 创建开关本体。
    ///
    /// 注意：**不要把文字放进 Content**。FluentToggleSwitchStyle 的模板只渲染
    /// 一个胶囊开关、没有 ContentPresenter，Content 会被静默丢弃 ——
    /// 表现为一整排没有文字的空开关（截图核对时发现的）。
    /// 文字由 <see cref="CreateToggleRow"/> 作为独立 TextBlock 放在旁边。
    /// </summary>
    private static CheckBox CreateToggle(bool isChecked)
    {
        var cb = new CheckBox
        {
            IsChecked = isChecked,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Cursor = Cursors.Hand
        };
        cb.SetResourceReference(StyleProperty, "FluentToggleSwitchStyle");
        return cb;
    }

    /// <summary>阈值行：左标题 + 右数值 + 下一行滑块 + 两端刻度。</summary>
    private static UIElement CreateSliderRow(string label, Slider slider, TextBlock value, string minText, string maxText)
    {
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        var panel = new StackPanel { Margin = new Thickness(16, 9, 16, 12) };
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12 }
            .WithResource(TextBlock.ForegroundProperty, "ThemeTextSecondary"));
        panel.Children.Add(value);
        panel.Children.Add(slider);
        var range = new Grid();
        range.ColumnDefinitions.Add(new ColumnDefinition());
        range.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        range.Children.Add(new TextBlock { Text = minText, FontSize = 10 }.WithResource(TextBlock.ForegroundProperty, "ThemeTextFaint"));
        var maximum = new TextBlock { Text = maxText, FontSize = 10 }.WithResource(TextBlock.ForegroundProperty, "ThemeTextFaint");
        Grid.SetColumn(maximum, 1);
        range.Children.Add(maximum);
        panel.Children.Add(range);
        return panel;
    }

    private static Grid CreateChoiceRow(string label, FrameworkElement choices, double minChoiceWidth = 216, string? hint = null)
    {
        var row = new Grid { Margin = new Thickness(16, 6, 16, 6) };
        // 标签列按实际文字宽度自适应，避免四字中文或较长标签被 50px 固定列裁切。
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var text = InformationTip.Label(label, hint);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(0, 0, 14, 0);
        row.Children.Add(text);
        Grid.SetColumn(choices, 1);
        row.Children.Add(choices);
        // 在窄屏或双栏临界宽度，整组选项换行，保留按钮内边距和时间输入空间。
        row.SizeChanged += (_, e) =>
        {
            bool stacked = e.NewSize.Width < text.DesiredSize.Width + minChoiceWidth;
            if (stacked == (Grid.GetRow(choices) == 1)) return;
            Grid.SetRow(choices, stacked ? 1 : 0);
            Grid.SetColumn(choices, stacked ? 0 : 1);
            Grid.SetColumnSpan(choices, stacked ? 2 : 1);
            choices.Margin = new Thickness(0, stacked ? 8 : 0, 0, 0);
        };
        return row;
    }

    /// <summary>开关行：左侧文字标签 + 右侧开关（同一行）。</summary>
    private static UIElement CreateToggleRow(string label, CheckBox toggle, string? hint = null)
    {
        System.Windows.Automation.AutomationProperties.SetName(toggle, label);
        var grid = new Grid { Margin = new Thickness(16, 7, 16, 7), MinHeight = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = InformationTip.Label(label, hint);
        text.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        return grid;
    }

    private static Border CreateDivider() => new Border { Height = 1, Margin = new Thickness(16, 0, 16, 0) }
        .WithResource(Border.BackgroundProperty, "ThemeCardBorder");

    private static Border WrapGroupInCard(params UIElement[] rows)
    {
        var panel = new StackPanel();
        foreach (var row in rows)
        {
            panel.Children.Add(row);
        }

        return WrapInCard(panel);
    }

    private static Border CreateSegments<T>(string group, T selected, (T Value, string Label)[] options, Action<T> select)
    {
        var items = new UniformGrid { Rows = 1, Columns = options.Length };
        void RefreshSelection()
        {
            foreach (Button item in items.Children)
            {
                bool active = Equals(item.Tag, selected);
                item.SetResourceReference(StyleProperty, active ? "SettingsSelectedSegmentStyle" : "SettingsSegmentStyle");
                System.Windows.Automation.AutomationProperties.SetItemStatus(item, active ? "已选择" : "");
            }
        }
        foreach (var (value, label) in options)
        {
            var button = new Button { Tag = value, Content = label };
            System.Windows.Automation.AutomationProperties.SetName(button, $"{group} {label}");
            if (value is WindowMaterial.Mica && !ThemeService.SupportsMica)
            {
                button.IsEnabled = false;
                button.ToolTip = "Mica 需要 Windows 11 22H2 或更高版本，当前使用纯色。";
                ToolTipService.SetShowOnDisabled(button, true);
            }
            button.Click += (_, _) =>
            {
                selected = value;
                RefreshSelection();
                select(value);
            };
            items.Children.Add(button);
        }
        RefreshSelection();
        return new Border { Child = items, CornerRadius = new CornerRadius(10), Padding = new Thickness(2, 3, 2, 3) }
            .WithResource(Border.BackgroundProperty, "ThemeControlTrack");
    }

    internal void UpdateDevices(IReadOnlyList<DeviceReading> devices)
    {
        // 只更新状态文字，保留用户正在勾选的行以及尚未保存的选择。
        foreach (var (box, key, model, level) in _pinnedBoxes)
        {
            var device = devices.FirstOrDefault(d => d.Key == key);
            level.Text = device?.DisplayStatus ?? "已断开";
            if (device != null) model.Text = device.Name;
            box.ToolTip = device is { HasLastKnown: true } ? device.SummaryLine : model.Text;
            System.Windows.Automation.AutomationProperties.SetName(box, $"固定 {model.Text}，{level.Text}");
        }
        var panel = _deviceChoices;
        var keys = _settings.PinnedDeviceKeys.Concat(devices.Select(d => d.Key))
            .Where(key => !string.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).Take(24).ToList();
        if (_pinnedBoxes.Count == 0)
        {
            panel.Children.Clear();
            AddDeviceHeading(panel, keys.Count == 0);
        }
        foreach (var key in keys)
        {
            if (_pinnedBoxes.Count >= 24 || _pinnedBoxes.Any(p => p.key == key)) continue;
            var device = devices.FirstOrDefault(d => d.Key == key);
            string name = device?.Name ?? key;
            string status = device?.DisplayStatus ?? "已断开";
            var content = new Grid();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(27) });
            content.ColumnDefinitions.Add(new ColumnDefinition());
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = DeviceTypeIcon.Create(device?.Kind ?? DeviceKind.Other);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ThemeTextSecondary");
            content.Children.Add(icon);
            var model = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(model, 1);
            content.Children.Add(model);
            var level = new TextBlock { Text = status, Margin = new Thickness(8, 0, 0, 0), FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center }.WithResource(TextBlock.ForegroundProperty, "ThemeTextSecondary");
            Grid.SetColumn(level, 2);
            content.Children.Add(level);
            var box = new CheckBox { Content = content, ToolTip = device is { HasLastKnown: true } ? device.SummaryLine : name,
                IsChecked = _settings.PinnedDeviceKeys.Contains(key, StringComparer.Ordinal) };
            box.SetResourceReference(StyleProperty, "DeviceChoiceStyle");
            System.Windows.Automation.AutomationProperties.SetName(box, $"固定 {name}，{status}");
            _pinnedBoxes.Add((box, key, model, level));
            panel.Children.Add(box);
        }
    }

    private static void AddDeviceHeading(StackPanel panel, bool empty)
    {
        var hint = empty ? "读取到设备后，即可在这里固定常用设备。" : "勾选后，设备会优先显示在胶囊和托盘菜单中。";
        var heading = InformationTip.Label("固定设备", hint, weight: FontWeights.Medium);
        heading.HorizontalAlignment = HorizontalAlignment.Left;
        heading.Margin = new Thickness(0, 0, 0, 6);
        panel.Children.Add(heading);
        if (empty)
            panel.Children.Add(new TextBlock { Text = "暂无设备", Margin = new Thickness(0, 4, 0, 0) }
                .WithResource(TextBlock.ForegroundProperty, "ThemeTextSecondary"));
    }

    // ───────────── 保存 ─────────────

    private void Save()
    {
        int low = (int)_lowSlider.Value;
        int critical = (int)_criticalSlider.Value;

        // 严重阈值必须低于普通阈值，否则提醒层级失去意义
        if (!ValidateThresholds())
        {
            _criticalSlider.Focus();
            _thresholdError.BringIntoView();
            return;
        }
        if (!ValidateQuietInputs())
        {
            (TimeInput.TryParse(_quietStart.Text, out _) ? _quietEnd : _quietStart).Focus();
            _quietError.BringIntoView();
            return;
        }

        _settings.LowThreshold = low;
        _settings.CriticalThreshold = critical;
        _settings.NotifyEnabled = _notifyToggle.IsChecked == true;
        _settings.Interval = _interval;
        _settings.ThemeMode = _themeMode;
        _settings.Material = _material;
        _settings.TaskbarCapsules = _capsuleToggle.IsChecked == true;
        _settings.AdaptiveRefreshEnabled = _adaptiveRefreshToggle.IsChecked == true;
        _settings.BluetoothChargeStateEnabled = _bluetoothChargeStateToggle.IsChecked == true;
        _settings.UsbStorageMonitorEnabled = _usbStorageMonitorToggle.IsChecked == true;
        _settings.NotifyCooldownMinutes = _cooldownMinutes;
        _settings.QuietHoursEnabled = _quietToggle.IsChecked == true;
        _settings.SuppressFullscreenNotifications = _fullscreenToggle.IsChecked == true;
        _settings.NotifyChargeComplete = _chargeCompleteToggle.IsChecked == true;
        TimeInput.TryParse(_quietStart.Text, out int quietStart);
        TimeInput.TryParse(_quietEnd.Text, out int quietEnd);
        _settings.QuietStartMinutes = quietStart;
        _settings.QuietEndMinutes = quietEnd;
        _settings.TrayDisplayMode = _trayMode;
        var newlyPinned = _pinnedBoxes
            .Where(item => item.box.IsChecked == true)
            .Select(item => item.key)
            .ToList();
        _settings.PinnedDeviceKeys = newlyPinned
            .Concat(_settings.PinnedDeviceKeys.Where(k => !_pinnedBoxes.Any(p => p.key == k)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        try
        {
            if (_autostartToggle.IsChecked == true) AutoStartService.Enable();
            else AutoStartService.Disable();
            _settings.Autostart = _autostartToggle.IsChecked == true;
        }
        catch
        {
            // 自启失败不应阻止其它设置保存
        }

        // 必须在这里落盘：持久化属于本窗口的职责。
        // 依赖调用方保存会导致「直接打开设置窗口」时改动全部丢失。
        _settings.Save();

        Close();
    }
}

/// <summary>TextBlock 设置资源引用的小helper，避免每处都写两行。</summary>
internal static class FrameworkElementExtensions
{
    public static T WithResource<T>(this T element,
        System.Windows.DependencyProperty property, object key)
        where T : FrameworkElement
    {
        element.SetResourceReference(property, key);
        return element;
    }
}
