using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>
/// USB 存储活动窗口：每秒刷新各 USB 物理盘的读写速率、IOPS、延迟与队列深度。
/// </summary>
public sealed class UsbStorageWindow : Window
{
    private const double WindowWidth = 560;
    private const double WindowHeight = 680;
    private const string RefreshGlyph = "\ue145";

    private readonly UsbStorageMonitor _monitor;
    private readonly Grid _root = new();
    private readonly Dictionary<string, DiskCardView> _cards = new(StringComparer.Ordinal);

    private ScrollViewer _scroll = null!;
    private TextBlock _statusText = null!;
    private TextBlock _updatedText = null!;
    private Border _statusDot = null!;
    private Border _errorBanner = null!;
    private TextBlock _errorText = null!;
    private Border _emptyCard = null!;
    private TextBlock _emptyTitle = null!;
    private TextBlock _emptyDetail = null!;
    private StackPanel _diskList = null!;
    private TextBlock _countText = null!;
    private TextBlock _totalReadText = null!;
    private TextBlock _totalWriteText = null!;
    private TextBlock _sectionCountText = null!;

    private UsbStorageSnapshot? _snapshot;

    public UsbStorageWindow() : this(null)
    {
    }

    internal UsbStorageWindow(Func<UsbStorageSnapshot>? read, TimeSpan? interval = null)
    {
        _monitor = new UsbStorageMonitor(read, interval);
        _monitor.Updated += OnSnapshot;

        Title = "battery-tray · USB 存储监控";
        FontFamily = ThemeService.BodyFont;
        FontSize = 13;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        WindowStyle = WindowStyle.SingleBorderWindow;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = false;
        Background = Brushes.Transparent;
        Width = Math.Min(WindowWidth, Math.Max(420, SystemParameters.WorkArea.Width - 32));
        Height = Math.Min(WindowHeight, Math.Max(420, SystemParameters.WorkArea.Height - 32));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        ThemeService.ConfigureWindowChrome(this);
        FluentStylesLoader.Load(Resources);
        ThemeService.ApplyThemeResources(Resources);

        _root.Margin = new Thickness(24, 18, 24, 20);
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());
        Content = ThemeService.CreateWindowSurface(_root);
        MemoryOptimizer.Track(this);

        BuildContent();

