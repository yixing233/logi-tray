using System.Windows.Interop;
using System.Windows.Threading;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>由主任务栏的子 HWND 承载的设备胶囊。</summary>
internal sealed class TaskbarCapsule : System.Windows.Controls.UserControl, IDisposable
{
    private HwndSource? _source;
    private IntPtr Handle => _source is { IsDisposed: false } ? _source.Handle : IntPtr.Zero;
    private bool _disposed;
    private readonly BatterySettings _settings;
    private readonly Action<DeviceReading, double, double> _openDetails;
    private readonly Action _openSettings;
    private readonly Action _hideCapsules;
    internal Func<Point, bool>? IsDeviceCardAt { get; init; }
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, FlowDirection = System.Windows.FlowDirection.LeftToRight,
        Background = Brushes.Transparent };
    private readonly ScrollViewer _viewport;
    private readonly Grid _host = new();
    private readonly DispatcherTimer _outsideClickTimer;
    private bool _expanded;
    private bool _wasPrimaryDown;
    private readonly DispatcherTimer _positionTimer;
    private TaskbarInterop.TaskbarEvents? _taskbarEvents;
    private bool _checkQueued;
    private long _lastValidAreaAt;
    private UnmanagedMethods.RECT _lastValidArea;
    private IReadOnlyList<DeviceReading> _readings = Array.Empty<DeviceReading>();
    private IReadOnlyList<DeviceReading>? _deferredReadings;
    private Point _pressedAt;
    private Vector _dragAnchorOffset;
    private bool _pressed;
    private bool _dragging;
    private bool _dragged;
    internal const double CapsuleWidth = 88;
    internal const double CapsulePitch = 94;
    internal const double StackPitch = 12;
    private const double RowHeight = 36;
    private sealed record MovingCapsule(Button Button, TranslateTransform Translation, double FoldedOffset,
        SolidColorBrush Background, Color FoldedColor);
    private readonly List<MovingCapsule> _moving = new();
    private bool IsAnimating => _moving.Count != 0;
    private double? _foldedOrigin;
    private Color _expandedColor;
    private double _progress;
    private TimeSpan? _previousFrame;
    private bool _themeChanged;
    private bool _animatePreview;
    private Point? _hoverOrigin;

    internal TaskbarCapsule(BatterySettings settings, Action<DeviceReading, double, double> openDetails,
        Action openSettings, Action hideCapsules)
    {
        _settings = settings;
        _openDetails = openDetails;
        _openSettings = openSettings;
        _hideCapsules = hideCapsules;
        Focusable = false;
        UseLayoutRounding = false;
        SnapsToDevicePixels = false;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        var viewport = new ScrollViewer { Content = _row, MaxWidth = Math.Max(36, SystemParameters.PrimaryScreenWidth - 16),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden };
        viewport.PreviewMouseWheel += (_, e) =>
        {
            if (IsAnimating || viewport.ScrollableWidth <= 0) return;
            viewport.ScrollToHorizontalOffset(viewport.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
        _viewport = viewport;
        _host.Children.Add(viewport);
        Content = _host;
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            _pressedAt = e.GetPosition(this);
            _dragged = false;
            if (IsAnimating)
            {
                // 移动中的按下只切换方向，避免松手时误打开滑到指针下方的设备。
                e.Handled = true;
                TransitionLayout(VisibleCapsuleBounds().Contains(_pressedAt));
                return;
            }
            _pressed = true;
            _dragAnchorOffset = VisibleCapsuleBounds().TopRight - _pressedAt;
        };
        PreviewMouseLeftButtonUp += (_, _) => EndDrag();
        LostMouseCapture += (_, e) =>
        {
            if (e.OriginalSource == this) EndDrag();
        };
        PreviewMouseMove += DragCapsules;
        ThemeService.ThemeChanged += Rebuild;
        _positionTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _positionTimer.Tick += (_, _) => PlaceNearTaskbar();
        _outsideClickTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
        _outsideClickTimer.Tick += OutsideClickTick;
        IsVisibleChanged += (_, _) => UpdateOutsideClickMonitor();
        var menu = new ContextMenu();
        var settingsItem = new MenuItem { Header = "设置" };
        settingsItem.Click += (_, _) => _openSettings();
        menu.Items.Add(settingsItem);
        var hideItem = new MenuItem { Header = "隐藏电量胶囊" };
        hideItem.Click += (_, _) => _hideCapsules();
        menu.Items.Add(hideItem);
        var collapseItem = new MenuItem { Header = "收起堆叠", IsEnabled = false };
        collapseItem.Click += (_, _) => CollapseExpanded();
        menu.Items.Add(collapseItem);
        menu.Opened += (_, _) => collapseItem.IsEnabled = _expanded;
        ContextMenu = menu;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _expanded)
            {
                e.Handled = true;
                CollapseExpanded();
            }
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _taskbarEvents?.Dispose();
        _taskbarEvents = null;
        _positionTimer.Stop();
        _outsideClickTimer.Stop();
        CompositionTarget.Rendering -= OnAnimationFrame;
        _moving.Clear();
        ThemeService.ThemeChanged -= Rebuild;
        Detach();
    }

    internal void UpdateReadings(IReadOnlyList<DeviceReading> readings)
    {
        // 后台读取可能恰好在动画中完成。此时替换视觉树会移除仍在运动的卡片。
        if (IsAnimating)
        {
            _deferredReadings = readings;
            return;
        }
        _taskbarEvents ??= new TaskbarInterop.TaskbarEvents(QueueTaskbarCheck);
        _readings = readings;
        Rebuild();
        _positionTimer.Start();
        PlaceNearTaskbar();
    }

    private void QueueTaskbarCheck()
    {
        if (_checkQueued || _taskbarEvents == null) return;
        _checkQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            _checkQueued = false;
            if (_disposed || _readings.Count == 0) return;
            // 拖动前台窗口时会连续收到尺寸事件，只有恢复显示时才需要重新测量通知区。
            if (Handle == IntPtr.Zero) PlaceNearTaskbar();
            else if (TaskbarInterop.IsFullscreenOnWindowMonitor(Handle)) HideForFullscreen();
        }));
    }

    internal void PrepareForRender(IReadOnlyList<DeviceReading> readings, bool animate = false)
    {
        _animatePreview = animate;
        _readings = readings;
        Rebuild();
    }

    private void Rebuild()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(Rebuild); return; }
        var viewport = _viewport;
        if (IsAnimating) { _themeChanged = true; return; }
        _row.Children.Clear();
        if (_readings.Count == 0)
        {
            _expanded = false;
            _outsideClickTimer.Stop();
            Detach();
            return;
        }
        var ordered = OrderByPriority(_readings, _settings.PinnedDeviceKeys);
        UpdateViewportOffset();
        if (_expanded)
        {
            foreach (var reading in ordered)
            {
                var capsule = CreateCapsule(reading);
                _row.Children.Add(capsule);
            }
        }
        else
        {
            double stackWidth = CalculateStackWidth(ordered.Count);
            var layers = new Grid { FlowDirection = System.Windows.FlowDirection.LeftToRight,
                Width = stackWidth, Height = RowHeight, ClipToBounds = true };
            layers.Background = Brushes.Transparent;
            layers.Cursor = Cursors.Hand;
            layers.Focusable = true;
            System.Windows.Automation.AutomationProperties.SetName(layers, $"展开设备堆叠，共 {ordered.Count} 台设备");
            layers.ToolTip = ordered.Count == 1
                ? $"单击查看详情\n{ordered[0].SummaryLine}"
                : $"单击展开设备\n{ordered[0].SummaryLine}";
            var stackCanvas = new Canvas { Width = stackWidth, Height = RowHeight, ClipToBounds = true };
            layers.Children.Add(stackCanvas);
            for (int index = ordered.Count - 1; index > 0; index--)
            {
                var rear = CreateStackLayer(index);
                Canvas.SetLeft(rear, CalculateStackCapsuleX(index));
                Canvas.SetTop(rear, 2);
                stackCanvas.Children.Add(rear);
            }
            var front = CreateCapsule(ordered[0]);
            front.Margin = new Thickness(0);
            // 折叠时由整个堆叠处理点击，避免前层按钮捕获鼠标后随展开被移除。
            front.IsHitTestVisible = false;
            Canvas.SetLeft(front, CalculateStackCapsuleX(0));
            Canvas.SetTop(front, 2);
            System.Windows.Controls.Panel.SetZIndex(front, ordered.Count);
            stackCanvas.Children.Add(front);
            layers.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (_dragged) return;
                e.Handled = true;
                if (ShouldOpenCollapsedDetails(ordered.Count))
                {
                    var anchor = PresentationSource.FromVisual(front) == null
                        ? new Point()
                        : front.PointToScreen(new Point(front.ActualWidth / 2, front.ActualHeight / 2));
                    _openDetails(ordered[0], anchor.X, anchor.Y);
                }
                else
                {
                    ToggleExpanded();
                }
            };
            layers.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is Key.Space or Key.Enter) { e.Handled = true; ToggleExpanded(); }
            };
            _row.Children.Add(layers);
        }
        if (!_expanded) viewport.ScrollToHome();
    }

    internal static List<DeviceReading> OrderByPriority(IReadOnlyList<DeviceReading> readings,
        IReadOnlyList<string>? pinnedKeys = null)
    {
        var pinOrder = new Dictionary<string, int>(StringComparer.Ordinal);
        if (pinnedKeys != null)
            for (int i = 0; i < pinnedKeys.Count; i++)
                pinOrder.TryAdd(pinnedKeys[i], i);
        return readings
            .OrderBy(r => pinOrder.TryGetValue(r.Key, out int pin) ? pin : int.MaxValue)
            .ThenBy(r => r.DisplayPercent >= 0 ? r.DisplayPercent : int.MaxValue)
            .ThenBy(r => r.Name, StringComparer.CurrentCulture).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
    }

    internal static double CalculateStackCapsuleX(int index) => 3 + Math.Max(0, index) * StackPitch;

    internal static double CalculateStackWidth(int count) => count <= 0 ? 0 : CapsulePitch + (count - 1) * StackPitch;

    internal static bool ShouldOpenCollapsedDetails(int count) => count <= 1;

    internal static double EaseTransitionProgress(double progress)
    {
        progress = double.IsFinite(progress) ? Math.Clamp(progress, 0, 1) : 1;
        return progress * progress * (3 - 2 * progress);
    }

    internal static double FoldedOffset(int index, double origin) => origin - index * (CapsulePitch - StackPitch);

    private void ToggleExpanded()
    {
        TransitionLayout(expanded: true);
    }

    internal void CollapseForTest() => CollapseExpanded();

    private void CollapseExpanded()
    {
        if (!_expanded) return;
        TransitionLayout(expanded: false);
    }

    internal void TransitionLayout(bool expanded)
    {
        if (_expanded == expanded) return;
        _expanded = expanded;
        UpdateOutsideClickMonitor();
        // 反向只改变目的地，保留同一组按钮、位置和已经走过的进度。
        if (IsAnimating) return;

        bool animate = _readings.Count > 1 && IsVisible &&
            (_animatePreview || (_positionTimer.IsEnabled && SystemParameters.ClientAreaAnimation));
        if (!animate)
        {
            Rebuild();
            if (_positionTimer.IsEnabled) PlaceNearTaskbar();
            return;
        }
        if (expanded) Rebuild();
        // 折叠与展开共用同一窗口，动画只移动窗口内的按钮。
        double scale = _row.LayoutTransform.Value.M11;
        double origin = _foldedOrigin ?? _row.Children.Count * CapsulePitch - CalculateStackWidth(_row.Children.Count);
        origin += _viewport.HorizontalOffset / scale;
        _expandedColor = ((SolidColorBrush)ThemeService.SolidSurfaceBrush).Color;
        for (int i = 0; i < _row.Children.Count; i++)
        {
            var button = (Button)_row.Children[i];
            var translation = button.RenderTransform as TranslateTransform ?? new TranslateTransform();
            var color = i == 0 ? _expandedColor : StackLayerBrush(i).Color;
            var brush = new SolidColorBrush(color);
            button.Background = brush;
            button.RenderTransform = translation;
            button.IsHitTestVisible = false;
            System.Windows.Controls.Panel.SetZIndex(button, _row.Children.Count - i);
            _moving.Add(new MovingCapsule(button, translation, FoldedOffset(i, origin), brush, color));
        }
        _progress = expanded ? 0 : 1;
        _previousFrame = null;
        ApplyMotion();
        CompositionTarget.Rendering += OnAnimationFrame;
    }

    private void OnAnimationFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        var previous = _previousFrame;
        _previousFrame = now;
        if (previous.HasValue && now > previous.Value) AdvanceMotion(now - previous.Value);
    }

    internal void AdvanceMotion(TimeSpan elapsed)
    {
        if (!IsAnimating) return;
        _progress = Math.Clamp(_progress + elapsed.TotalMilliseconds / (_expanded ? 240.0 : -200.0), 0, 1);
        ApplyMotion();
        if (_progress == (_expanded ? 1 : 0)) FinishLayoutTransition();
    }

    private void FinishLayoutTransition(bool reposition = true)
    {
        CompositionTarget.Rendering -= OnAnimationFrame;
        // 终帧已经是展开静态样式，保留变换、画刷和层级，只恢复输入。
        if (_expanded)
        {
            _hoverOrigin = Mouse.GetPosition(this);
            foreach (var item in _moving) item.Button.IsHitTestVisible = true;
        }
        _moving.Clear();
        bool rebuild = !_expanded || _themeChanged || _deferredReadings != null;
        _themeChanged = false;
        if (_deferredReadings is { } pending)
        {
            _deferredReadings = null;
            _readings = pending;
        }
        if (rebuild)
        {
            Rebuild();
            if (reposition && _positionTimer.IsEnabled) PlaceNearTaskbar();
        }
        UpdateOutsideClickMonitor();
    }

    private void UpdateOutsideClickMonitor()
    {
        if (!_expanded || !IsVisible || !_positionTimer.IsEnabled)
        {
            _outsideClickTimer.Stop();
            return;
        }

        if (_outsideClickTimer.IsEnabled) return;
        _wasPrimaryDown = (UnmanagedMethods.GetAsyncKeyState(UnmanagedMethods.VK_LBUTTON) & 0x8000) != 0;
        _outsideClickTimer.Start();
    }

    private void OutsideClickTick(object? sender, EventArgs e)
    {
        if (!_expanded || !IsVisible)
        {
            _outsideClickTimer.Stop();
            return;
        }

        short state = UnmanagedMethods.GetAsyncKeyState(UnmanagedMethods.VK_LBUTTON);
        bool isDown = (state & 0x8000) != 0;
        bool pressedSinceLast = (state & 0x0001) != 0;
        bool justPressed = (isDown && !_wasPrimaryDown) || pressedSinceLast;
        _wasPrimaryDown = isDown;
        if (!justPressed || !UnmanagedMethods.GetCursorPos(out var point)) return;

        HandleOutsidePress(new Point(point.X, point.Y));
    }

    internal void HandleOutsidePress(Point screenPoint)
    {
        if (!_expanded || !IsVisible) return;
        if (ShouldCollapseForOutsideClick(VisibleCapsuleBounds(), PointFromScreen(screenPoint),
            IsDeviceCardAt?.Invoke(screenPoint) == true)) CollapseExpanded();
    }

    internal static bool ShouldCollapseForOutsideClick(Rect capsuleBounds, Point localPoint, bool insideCard) =>
        !insideCard && !capsuleBounds.Contains(localPoint);

    internal bool IsDeviceCapsuleAt(Point screenPoint)
    {
        if (!IsVisible || !_expanded || IsAnimating) return false;
        var local = PointFromScreen(screenPoint);
        return VisibleCapsuleBounds().Contains(local) && _row.Children.OfType<Button>().Any(button =>
            button.IsHitTestVisible && button.TransformToAncestor(this)
                .TransformBounds(new Rect(button.RenderSize)).Contains(local));
    }

    internal Rect VisibleCapsuleBounds()
    {
        var window = new Rect(0, 0, ActualWidth, ActualHeight);
        if (!IsAnimating)
            return Rect.Intersect(window, new Rect(_viewport.Margin.Left, 0, _viewport.ActualWidth, ActualHeight));
        var bounds = Rect.Empty;
        foreach (var item in _moving)
            bounds.Union(item.Button.TransformToAncestor(this).TransformBounds(new Rect(item.Button.RenderSize)));
        bounds.Inflate(3, 2);
        return Rect.Intersect(window, bounds);
    }

    internal bool IsFullscreenOnMonitor =>
        Handle != IntPtr.Zero && TaskbarInterop.IsFullscreenOnWindowMonitor(Handle);

    private void ApplyMotion()
    {
        double eased = EaseTransitionProgress(_progress);
        // 后层先露出完整轮廓，再随可见宽度显出图标与电量；前层一直清晰。
        double pitch = StackPitch + (CapsulePitch - StackPitch) * eased;
        double reveal = EaseTransitionProgress((pitch - 68) / 18);
        for (int i = 0; i < _moving.Count; i++)
        {
            var item = _moving[i];
            // 接近静止时归零，避免极小的分数位移让图标和边框在结束时再次抗锯齿采样。
            double offset = item.FoldedOffset * (1 - eased);
            item.Translation.X = Math.Abs(offset) < 1.0 / 16 ? 0 : offset;
            if (i == 0) continue;
            ((UIElement)item.Button.Content).Opacity = reveal;
            item.Background.Color = item.FoldedColor + (_expandedColor - item.FoldedColor) * (float)eased;
        }
    }

    private static SolidColorBrush StackLayerBrush(int depth) =>
        (SolidColorBrush)(depth == 1 ? ThemeService.TrackBackgroundBrush : ThemeService.BorderBrush);

    private static Border CreateStackLayer(int depth)
    {
        // 完整绘制后层，让前层的圆弧自然遮挡，矩形裁切会在上下边缘留下缺口。
        return new Border { Width = CapsuleWidth, Height = 32, CornerRadius = new CornerRadius(16),
            Background = StackLayerBrush(depth),
            BorderBrush = ThemeService.CapsuleBorderBrush,
            BorderThickness = new Thickness(0.8), UseLayoutRounding = false, SnapsToDevicePixels = false,
            IsHitTestVisible = false };
    }

    private Button CreateCapsule(DeviceReading reading)
    {
        var content = CreateCapsuleContent(reading);
        string tooltip = reading.SummaryLine;
        var button = CreateButton(content, tooltip, clicked =>
        {
            var anchor = clicked.PointToScreen(new Point(clicked.ActualWidth / 2, clicked.ActualHeight / 2));
            _openDetails(reading, anchor.X, anchor.Y);
        });
        button.Width = CapsuleWidth;
        button.Tag = DeviceCardWindow.GetDeviceKey(reading);
        System.Windows.Automation.AutomationProperties.SetName(button, tooltip);
        return button;
    }

    internal static StackPanel CreateCapsulePreview(DeviceReading reading) => CreateCapsuleContent(reading);

    private static StackPanel CreateCapsuleContent(DeviceReading reading)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = System.Windows.FlowDirection.LeftToRight,
            VerticalAlignment = VerticalAlignment.Center };
        content.Children.Add(DeviceTypeIcon.Create(reading.Kind, !reading.IsOnline ? ThemeService.FaintTextBrush
            : reading.IsCharging ? ThemeService.TechBlueBrush : ThemeService.SecondaryTextBrush));
        content.Children.Add(new TextBlock { Text = reading.DisplayPercent >= 0 ? $"{reading.DisplayPercent}%" : "--",
            // Display 栅格化在 100% DPI 下保留 3、0 的底部弧线，14 DIP 也比小号文字更清晰。
            FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = ThemeService.GetBatteryBrush(reading.Percent, reading.IsCharging),
            Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return content;
    }

    private Button CreateButton(UIElement content, string tooltip, Action<Button>? action = null)
    {
        var button = new Button { Content = content, Height = 32, Background = ThemeService.SolidSurfaceBrush,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(3, 2, 3, 2), ToolTip = tooltip, Cursor = Cursors.Hand, Focusable = false,
            FlowDirection = System.Windows.FlowDirection.LeftToRight, UseLayoutRounding = false, SnapsToDevicePixels = false };
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "CapsuleSurface";
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, ThemeService.CapsuleBorderBrush);
        border.SetValue(Border.BorderThicknessProperty, new Thickness(0.8));
        border.SetValue(Border.PaddingProperty, new Thickness(12, 0, 12, 0));
        border.SetValue(FrameworkElement.UseLayoutRoundingProperty, false);
        border.SetValue(UIElement.SnapsToDevicePixelsProperty, false);
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;
        // 恢复命中测试时指针可能正好落在按钮上，等鼠标实际移动后再高亮。
        var hover = ThemeService.AccentTintBrush;
        Brush? resting = null;
        button.MouseMove += (_, e) =>
        {
            if (IsAnimating || button.Background == hover ||
                (_hoverOrigin is Point origin && (e.GetPosition(this) - origin).LengthSquared < 1)) return;
            _hoverOrigin = null;
            resting = button.Background;
            button.Background = hover;
        };
        button.MouseLeave += (_, _) =>
        {
            if (button.Background == hover) button.Background = resting;
        };
        var pressed = new Trigger { Property = System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(OpacityProperty, 0.8, "CapsuleSurface"));
        template.Triggers.Add(pressed);
        button.Template = template;
        button.Click += (_, _) =>
        {
            if (_dragged) return;
            action?.Invoke(button);
        };
        return button;
    }

    private void DragCapsules(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_pressed || IsAnimating || _source == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
        var local = e.GetPosition(this);
        if (!_dragging)
        {
            if ((local - _pressedAt).Length < 5 || !CaptureMouse()) return;
            _dragging = _dragged = true;
        }
        // 折叠时窗口左侧还有透明的展开空间。锚点取可见胶囊的右端。
        var anchor = PointToScreen(local + _dragAnchorOffset);
        var area = _lastValidArea;
        double width = area.Right - area.Left, height = area.Bottom - area.Top;
        double travel = height - ActualHeight * VisualTreeHelper.GetDpi(this).DpiScaleY - 16;
        double position = width >= height ? (anchor.X - area.Left) / width :
            (anchor.Y - area.Top - 8) / Math.Max(1, travel);
        _settings.CapsulePosition = Math.Clamp(position, 0, 1);
        PlaceNearTaskbar();
        e.Handled = true;
    }

    private void EndDrag()
    {
        _pressed = false;
        if (!_dragging) return;
        _dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        _settings.Save();
    }

    internal (int x, int y, int width, int height) MeasureForTaskbar(UnmanagedMethods.RECT bar, DpiScale dpi,
        UnmanagedMethods.RECT? availableArea = null)
    {
        var area = availableArea ?? bar;
        // 紧凑任务栏也要容纳整颗胶囊：必要时统一缩小，同一行保持在栏内。
        double scale = Math.Min(1, (bar.Bottom - bar.Top) / (RowHeight * dpi.DpiScaleY));
        if (_row.LayoutTransform.Value.M11 != scale)
            _row.LayoutTransform = scale < 1 ? new ScaleTransform(scale, scale) : Transform.Identity;
        int maxWidth = Math.Max(1, area.Right - area.Left - 16);
        _viewport.MaxWidth = maxWidth / dpi.DpiScaleX;
        _viewport.MaxHeight = Math.Max(1, (bar.Bottom - bar.Top) / dpi.DpiScaleY);
        // 刚切换布局时 ScrollViewer 的 DesiredSize 仍属于上一帧，不能用它决定展开方向。
        double pixelsPerDip = scale * dpi.DpiScaleX;
        int WidthInPixels(double dips) => Math.Min(maxWidth, (int)Math.Ceiling(dips * pixelsPerDip));
        int foldedWidth = WidthInPixels(CalculateStackWidth(_readings.Count));
        int expandedWidth = WidthInPixels(_readings.Count * CapsulePitch);
        int height = Math.Min((int)Math.Ceiling(RowHeight * scale * dpi.DpiScaleY), area.Bottom - area.Top);
        var folded = TaskbarInterop.Place(area, foldedWidth, height, _settings.CapsulePosition);
        var expanded = TaskbarInterop.Place(area, expandedWidth, height, _settings.CapsulePosition);
        _foldedOrigin = (folded.x - expanded.x) / pixelsPerDip;
        // 为两种状态预留同一片透明区域，防止 Windows 移动分层窗口时短暂复用旧位图。
        // 空白区域没有背景和命中目标，折叠后任务栏仍可点击。
        _host.Width = expandedWidth / dpi.DpiScaleX;
        _viewport.HorizontalAlignment = HorizontalAlignment.Left;
        UpdateViewportOffset();
        return (expanded.x, expanded.y, expandedWidth, height);
    }

    private void UpdateViewportOffset()
    {
        double inset = _expanded ? 0 : _foldedOrigin.GetValueOrDefault() * _row.LayoutTransform.Value.M11;
        _viewport.Margin = new Thickness(inset, 0, 0, 0);
    }

    private void PlaceNearTaskbar()
    {
        if (_disposed || _readings.Count == 0) return;
        if (!TaskbarInterop.TryGetTaskbar(out var parent, out var bar, out var monitor) ||
            TaskbarInterop.IsFullscreen(monitor, Handle))
        {
            HideForFullscreen();
            return;
        }
        if (_source != null && !TaskbarInterop.IsChildOf(Handle, parent)) HideForFullscreen();
        if (IsAnimating || _readings.Count == 0) return;
        double scale = TaskbarInterop.GetDpiForWindow(parent) / 96.0;
        if (!TaskbarInterop.TryGetCapsuleArea(parent, bar, out var area, out var notification) || scale <= 0)
        {
            if (_source == null || Environment.TickCount64 - _lastValidAreaAt > 2500 ||
                !UnmanagedMethods.GetWindowRect(Handle, out var rect) ||
                !TaskbarInterop.CanKeepCurrentCapsulePosition(IsVisible, rect, bar, notification) ||
                !TaskbarInterop.CanKeepCurrentCapsulePosition(IsVisible, rect, _lastValidArea, notification)) Detach();
            return;
        }
        if (area.Right - area.Left < 96 * scale || area.Bottom - area.Top < 16)
        {
            Detach();
            return;
        }
        _lastValidAreaAt = Environment.TickCount64;
        _lastValidArea = area;
        var target = MeasureForTaskbar(bar, new DpiScale(scale, scale), area);
        ApplyPlacement(parent, target);
    }

    internal void HideForFullscreen()
    {
        Detach();
        if (!_expanded && !IsAnimating) return;
        // 隐藏后可能没有下一帧，立即接收动画期间积压的读数，恢复时以折叠状态显示。
        _expanded = false;
        FinishLayoutTransition(reposition: false);
    }

    private void Detach()
    {
        EndDrag();
        if (ContextMenu is { IsOpen: true }) ContextMenu.IsOpen = false;
        Visibility = Visibility.Hidden;
        var source = _source;
        _source = null;
        if (source == null || source.IsDisposed) return;
        source.RootVisual = null;
        source.Dispose();
    }

    internal void ApplyPlacement(IntPtr parent, (int x, int y, int width, int height) target)
    {
        if (_disposed || parent == IntPtr.Zero) return;
        if (_source is { IsDisposed: true }) Detach();
        var (x, y, width, height) = target;
        if (_source != null && UnmanagedMethods.GetWindowRect(_source.Handle, out var rect) &&
            rect.Left == x && rect.Top == y && rect.Right == x + width && rect.Bottom == y + height &&
            UnmanagedMethods.IsWindowVisible(_source.Handle)) return;
        if (!TaskbarInterop.ScreenToClient(parent, x, y, out int left, out int top)) { Detach(); return; }
        if (_source == null)
        {
            const int WS_CHILD = 0x40000000, WS_CLIPSIBLINGS = 0x04000000, WS_EX_NOACTIVATE = 0x08000000;
            var options = new HwndSourceParameters("battery-tray · 电量胶囊", width, height)
            {
                ParentWindow = parent,
                WindowStyle = WS_CHILD | WS_CLIPSIBLINGS,
                ExtendedWindowStyle = WS_EX_NOACTIVATE,
                UsesPerPixelTransparency = true,
                PositionX = left,
                PositionY = top
            };
            try
            {
                _source = new HwndSource(options);
                if (!TaskbarInterop.IsChildOf(_source.Handle, parent)) { Detach(); return; }
                Visibility = Visibility.Visible;
                _source.RootVisual = this;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Explorer 可能在找到任务栏与创建子窗口之间退出。定时器会重新发现宿主。
                Detach();
                return;
            }
        }
        const uint showWindow = 0x0040;
        if (!UnmanagedMethods.SetWindowPos(_source.Handle, IntPtr.Zero, left, top, width, height,
            UnmanagedMethods.SWP_NOACTIVATE | showWindow)) Detach();
    }
}
