using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>
/// battery-tray 设置窗口：Fluent 亚克力界面、设备来源与低电量提醒。
/// </summary>
public sealed class BatterySettingsWindow : Window
{
    private const double WindowWidth = 488;
    private const double CardCornerRadius = 16;

    private readonly BatterySettings _settings;
    private readonly Border _cardBorder;
    private readonly StackPanel _rootPanel;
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
    private CheckBox _srcLogitech = null!;
    private CheckBox _srcMchose = null!;
    private CheckBox _srcAtk = null!;

    private readonly List<(Button button, int seconds)> _intervalButtons = new();
    private int _interval;

    public BatterySettingsWindow(BatterySettings settings)
    {
        _settings = settings;
        _interval = Math.Max(5, settings.Interval);

        Title = "battery-tray · 设置";
        FontFamily = ThemeService.BodyFont;
        FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = false;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.Height;
        Width = WindowWidth;
        MaxHeight = Math.Max(420, SystemParameters.WorkArea.Height - 40);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        System.Windows.Shell.WindowChrome.SetWindowChrome(this,
            new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 0,
                CornerRadius = new CornerRadius(CardCornerRadius),
                GlassFrameThickness = new Thickness(-1),
                ResizeBorderThickness = new Thickness(0)
            });

        FluentStylesLoader.Load(Resources);
        ThemeService.ApplyThemeResources(Resources);

        _rootPanel = new StackPanel { Margin = new Thickness(24) };

        _cardBorder = new Border
        {
            CornerRadius = new CornerRadius(CardCornerRadius),
            BorderThickness = new Thickness(1),
            Background = ThemeService.WindowSurfaceBrush,
            Child = _rootPanel
        };
        _cardBorder.SetResourceReference(Border.BorderBrushProperty, "ThemeCardBorder");
        _cardBorder.SetResourceReference(Border.BackgroundProperty, "ThemeWindowBackground");
        Content = _cardBorder;

        Build();

        SourceInitialized += (_, _) => ThemeService.ApplyAcrylicBackdrop(this);
        ContentRendered += (_, _) => ThemeService.ApplyAcrylicBackdrop(this);
        ThemeService.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => ThemeService.ThemeChanged -= OnThemeChanged;