        SourceInitialized += (_, _) => ThemeService.ApplyBackdrop(this);
        ContentRendered += (_, _) => ThemeService.ApplyBackdrop(this);
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) _monitor.Start();
            else _monitor.Pause();
        };
        ThemeService.ThemeChanged += OnThemeChanged;
        Closed += (_, _) =>
        {
            ThemeService.ThemeChanged -= OnThemeChanged;
            _monitor.Updated -= OnSnapshot;
            _monitor.Dispose();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
        };
    }

    private void BuildContent()
    {
        _root.Children.Clear();
        _cards.Clear();

        var header = BuildHeader();
        _root.Children.Add(header);

        var page = new StackPanel();
        page.Children.Add(BuildSummary());

        _errorBanner = new Border
        {
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed
        };
        _errorBanner.SetResourceReference(Border.BackgroundProperty, "ThemeCardBackground");
        _errorBanner.SetResourceReference(Border.BorderBrushProperty, "ThemeCritical");
        _errorText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            LineHeight = 18
        };
        _errorText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeCritical");
        _errorBanner.Child = _errorText;
        page.Children.Add(_errorBanner);

        var section = DeviceCardWidgets.CreateGroupHeader("磁盘活动", "", false);
        section.Margin = new Thickness(0, 18, 0, 8);
        _sectionCountText = new TextBlock
        {
            Text = "0 块磁盘",
            FontSize = 10.5,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        _sectionCountText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextSecondary");
        Grid.SetColumn(_sectionCountText, 1);
        section.Children.Add(_sectionCountText);
        page.Children.Add(section);

        _diskList = new StackPanel();
        page.Children.Add(_diskList);

        _emptyCard = new Border
        {
            Padding = new Thickness(16, 18, 16, 18),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1)
        };
        _emptyCard.SetResourceReference(Border.BackgroundProperty, "ThemeCardBackground");
        _emptyCard.SetResourceReference(Border.BorderBrushProperty, "ThemeCardBorder");
        var emptyBody = new StackPanel();
        _emptyTitle = new TextBlock
        {
            Text = "正在扫描 USB 存储",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold
        };
        _emptyTitle.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
        emptyBody.Children.Add(_emptyTitle);
        _emptyDetail = new TextBlock
        {
            Text = "首次采样正在建立磁盘活动基线。",
            Margin = new Thickness(0, 6, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            LineHeight = 18
        };
        _emptyDetail.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextSecondary");
        emptyBody.Children.Add(_emptyDetail);
        _emptyCard.Child = emptyBody;
        page.Children.Add(_emptyCard);

        _scroll = new ScrollViewer
        {
            Content = page,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            PanningMode = PanningMode.VerticalOnly,
            Focusable = false
        };
        Grid.SetRow(_scroll, 1);
        _root.Children.Add(_scroll);

        if (_snapshot != null) ApplySnapshot(_snapshot);
        else UpdateEmptyState(null);
    }

    private Grid BuildHeader()
    {
        var header = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = new TextBlock
        {
            Text = "USB 存储监控",
            FontFamily = ThemeService.DisplayFont,
            FontSize = 22,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
        title.MouseLeftButtonDown += (_, e) =>
        {
            if (e.LeftButton == MouseButtonState.Pressed) DragMove();
            e.Handled = true;
        };
        header.Children.Add(title);

        var refresh = CreateIconButton(RefreshGlyph, "立即刷新");
        refresh.Click += (_, _) => _monitor.RequestRefresh();
        Grid.SetColumn(refresh, 1);
        header.Children.Add(refresh);

        var close = CreateIconButton(LucideIcons.X, "关闭");
        close.Margin = new Thickness(4, 0, 0, 0);
        close.Click += (_, _) => Close();
        Grid.SetColumn(close, 2);
        header.Children.Add(close);
        return header;
    }

    private Border BuildSummary()
    {
        var card = new Border
        {
            Padding = new Thickness(14, 12, 14, 13),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(Border.BackgroundProperty, "ThemeCardBackground");
        card.SetResourceReference(Border.BorderBrushProperty, "ThemeCardBorder");

        var body = new StackPanel();
        var statusRow = new Grid();
        statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        statusRow.ColumnDefinitions.Add(new ColumnDefinition());
        statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _statusDot = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _statusDot.SetResourceReference(Border.BackgroundProperty, "ThemeAccent");
        statusRow.Children.Add(_statusDot);

        _statusText = new TextBlock
        {
            Text = "正在启动监控",
            FontSize = 11.5,
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        };
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
        Grid.SetColumn(_statusText, 1);
        statusRow.Children.Add(_statusText);

        _updatedText = new TextBlock
        {
            Text = "等待首次采样",
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center
        };
        _updatedText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextFaint");
        Grid.SetColumn(_updatedText, 2);
        statusRow.Children.Add(_updatedText);
        body.Children.Add(statusRow);

        var metrics = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        metrics.ColumnDefinitions.Add(new ColumnDefinition());
        metrics.ColumnDefinitions.Add(new ColumnDefinition());
        metrics.ColumnDefinitions.Add(new ColumnDefinition());

        var count = CreateSummaryMetric("已连接磁盘", "0", out _countText);
        metrics.Children.Add(count);
        var read = CreateSummaryMetric("总读取", "0 B/s", out _totalReadText);
        Grid.SetColumn(read, 1);
        metrics.Children.Add(read);
        var write = CreateSummaryMetric("总写入", "0 B/s", out _totalWriteText);
        Grid.SetColumn(write, 2);
        metrics.Children.Add(write);
        body.Children.Add(metrics);

        card.Child = body;
        return card;
    }

    private static StackPanel CreateSummaryMetric(string caption, string initial,
                                                  out TextBlock valueText)
    {
        var panel = new StackPanel();
        valueText = new TextBlock
        {
            Text = initial,
            FontFamily = ThemeService.DisplayFont,
            FontSize = 17,
            FontWeight = FontWeights.SemiBold
        };
        valueText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
        panel.Children.Add(valueText);
        var label = new TextBlock
        {
            Text = caption,
            Margin = new Thickness(0, 2, 0, 0),
            FontSize = 10.5
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextSecondary");
        panel.Children.Add(label);
        return panel;
    }

    private static Button CreateIconButton(string glyph, string tooltip) => new()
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

    private void OnSnapshot(UsbStorageSnapshot snapshot)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => OnSnapshot(snapshot)));
            return;
        }
        ApplySnapshot(snapshot);
    }

    private void ApplySnapshot(UsbStorageSnapshot snapshot)
    {
        _snapshot = snapshot;
        IReadOnlyList<UsbDiskReading> disks = snapshot.Disks ?? Array.Empty<UsbDiskReading>();

        bool hasError = !string.IsNullOrWhiteSpace(snapshot.Error);
        _errorBanner.Visibility = hasError ? Visibility.Visible : Visibility.Collapsed;
        if (hasError) _errorText.Text = snapshot.Error;

        _updatedText.Text = $"最近更新 {snapshot.SampledAt:HH:mm:ss}";
        _countText.Text = $"{disks.Count} 块磁盘";
        _sectionCountText.Text = _countText.Text;

        double totalRead = disks.Where(d => d.HasRates).Sum(d => d.ReadBytesPerSecond);
        double totalWrite = disks.Where(d => d.HasRates).Sum(d => d.WriteBytesPerSecond);
        bool anyRates = disks.Any(d => d.HasRates);
        _totalReadText.Text = anyRates ? FormatRate(totalRead) : "--";
        _totalWriteText.Text = anyRates ? FormatRate(totalWrite) : "--";

        if (hasError)
        {
            _statusText.Text = "采样异常";
            _statusDot.SetResourceReference(Border.BackgroundProperty, "ThemeCritical");
        }
        else if (disks.Count == 0)
        {
            _statusText.Text = "等待 USB 存储接入";
            _statusDot.SetResourceReference(Border.BackgroundProperty, "ThemeTextFaint");
        }
        else if (!anyRates)
        {
            _statusText.Text = "正在建立速率基线";
            _statusDot.SetResourceReference(Border.BackgroundProperty, "ThemeAccent");
        }
        else
        {
            _statusText.Text = "实时监控中";
            _statusDot.SetResourceReference(Border.BackgroundProperty, "ThemeAccent");
        }

        var liveKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reading in disks)
            liveKeys.Add(GetDiskKey(reading.Disk));
        foreach (string stale in _cards.Keys.Where(key => !liveKeys.Contains(key)).ToArray())
        {
            _diskList.Children.Remove(_cards[stale].Root);
            _cards.Remove(stale);
        }

        for (int index = 0; index < disks.Count; index++)
        {
            var reading = disks[index];
            string key = GetDiskKey(reading.Disk);
            if (!_cards.TryGetValue(key, out var view))
            {
                view = new DiskCardView(key);
                _cards.Add(key, view);
            }
            view.Update(reading);
            if (index >= _diskList.Children.Count ||
                !ReferenceEquals(_diskList.Children[index], view.Root))
            {
                _diskList.Children.Remove(view.Root);
                _diskList.Children.Insert(Math.Min(index, _diskList.Children.Count), view.Root);
            }
        }

        UpdateEmptyState(snapshot);
    }

    private void UpdateEmptyState(UsbStorageSnapshot? snapshot)
    {
        int count = snapshot?.Disks?.Count ?? 0;
        _emptyCard.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (count != 0) return;

        if (snapshot == null)
        {
            _emptyTitle.Text = "正在扫描 USB 存储";
            _emptyDetail.Text = "首次采样正在建立磁盘活动基线。";
        }
        else if (!string.IsNullOrWhiteSpace(snapshot.Error))
        {
            _emptyTitle.Text = "暂时无法读取 USB 存储";
            _emptyDetail.Text = "采样错误显示在上方，可点击标题栏的刷新按钮重试。";
        }
        else
        {
            _emptyTitle.Text = "未检测到 USB 存储设备";
            _emptyDetail.Text = "连接 U 盘、移动硬盘等 USB 存储后，这里会自动显示读写活动。";
        }
    }

    private static string GetDiskKey(UsbDiskInfo disk) =>
        $"{(string.IsNullOrWhiteSpace(disk.Key) ? "usb-disk" : disk.Key)}|{disk.DeviceNumber}";

    private static string FormatRate(double bytesPerSecond)
    {
        double value = double.IsFinite(bytesPerSecond) ? Math.Max(0, bytesPerSecond) : 0;
        string[] units = ["B/s", "KB/s", "MB/s", "GB/s"];
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        string format = unit == 0 || value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00";
        return $"{value.ToString(format, System.Globalization.CultureInfo.InvariantCulture)} {units[unit]}";
    }

    private static string FormatIops(double value)
    {
        if (!double.IsFinite(value) || value <= 0) return "0";
        return value >= 1000
            ? $"{value / 1000:0.0}k"
            : value >= 10 ? $"{value:0}" : $"{value:0.0}";
    }

    private static string FormatLatency(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds <= 0) return "0 ms";
        if (milliseconds < 0.1) return "<0.1 ms";
        return milliseconds >= 100 ? $"{milliseconds:0} ms" : $"{milliseconds:0.0} ms";
    }

    private static string FormatQueueDepth(double value) =>
        !double.IsFinite(value) || value <= 0 ? "0" : $"{value:0.0}";

    private static double ActivityPercent(double bytesPerSecond)
    {
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond <= 0) return 0;
        double megabytes = bytesPerSecond / (1024 * 1024);
        return Math.Clamp(Math.Log10(1 + megabytes) / Math.Log10(1025) * 100, 0, 100);
    }

    private void OnThemeChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnThemeChanged));
            return;
        }
        ThemeService.ApplyThemeResources(Resources);
        BuildContent();
        ThemeService.ApplyBackdrop(this);
    }

    private sealed class DiskCardView
    {
        private readonly TextBlock _name;
        private readonly TextBlock _badgeText;
        private readonly Border _badge;
        private readonly TextBlock _meta;
        private readonly TextBlock _state;
        private readonly TextBlock _error;
        private readonly TextBlock _readRate;
        private readonly TextBlock _writeRate;
        private readonly TextBlock _readIops;
        private readonly TextBlock _writeIops;
        private readonly TextBlock _readLatency;
        private readonly TextBlock _writeLatency;
        private readonly TextBlock _queueDepth;
        private readonly DeviceCardWidgets.BatteryBar _readBar;
        private readonly DeviceCardWidgets.BatteryBar _writeBar;

        internal Border Root { get; }

        internal DiskCardView(string key)
        {
            var body = new StackPanel();
            var heading = new Grid();
            heading.ColumnDefinitions.Add(new ColumnDefinition());
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _name = new TextBlock
            {
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _name.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
            heading.Children.Add(_name);

            _badgeText = new TextBlock
            {
                FontSize = 10,
                FontWeight = FontWeights.SemiBold
            };
            _badgeText.SetResourceReference(TextBlock.ForegroundProperty, "ThemeAccent");
            _badge = new Border
            {
                Child = _badgeText,
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(10, 0, 0, 0),
                CornerRadius = new CornerRadius(8),
                VerticalAlignment = VerticalAlignment.Center
            };
            _badge.SetResourceReference(Border.BackgroundProperty, "ThemeAccentTint");
            Grid.SetColumn(_badge, 1);
            heading.Children.Add(_badge);
            body.Children.Add(heading);

            _meta = new TextBlock
            {
                Margin = new Thickness(0, 4, 0, 0),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _meta.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextFaint");
            body.Children.Add(_meta);

            _state = new TextBlock
            {
                Margin = new Thickness(0, 3, 0, 0),
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _state.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextSecondary");
            body.Children.Add(_state);

            var rates = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            rates.ColumnDefinitions.Add(new ColumnDefinition());
            rates.ColumnDefinitions.Add(new ColumnDefinition());

            var read = CreateRateColumn("读取", out _readRate, out _readBar,
                ThemeService.TechBlueBrush, new Thickness(0, 0, 12, 0));
            rates.Children.Add(read);
            var write = CreateRateColumn("写入", out _writeRate, out _writeBar,
                ThemeService.PrimaryTextBrush, new Thickness(12, 0, 0, 0));
            Grid.SetColumn(write, 1);
            rates.Children.Add(write);
            body.Children.Add(rates);

            var details = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            for (int i = 0; i < 5; i++)
                details.ColumnDefinitions.Add(new ColumnDefinition());
            details.Children.Add(CreateDetailMetric("读取 IOPS", out _readIops, 0));
            details.Children.Add(CreateDetailMetric("写入 IOPS", out _writeIops, 1));
            details.Children.Add(CreateDetailMetric("读取延迟", out _readLatency, 2));
            details.Children.Add(CreateDetailMetric("写入延迟", out _writeLatency, 3));
            details.Children.Add(CreateDetailMetric("队列深度", out _queueDepth, 4));
            body.Children.Add(details);

            _error = new TextBlock
            {
                Margin = new Thickness(0, 10, 0, 0),
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 17,
                Visibility = Visibility.Collapsed
            };
            _error.SetResourceReference(TextBlock.ForegroundProperty, "ThemeCritical");
            body.Children.Add(_error);

            Root = new Border
            {
                Child = body,
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(14, 13, 14, 13),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Tag = key
            };
            Root.SetResourceReference(Border.BackgroundProperty, "ThemeCardBackground");
            Root.SetResourceReference(Border.BorderBrushProperty, "ThemeCardBorder");
        }

        internal void Update(UsbDiskReading reading)
        {
            var disk = reading.Disk;
            string name = string.IsNullOrWhiteSpace(disk.Name)
                ? $"USB 存储 {disk.DeviceNumber}"
                : disk.Name;
            _name.Text = name;
            _name.ToolTip = name;
            _badgeText.Text = disk.RemovableMedia ? "可移动介质" : "USB 磁盘";

            string meta = $"PhysicalDrive {disk.DeviceNumber}";
            if (!string.IsNullOrWhiteSpace(disk.SerialNumber))
                meta += $" · SN {disk.SerialNumber}";
            if (!string.IsNullOrWhiteSpace(disk.Revision))
                meta += $" · 固件 {disk.Revision}";
            _meta.Text = meta;
            _meta.ToolTip = meta;

            bool hasError = !string.IsNullOrWhiteSpace(reading.Error);
            _state.Text = hasError
                ? "采样异常"
                : reading.HasRates
                    ? $"采样时间 {reading.SampledAt:HH:mm:ss}"
                    : "正在建立首轮速率基线…";
            _state.SetResourceReference(TextBlock.ForegroundProperty,
                hasError ? "ThemeCritical" : "ThemeTextSecondary");
            Root.SetResourceReference(Border.BorderBrushProperty,
                hasError ? "ThemeCritical" : "ThemeCardBorder");

            _error.Visibility = hasError ? Visibility.Visible : Visibility.Collapsed;
            if (hasError) _error.Text = reading.Error;

            _readRate.Text = reading.HasRates ? FormatRate(reading.ReadBytesPerSecond) : "--";
            _writeRate.Text = reading.HasRates ? FormatRate(reading.WriteBytesPerSecond) : "--";
            _readIops.Text = reading.HasRates ? FormatIops(reading.ReadIops) : "--";
            _writeIops.Text = reading.HasRates ? FormatIops(reading.WriteIops) : "--";
            _readLatency.Text = reading.HasRates ? FormatLatency(reading.ReadLatencyMs) : "--";
            _writeLatency.Text = reading.HasRates ? FormatLatency(reading.WriteLatencyMs) : "--";
            _queueDepth.Text = reading.HasRates ? FormatQueueDepth(reading.QueueDepth) : "--";

            _readBar.SetPercent(reading.HasRates ? ActivityPercent(reading.ReadBytesPerSecond) : 0);
            _writeBar.SetPercent(reading.HasRates ? ActivityPercent(reading.WriteBytesPerSecond) : 0);
        }

        private static StackPanel CreateRateColumn(string caption, out TextBlock value,
                                                  out DeviceCardWidgets.BatteryBar bar,
                                                  Brush accent, Thickness margin)
        {
            var panel = new StackPanel { Margin = margin };
            var label = new TextBlock { Text = caption, FontSize = 10.5 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextSecondary");
            panel.Children.Add(label);

            value = new TextBlock
            {
                Text = "--",
                Margin = new Thickness(0, 2, 0, 0),
                FontFamily = ThemeService.DisplayFont,
                FontSize = 19,
                FontWeight = FontWeights.SemiBold
            };
            value.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
            panel.Children.Add(value);

            bar = new DeviceCardWidgets.BatteryBar(0, accent)
            {
                Margin = new Thickness(0, 7, 0, 0)
            };
            panel.Children.Add(bar);
            return panel;
        }

        private static StackPanel CreateDetailMetric(string caption, out TextBlock value,
                                                     int column)
        {
            var panel = new StackPanel();
            value = new TextBlock
            {
                Text = "--",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium
            };
            value.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextPrimary");
            panel.Children.Add(value);
            var label = new TextBlock
            {
                Text = caption,
                Margin = new Thickness(0, 2, 0, 0),
                FontSize = 9.5
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "ThemeTextFaint");
            panel.Children.Add(label);
            Grid.SetColumn(panel, column);
            return panel;
        }
    }
}