        // 只在标题文字上拖动，避免关闭与返回按钮触发拖动。
        _titleText.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
            e.Handled = true;
        };

        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void OnThemeChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnThemeChanged));
            return;
        }
        ThemeService.ApplyThemeResources(Resources);
        ThemeService.ApplyAcrylicBackdrop(this);
    }

    private void Build()
    {
        var header = new Grid { Margin = new Thickness(0, 0, 0, 18) };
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

        var heading = new StackPanel();
        _titleText = new TextBlock { Text = "设置", FontSize = 24, FontFamily = ThemeService.DisplayFont, FontWeight = FontWeights.SemiBold };
        _titleText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
        heading.Children.Add(_titleText);
        heading.Children.Add(new TextBlock { Text = "battery-tray  /  设备与提醒", FontSize = 11, Foreground = ThemeService.FaintTextBrush, Margin = new Thickness(0, 5, 0, 0) });
        Grid.SetColumn(heading, 1);
        header.Children.Add(heading);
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
        _pageHost = new ContentControl { Content = _settingsPage };
        _rootPanel.Children.Add(new ScrollViewer
        {
            Content = _pageHost,
            MaxHeight = Math.Max(220, SystemParameters.WorkArea.Height - 210),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            PanningMode = PanningMode.VerticalOnly,
            Focusable = false
        });

        var footer = new Grid { Margin = new Thickness(0, 20, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _aboutButton = new Button { Content = "关于", Height = 38, Padding = new Thickness(0, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };
        _aboutButton.SetResourceReference(Button.StyleProperty, "FluentSecondaryButtonStyle");
        _aboutButton.Click += (_, _) => { if (_showingAbout) ShowSettingsPage(); else ShowAboutPage(); };
        footer.Children.Add(_aboutButton);
        _cancelButton = new Button { Content = "取消", Height = 38, MinWidth = 72, Margin = new Thickness(0, 0, 10, 0) };
        _cancelButton.SetResourceReference(Button.StyleProperty, "FluentSecondaryButtonStyle");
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
        RefreshLayout();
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
        RefreshLayout();
    }

    /// <summary>
    /// 供界面自检宿主切到关于页（不经过按钮点击）。
    /// internal 接口仅向 VisualChecks 测试宿主开放。
    /// </summary>
    internal void ShowAboutPageForTest() => ShowAboutPage();

    /// <summary>供界面自检宿主切回设置页。</summary>
    internal void ShowSettingsPageForTest() => ShowSettingsPage();

    /// <summary>
    /// 页面切换后窗口会随内容高度收缩（SizeToContent=Height）。
    /// 立刻重排一次，避免底部残留上一页的画面。
    /// </summary>
    private void RefreshLayout()
    {
        UpdateLayout();
        InvalidateVisual();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            UpdateLayout();
            InvalidateVisual();
        });
    }

    /// <summary>主设置页：分组卡片。</summary>
    private UIElement BuildSettingsPage()
    {
        var page = new StackPanel();
        page.Children.Add(CreateGroupHeader("电量阈值与提醒"));
        ((FrameworkElement)page.Children[0]).Margin = new Thickness(0, 0, 0, 10);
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
        var divider = new Border { Width = 1, Background = ThemeService.SeparatorBrush, Margin = new Thickness(0, 20, 0, 20) };
        Grid.SetColumn(divider, 1);
        thresholds.Children.Add(divider);
        var critical = CreateSliderRow("严重低电量阈值", _criticalSlider, _criticalValue, "5%", "30%");
        Grid.SetColumn(critical, 2);
        thresholds.Children.Add(critical);
        _notifyToggle = CreateToggle(_settings.NotifyEnabled);
        page.Children.Add(WrapGroupInCard(thresholds,
            CreateToggleRow("启用低电量桌面通知", _notifyToggle),
            CreateNoteRow("同一电量只提醒一次，充电时自动暂停提醒。")));

        page.Children.Add(CreateGroupHeader("后台刷新间隔"));
        _intervalButtons.Clear();
        var intervals = new Grid { Margin = new Thickness(8) };
        foreach (int seconds in new[] { 10, 15, 30, 60, 120 })
        {
            int column = intervals.ColumnDefinitions.Count;
            intervals.ColumnDefinitions.Add(new ColumnDefinition());
            var button = new Button { Content = seconds < 60 ? $"{seconds} 秒" : $"{seconds / 60} 分", Tag = seconds, Margin = new Thickness(2, 0, 2, 0) };
            button.SetResourceReference(Button.StyleProperty, seconds == _interval ? "FluentSelectedSegmentStyle" : "FluentSegmentedButtonStyle");
            button.Click += (_, _) => { _interval = seconds; RefreshIntervalStyles(); };
            Grid.SetColumn(button, column);
            intervals.Children.Add(button);
            _intervalButtons.Add((button, seconds));
        }
        page.Children.Add(WrapGroupInCard(intervals));

        page.Children.Add(CreateGroupHeader("启用的设备来源"));
        _srcLogitech = CreateToggle(_settings.EnabledSources.Contains("logitech"));
        _srcMchose = CreateToggle(_settings.EnabledSources.Contains("mchose"));
        _srcAtk = CreateToggle(_settings.EnabledSources.Contains("atk"));
        page.Children.Add(WrapGroupInCard(
            CreateToggleRow("罗技（HID++）", _srcLogitech),
            CreateToggleRow("迈从 MCHOSE", _srcMchose),
            CreateToggleRow("ATK / VXE / VGN", _srcAtk)));

        page.Children.Add(CreateGroupHeader("启动"));
        _autostartToggle = CreateToggle(AutoStartService.IsEnabled());
        page.Children.Add(WrapGroupInCard(CreateToggleRow("开机自动启动", _autostartToggle)));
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
        identity.Children.Add(new TextBlock { Text = "battery-tray", FontSize = 28, FontFamily = ThemeService.DisplayFont, FontWeight = FontWeights.SemiBold, Foreground = ThemeService.PrimaryTextBrush });
        identity.Children.Add(new TextBlock { Text = "多品牌键鼠耳机电量托盘", FontSize = 12, Foreground = ThemeService.SecondaryTextBrush, Margin = new Thickness(0, 6, 0, 0) });
        identity.Children.Add(new TextBlock { Text = $"版本 {AppVersion()}", FontSize = 11, Foreground = ThemeService.TechBlueBrush, Margin = new Thickness(0, 9, 0, 0) });
        Grid.SetColumn(identity, 1);
        hero.Children.Add(identity);
        page.Children.Add(hero);
        page.Children.Add(CreateGroupHeader("项目信息"));
        var info = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
        info.Children.Add(CreateInfoRow("作者", AuthorName, null, false));
        info.Children.Add(CreateInfoRow("开源协议", LicenseName, null, false));
        info.Children.Add(CreateInfoRow("仓库地址", $"{RepoOwner}/{RepoName}", RepoUrl, true));
        page.Children.Add(WrapInCard(info));
        page.Children.Add(CreateGroupHeader("软件更新"));
        var update = new Grid { Margin = new Thickness(18, 16, 18, 16) };
        update.ColumnDefinitions.Add(new ColumnDefinition());
        update.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _updateStatusText = new TextBlock { Text = "检查最新版本与改进", FontSize = 12, Foreground = ThemeService.SecondaryTextBrush, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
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

    private static TextBlock CreateGroupHeader(string text)
    {
        // 使用共享图标按钮样式与配色；分组标题在 DeviceCardWidgets 里有同款，
        // 但设置页需要左对齐的纯标题（不带副标题与按钮），因此这里保持一致的字号与颜色。
        var header = new TextBlock
        {
            Text = text,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 14, 0, 10)
        };
        header.SetResourceReference(TextBlock.ForegroundProperty, "ThemeGroupHeader");
        return header;
    }

    private TextBlock CreateValueBadge()
    {
        var tb = new TextBlock
        {
            FontSize = 26,
            FontFamily = ThemeService.DisplayFont,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 6)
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
        var panel = new StackPanel { Margin = new Thickness(18, 16, 18, 12) };
        panel.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = ThemeService.SecondaryTextBrush });
        panel.Children.Add(value);
        panel.Children.Add(slider);
        var range = new Grid();
        range.ColumnDefinitions.Add(new ColumnDefinition());
        range.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        range.Children.Add(new TextBlock { Text = minText, FontSize = 10, Foreground = ThemeService.FaintTextBrush });
        var maximum = new TextBlock { Text = maxText, FontSize = 10, Foreground = ThemeService.FaintTextBrush };
        Grid.SetColumn(maximum, 1);
        range.Children.Add(maximum);
        panel.Children.Add(range);
        return panel;
    }

    /// <summary>开关行：左侧文字标签 + 右侧开关（同一行）。</summary>
    private static UIElement CreateToggleRow(string label, CheckBox toggle)
    {
        System.Windows.Automation.AutomationProperties.SetName(toggle, label);
        var grid = new Grid { Margin = new Thickness(18, 12, 18, 12), MinHeight = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var text = new TextBlock
        {
            Text = label,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
        Grid.SetColumn(text, 0);
        grid.Children.Add(text);

        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);

        return grid;
    }

    private static UIElement CreateNoteRow(string text)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(18, 0, 18, 16)
        };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextFaint");
        return tb;
    }

    /// <summary>
    /// 把同一分组的所有行装进一张卡片（整组共用一块背景）。
    ///
    /// 普通设置行通过留白分隔，阈值区使用细线区分两种提醒。
    /// </summary>
    private static Border WrapGroupInCard(params UIElement[] rows)
    {
        var panel = new StackPanel();
        foreach (var row in rows)
        {
            panel.Children.Add(row);
        }

        var border = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Child = panel,
            Margin = new Thickness(0)
        };
        border.SetResourceReference(Border.BackgroundProperty, "ThemeCardBackground");
        border.SetResourceReference(Border.BorderBrushProperty, "ThemeCardBorder");
        return border;
    }

    private void RefreshIntervalStyles()
    {
        foreach (var (button, sec) in _intervalButtons)
        {
            button.SetResourceReference(Button.StyleProperty,
                sec == _interval ? "FluentSelectedSegmentStyle" : "FluentSegmentedButtonStyle");
        }
    }

    // ───────────── 保存 ─────────────

    private void Save()
    {
        int low = (int)_lowSlider.Value;
        int critical = (int)_criticalSlider.Value;

        // 严重阈值必须低于普通阈值，否则提醒层级失去意义
        if (critical >= low)
        {
            MessageBox.Show(this,
                $"严重低电量阈值（{critical}%）必须小于低电量阈值（{low}%）。",
                "阈值设置有误",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Warning);
            return;
        }

        _settings.LowThreshold = low;
        _settings.CriticalThreshold = critical;
        _settings.NotifyEnabled = _notifyToggle.IsChecked == true;
        _settings.Interval = _interval;
        _settings.EnabledSources.Clear();
        if (_srcLogitech.IsChecked == true) _settings.EnabledSources.Add("logitech");
        if (_srcMchose.IsChecked == true) _settings.EnabledSources.Add("mchose");
        if (_srcAtk.IsChecked == true) _settings.EnabledSources.Add("atk");
        if (_settings.EnabledSources.Count == 0) _settings.EnabledSources.Add("logitech");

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
