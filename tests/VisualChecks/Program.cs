using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BatteryTray.Shared;
using BatteryTray;

/// <summary>
/// 离屏渲染自检宿主。
///
/// 为什么不截图：截真实窗口需要把窗口显示出来，会打断用户正在玩的游戏
/// （已经被明确抱怨过一次）。这里用 Measure/Arrange + RenderTargetBitmap
/// 直接把视觉树渲染成图片，**全程不创建可见窗口**，既能看到真实外观，
/// 又完全不打扰用户。
///
/// 亚克力是 DWM 合成效果，离屏渲染看不到背景虚化本身；
/// 但本次要验证的是**控件内容是否正确**（文字有没有丢、布局有没有塌），
/// 这正是离屏渲染能可靠覆盖的部分。
/// </summary>
internal static class Shot
{
    [STAThread]
    private static int Main(string[] args)
    {
        ConsoleSession.UseUtf8Output();
        if (args.Contains("--live-backdrop")) return LiveBackdropPreview.Run();
        string outDir = args.Length > 0
            ? args[0]
            : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "_shots");
        Directory.CreateDirectory(outDir);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        int failures = 0;
        app.Startup += (_, _) =>
        {
            try
            {
                failures += CheckBranding(outDir);
                failures += ShotIcons(outDir);
                failures += CheckNotifications(outDir, args.Contains("--check-shell"));
                failures += ShotSettings(outDir);
                failures += ShotCard(outDir);
                failures += ShotSleepingCard(outDir);
                failures += ShotAnalysis(outDir);
                failures += ShotCapsules(outDir);
                failures += CheckCapsuleDirection();
                failures += CheckFullscreenSuppression();
                failures += ShotDeviceBubbles(outDir);
                failures += CheckBubbleSlide();
                failures += CheckRapidBubbleClicks();
                failures += CheckRefreshRecovery();
                failures += CheckCapsulesInsideTaskbar(outDir);
                failures += CheckTaskbarChild();
                failures += CheckNativeBackdrop(outDir);
                failures += CheckHistoryText();
                failures += CheckStatusText();
            }
            catch (Exception ex)
            {
                Console.WriteLine("异常: " + ex);
                failures++;
            }
            finally
            {
                app.Shutdown();
            }
        };

        app.Run();
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// 验证应用身份与多尺寸图标，不依赖已移除的其它应用工程。
    /// </summary>
    private static int CheckBranding(string outDir)
    {
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string mine = Path.Combine(baseDir, "app.ico");

        // 自检宿主自己的输出目录里也会带一份（ProjectReference 传递过来）
        if (!File.Exists(mine))
        {
            Console.WriteLine("  !! 找不到 battery-tray 的 app.ico");
            return 1;
        }

        if (typeof(BatterySettingsWindow).Assembly.GetName().Name != "battery-tray")
        {
            Console.WriteLine("  !! 主程序程序集名称不是 battery-tray");
            return 1;
        }

        // ICO 必须含多个尺寸，否则任务栏/Alt-Tab 会放大糊图
        var bytes = File.ReadAllBytes(mine);
        int count = bytes.Length >= 6 ? bytes[4] | (bytes[5] << 8) : 0;
        if (count < 4)
        {
            Console.WriteLine($"  !! app.ico 只含 {count} 个尺寸，任务栏会显示模糊");
            return 1;
        }

        Console.WriteLine($"  [品牌] battery-tray 图标含 {count} 个尺寸");
        return 0;
    }

    /// <summary>
    /// 把要用的图标码点渲染成对照图。
    ///
    /// 字形名表被裁剪过，无法从字体里查名字；而我先前凭猜码点把设备图标
    /// 指到了菜单、登出箭头、地球上。唯一可靠的确认方式就是画出来看。
    /// 这里把每个码点连同它的编号一起渲染，便于逐一核对。
    /// </summary>
    private static int ShotIcons(string outDir)
    {
        // 扫描一个候选区间，把码点连同编号一起画出来核对。
        //
        // 为什么不用现成的 LucideIcons.Refresh：它渲染出来是个带刻度的圆盘，
        // 语义上更像「仪表」而不是「刷新」。字体按图标名**字母序**排列
        // （已证实 battery E053 < check E06C < hash E0EF < monitor E11D <
        // settings E154 < sun E178 < x E1B2 < zap E1B4），
        // 所以循环箭头类图标就在 settings 前后的 r/s 段，扫一遍即可确认。
        const int start = 0xE140;
        const int end = 0xE190;
        const int cols = 8;
        const int cell = 62;
        int count = end - start;
        int rows = (count + cols - 1) / cols;

        int w = cols * cell;
        int h = rows * cell;

        var canvas = new System.Windows.Controls.Canvas
        {
            Width = w,
            Height = h,
            Background = Brushes.White
        };

        for (int i = 0; i < count; i++)
        {
            int cp = start + i;
            double cx = (i % cols) * cell;
            double cy = (i / cols) * cell;

            var box = new System.Windows.Shapes.Rectangle
            {
                Width = cell,
                Height = cell,
                Stroke = new SolidColorBrush(Color.FromRgb(238, 238, 238)),
                StrokeThickness = 1
            };
            System.Windows.Controls.Canvas.SetLeft(box, cx);
            System.Windows.Controls.Canvas.SetTop(box, cy);
            canvas.Children.Add(box);

            var glyph = new System.Windows.Controls.TextBlock
            {
                Text = char.ConvertFromUtf32(cp),
                FontFamily = ThemeService.LucideFont,
                FontSize = 24,
                Foreground = Brushes.Black,
                Width = cell,
                TextAlignment = TextAlignment.Center
            };
            System.Windows.Controls.Canvas.SetLeft(glyph, cx);
            System.Windows.Controls.Canvas.SetTop(glyph, cy + 6);
            canvas.Children.Add(glyph);

            var label = new System.Windows.Controls.TextBlock
            {
                Text = $"{cp:X4}",
                FontSize = 9,
                Foreground = Brushes.Gray,
                Width = cell,
                TextAlignment = TextAlignment.Center
            };
            System.Windows.Controls.Canvas.SetLeft(label, cx);
            System.Windows.Controls.Canvas.SetTop(label, cy + cell - 17);
            canvas.Children.Add(label);
        }

        canvas.Measure(new Size(w, h));
        canvas.Arrange(new Rect(0, 0, w, h));
        canvas.UpdateLayout();

        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(canvas);

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        string path = Path.Combine(outDir, "icons.png");
        using (var fs = File.Create(path)) enc.Save(fs);

        Console.WriteLine($"[icons] {path}  {w}x{h}  E{start:X3}-E{end:X3}");
        return 0;
    }

    private static int ShotIconsUnused(string outDir)
    {
        var items = new (string label, string glyph)[]
        {
            ("Settings", LucideIcons.Settings),
            ("Refresh", LucideIcons.Refresh),
            ("X", LucideIcons.X),
            ("Battery", LucideIcons.Battery),
            ("Zap", LucideIcons.Zap),
            ("Check", LucideIcons.Check),
            ("Mouse?", "\ue115"),
            ("Keyboard?", "\ue10e"),
            ("Headphones", "\ue0f1"),
        };
        var panel = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            Background = Brushes.White
        };

        foreach (var (label, glyph) in items)
        {
            var col = new System.Windows.Controls.StackPanel
            {
                Margin = new Thickness(0, 0, 16, 0)
            };
            col.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = glyph,
                FontFamily = ThemeService.LucideFont,
                FontSize = 32,
                Foreground = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            col.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = Brushes.Gray,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            col.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = $"U+{(int)glyph[0]:X4}",
                FontSize = 9,
                Foreground = Brushes.Silver,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            panel.Children.Add(col);
        }

        var border = new System.Windows.Controls.Border
        {
            Background = Brushes.White,
            Padding = new Thickness(12),
            Child = panel
        };
        border.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        int w = (int)Math.Ceiling(border.DesiredSize.Width);
        int h = (int)Math.Ceiling(border.DesiredSize.Height);
        border.Arrange(new Rect(0, 0, w, h));
        border.UpdateLayout();

        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(border);

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        string path = Path.Combine(outDir, "icons.png");
        using (var fs = File.Create(path)) enc.Save(fs);

        Console.WriteLine($"[icons] {path}  {w}x{h}");
        return 0;
    }

    private static int CheckNotifications(string outDir, bool checkShell)
    {
        var settings = new BatterySettings { NotifyChargeComplete = true };
        var now = DateTime.Now;
        var outlines = new HashSet<string>();
        int errors = 0;
        using var tray = checkShell ? new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Visible = true
        } : null;
        foreach (var (kind, name, percent) in new[]
        {
            (DeviceKind.Mouse, "PRO X Wireless", 15), (DeviceKind.Keyboard, "ATK Z87", 5),
            (DeviceKind.Headset, "MCHOSE V9 PRO", 100), (DeviceKind.Other, "Travel BLE", 15)
        })
        {
            var reading = new DeviceReading { Kind = kind, Key = "fixture:" + kind, Name = name, Percent = percent, IsOnline = true };
            var tracked = new Dictionary<string, NotificationPolicy.TrackedAlert>();
            if (percent == 100) tracked[reading.Key] = new(100, now.AddMinutes(-1), true);
            var alert = NotificationPolicy.Evaluate(reading, settings, tracked, now);
            if (!alert.Title.Contains(DeviceTypeIcon.Label(kind)) || !alert.Title.Contains($"{percent}%") ||
                !alert.Message.Contains(name)) errors++;
            using var icon = BatteryNotifications.CreateIcon(kind, alert.Kind);
            using var bitmap = icon.ToBitmap();
            var white = new List<int>();
            for (int y = 0; y < bitmap.Height; y++)
                for (int x = 0; x < bitmap.Width; x++)
                    if (bitmap.GetPixel(x, y) is { R: > 220, G: > 220, B: > 220, A: > 220 }) white.Add(y * bitmap.Width + x);
            if (white.Count < 10 || !outlines.Add(string.Join(',', white))) errors++;
            bitmap.Save(Path.Combine(outDir, $"notification_{kind}.png"), System.Drawing.Imaging.ImageFormat.Png);
            // 空正文只清除临时图标的气泡，验证 Shell 调用，不弹出测试通知。
            bool? accepted = tray == null ? null : BatteryNotifications.TrySend(tray, icon, alert.Title, "");
            if (accepted == false) errors++;
            Console.WriteLine($"[notification/{kind}] {alert.Title} / {alert.Message} / Shell={accepted?.ToString() ?? "offscreen"}");
        }
        return errors;
    }

    private static int ShotSettings(string outDir)
    {
        var settings = BatterySettings.Load(BatterySettings.ConfigPath, persistMigration: false);
        var known = new DeviceReading[]
        {
            new() { Key = "fixture:mouse", Kind = DeviceKind.Mouse, Name = "PRO X Wireless", IsOnline = true, Percent = 68 },
            new() { Key = "fixture:keyboard", Kind = DeviceKind.Keyboard, Name = "ATK Z87", IsOnline = true, Percent = 92 },
            new() { Key = "fixture:headset", Kind = DeviceKind.Headset, Name = "MCHOSE V9 PRO" }
        };
        settings.PinnedDeviceKeys = [known[0].Key];

        // 浅色与深色各渲染一张：深色下最容易暴露「黑字黑底」
        int bad = 0;
        foreach (var (mode, tag) in new[] { ("light", "light"), ("dark", "dark") })
        {
            ThemeService.SetThemeMode(mode);
            var win = new BatterySettingsWindow(settings, known);
            string path = Path.Combine(outDir, $"settings_{tag}.png");
            var (bytes, texts, root, settingsBmp) = Render(win, path);

            Console.WriteLine($"[settings/{tag}] {path}  {bytes} bytes");
            bad += Check(texts, tag, new[]
            {
                "电量阈值与提醒",
                "低电量提醒阈值",
                "严重低电量阈值",
                "启用低电量桌面通知",
                "设备充满时提醒",
                "全屏应用时延后提醒",
                "启用静默时段",
                "提醒冷却",
                "托盘与胶囊显示",
                "托盘图标",
                "按类型轮换",
                "仅异常提醒",
                "固定设备",
                "后台刷新间隔",
                "外观与任务栏",
                "跟随系统",
                "浅色",
                "深色",
                "材质", "纯色", "Mica", "亚克力",
                "显示设备电量胶囊",
                "开机自动启动",
                "保存设置",
                "取消",
            });
            bad += CheckAbsent(texts, tag, new[] { "任务栏内部", "任务栏上方", "启用的设备来源", "罗技（HID++）", "迈从 MCHOSE", "ATK / VXE / VGN" });
            bad += CheckAbsent(texts, tag, ["时间使用 24 小时制", "点击任务栏堆叠即可展开", "可轮换显示鼠标", "勾选后，设备会优先显示"]);
            bad += ShotInformationTip(root, "静默时段", "24 小时制", Path.Combine(outDir, $"information_{tag}.png"));
            bad += CheckToggleStyle(root, tag);
            bad += CheckTogglePillFlat(root, settingsBmp, tag);
            bad += CheckSettingsLayout(win, tag);
            var deviceChoices = FindElements<System.Windows.Controls.CheckBox>(root)
                .Where(b => b.Content is System.Windows.Controls.Grid).ToList();
            if (deviceChoices.Count != known.Length || !deviceChoices[0].IsChecked.GetValueOrDefault() ||
                deviceChoices.Any(choice => FindTemplateChild<System.Windows.Controls.Border>(choice, "PinBox") == null ||
                    FindTemplateChild<System.Windows.Shapes.Path>(choice, "PinMark")?.IsVisible != choice.IsChecked)) bad++;
            else
            {
                deviceChoices[1].IsChecked = true;
                win.UpdateDevices([known[0], known[2]]);
                if (!System.Windows.Automation.AutomationProperties.GetName(deviceChoices[1]).Contains("已断开")) bad++;
                win.UpdateDevices(known);
                if (!System.Windows.Automation.AutomationProperties.GetName(deviceChoices[1]).Contains("92%")) bad++;
                win.UpdateLayout();
                if (FindTemplateChild<System.Windows.Shapes.Path>(deviceChoices[1], "PinMark")?.IsVisible != true) bad++;
            }

            var themeButtons = FindElements<System.Windows.Controls.Button>(root);
            var previewMode = mode == "light" ? "dark" : "light";
            themeButtons.Find(b => b.Tag is string value && value == previewMode)?.RaiseEvent(
                new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (ThemeService.ConfiguredThemeMode != previewMode)
            {
                Console.WriteLine($"  !! [{tag}] 主题选择没有立即预览");
                bad++;
            }
            foreach (var material in new[] { WindowMaterial.Solid, WindowMaterial.Acrylic, WindowMaterial.Mica })
            {
                var button = themeButtons.Single(b => Equals(b.Tag, material));
                if (material == WindowMaterial.Mica && !ThemeService.SupportsMica)
                {
                    if (button.IsEnabled) bad++;
                    continue;
                }
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if (ThemeService.Material != material || button.Style != win.TryFindResource("SettingsSelectedSegmentStyle") ||
                    ThemeService.ConfiguredThemeMode != previewMode) bad++;
            }
            themeButtons.Find(b => b.Tag is string value && value == mode)?.RaiseEvent(
                new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));

            var sliders = FindElements<System.Windows.Controls.Slider>(root);
            var switches = FindElements<System.Windows.Controls.CheckBox>(root);
            var lowSlider = sliders.Find(s => System.Windows.Automation.AutomationProperties.GetName(s) == "低电量提醒阈值");
            if (lowSlider == null)
            {
                Console.WriteLine($"  !! [{tag}] 低电量滑块缺少可访问名称");
                bad++;
            }
            else lowSlider.Value = 35;
            var changedSwitch = switches.Find(b => System.Windows.Automation.AutomationProperties.GetName(b) == "启用低电量桌面通知");
            if (changedSwitch != null) changedSwitch.IsChecked = false;
            var interval = themeButtons.Find(b => System.Windows.Automation.AutomationProperties.GetName(b) == "后台刷新间隔 1 分");
            interval?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));

            // 关于页：同一窗口切页后再渲染一次，确认二级页面内容齐全
            win.ShowAboutPageForTest();
            string aboutPath = Path.Combine(outDir, $"about_{tag}.png");
            var (aboutBytes, aboutTexts, aboutRoot, _) = Render(win, aboutPath);
            Console.WriteLine($"[about/{tag}] {aboutPath}  {aboutBytes} bytes");
            bad += Check(aboutTexts, tag + "/about", new[]
            {
                "关于",
                "battery-tray",
                "版本 ",
                "作者",
                "开源协议",
                "GPL-3.0",
                "仓库地址",
                "yixing233/logi-tray",
                "检查更新",
            });
            bad += CheckButtonPresent(aboutRoot, tag + "/about", "检查更新");
            bad += CheckAboutIcon(aboutRoot, tag + "/about");
            bad += CheckAbsent(aboutTexts, tag + "/about", ["多品牌键鼠耳机电量托盘", "检查最新版本与改进"]);

            var aboutButtons = FindElements<System.Windows.Controls.Button>(aboutRoot);
            if (aboutButtons.Exists(b => b.IsVisible && b.Content is string label && label is "保存设置" or "取消"))
            {
                Console.WriteLine($"  !! [{tag}/about] 关于页显示了不适用的保存操作");
                bad++;
            }
            win.ShowSettingsPageForTest();
            win.UpdateLayout();
            var restored = FindElements<System.Windows.Controls.Slider>(win.Content as DependencyObject ?? win);
            if (lowSlider == null || !restored.Contains(lowSlider) || lowSlider.Value != 35 || changedSwitch?.IsChecked != false)
            {
                Console.WriteLine($"  !! [{tag}] 从关于页返回丢失了未保存设置");
                bad++;
            }
            if (interval == null || interval.Style != win.TryFindResource("SettingsSelectedSegmentStyle"))
            {
                Console.WriteLine($"  !! [{tag}] 从关于页返回丢失了刷新间隔选择");
                bad++;
            }

            var scroll = FindElements<System.Windows.Controls.ScrollViewer>(win.Content as DependencyObject ?? win).Find(v => v.Content is System.Windows.Controls.ContentControl);
            if (scroll == null)
            {
                Console.WriteLine($"  !! [{tag}] 设置页缺少小屏幕滚动容器");
                bad++;
            }
            else
            {
                foreach (var (width, height) in new[] { (784, 380), (720, 520), (488, 420) })
                {
                    win.Width = width;
                    win.Height = height;
                    Render(win, Path.Combine(outDir, $"settings_compact_{width}_{tag}.png"));
                    if (scroll.ScrollableHeight <= 0) bad++;
                    bad += CheckSettingsLayout(win, tag + "/compact");
                    scroll.ScrollToBottom();
                    win.UpdateLayout();
                    var (_, _, bottomRoot, bottomBmp) = Render(win, Path.Combine(outDir, $"settings_bottom_{width}_{tag}.png"));
                    bad += CheckSettingsLayout(win, tag + "/bottom");
                    bad += CheckTogglePillFlat(bottomRoot, bottomBmp, tag + "/bottom");
                    scroll.ScrollToTop();
                }
            }
            Console.WriteLine($"  [{tag}] 页面切换与小屏幕布局检查完成");

            // 未保存就关闭：避免自检改写用户真实配置
            win.Close();
            if (ThemeService.ConfiguredThemeMode != settings.ThemeMode || ThemeService.Material != settings.Material)
            {
                Console.WriteLine($"  !! [{tag}] 取消设置未恢复原外观");
                bad++;
            }
        }
        const string longName = "无线机械键盘 · ATK Z87 Wireless Mechanical Keyboard – Extended Edition";
        var narrow = new BatterySettingsWindow(settings, [new DeviceReading
        {
            Key = known[0].Key, Name = longName, Kind = DeviceKind.Keyboard, Percent = 100, IsOnline = true
        }]) { Width = 360, Height = 620 };
        var (_, _, narrowRoot, _) = Render(narrow, Path.Combine(outDir, "settings_narrow.png"));
        bad += CheckSettingsLayout(narrow, "narrow");
        var choice = FindElements<System.Windows.Controls.CheckBox>(narrowRoot).Single(b => b.Content is System.Windows.Controls.Grid);
        choice.BringIntoView();
        Render(narrow, Path.Combine(outDir, "settings_long_name.png"));
        var model = FindElements<System.Windows.Controls.TextBlock>(choice).Single(t => t.Text == longName);
        var status = FindElements<System.Windows.Controls.TextBlock>(choice).Single(t => t.Text == "100%");
        var mark = FindTemplateChild<System.Windows.Controls.Border>(choice, "PinBox")!;
        Rect InRow(FrameworkElement el) => el.TransformToAncestor(choice).TransformBounds(new Rect(el.RenderSize));
        bool fits = Equals(choice.ToolTip, longName) && model.TextTrimming == TextTrimming.CharacterEllipsis &&
            model.ActualWidth > 60 && InRow(model).Right + 6 <= InRow(status).Left &&
            InRow(status).Right + 8 <= InRow(mark).Left && InRow(mark).Right <= choice.ActualWidth - 8;
        Console.WriteLine($"[settings/long-name] model={InRow(model)} status={InRow(status)} mark={InRow(mark)} {(fits ? "PASS" : "FAIL")}");
        if (!fits) bad++;
        narrow.Close();
        return bad;
    }

    private static List<T> FindElements<T>(DependencyObject root) where T : DependencyObject
    {
        var result = new List<T>();
        void Visit(DependencyObject element)
        {
            if (element is T match) result.Add(match);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                Visit(VisualTreeHelper.GetChild(element, i));
        }
        Visit(root);
        return result;
    }

    private static int ShotInformationTip(DependencyObject root, string title, string expected, string path)
    {
        var button = FindElements<System.Windows.Controls.Button>(root).SingleOrDefault(b =>
            System.Windows.Automation.AutomationProperties.GetName(b) == title + "说明");
        if (button?.ToolTip is not System.Windows.Controls.ToolTip tip)
        {
            Console.WriteLine($"  !! [{title}] 缺少信息按钮");
            return 1;
        }
        // 离屏渲染气泡控件，避免系统将 Popup 移回屏幕内。
        tip.Style = button.TryFindResource("InformationToolTipStyle") as Style;
        ThemeService.ApplyThemeResources(tip.Resources);
        tip.ApplyTemplate();
        tip.Measure(new Size(302, double.PositiveInfinity));
        tip.Arrange(new Rect(tip.DesiredSize));
        tip.UpdateLayout();
        var texts = new List<string>();
        Collect(tip, texts);
        bool ok = tip.Style != null && tip.ActualWidth > 100 && tip.ActualHeight > 40 &&
            texts.Any(t => t.Contains(expected, StringComparison.Ordinal)) &&
            System.Windows.Automation.AutomationProperties.GetHelpText(button).Contains(expected, StringComparison.Ordinal);
        if (ok)
        {
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(tip.ActualWidth), (int)Math.Ceiling(tip.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(tip);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }
        Console.WriteLine($"[information/{title}] {tip.DesiredSize} {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }

    private static int CheckWindowButtons(Window window)
    {
        // WPF 离屏截图只含客户区，需另外检查 DWM 是否还会绘制系统关闭按钮。
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        int style = UnmanagedMethods.GetWindowLong(hwnd, UnmanagedMethods.GWL_STYLE);
        bool caption = (style & UnmanagedMethods.WS_CAPTION) == UnmanagedMethods.WS_CAPTION;
        bool systemMenu = (style & UnmanagedMethods.WS_SYSMENU) != 0;
        var content = window.Content is System.Windows.Controls.ScrollViewer scroll ? scroll.Content : window.Content;
        bool singleOutline = content is System.Windows.Controls.Border surface &&
            surface.CornerRadius == new CornerRadius(0) && surface.BorderThickness == new Thickness(0) &&
            System.Windows.Shell.WindowChrome.GetWindowChrome(window)?.CornerRadius == new CornerRadius(0);
        int custom = FindElements<System.Windows.Controls.Button>((DependencyObject)window.Content)
            .Count(b => b.IsVisible && Equals(b.ToolTip, "关闭"));
        bool ok = singleOutline && caption && !systemMenu && custom == (window is BatterySettingsWindow ? 1 : 0);
        Console.WriteLine($"[chrome/{window.GetType().Name}] singleOutline={singleOutline} caption={caption} systemMenu={systemMenu} customClose={custom} {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }

    private static int CheckNativeBackdrop(string outDir)
    {
        int bad = 0;
        var win = new BatterySettingsWindow(new());
        win.ShowInTaskbar = false;
        win.ShowActivated = false;
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = SystemParameters.VirtualScreenLeft - 1000;
        win.Top = SystemParameters.VirtualScreenTop - 1000;
        win.Show();
        foreach (var material in new[] { WindowMaterial.Acrylic, WindowMaterial.Mica, WindowMaterial.Solid, WindowMaterial.Mica, WindowMaterial.Acrylic })
        {
            ThemeService.SetMaterial(material);
            var mode = ThemeService.ApplyBackdrop(win);
            bad += CheckWindowButtons(win);
            var expected = material switch
            {
                WindowMaterial.Acrylic => ThemeService.BackdropMode.LegacyAcrylic,
                WindowMaterial.Mica when ThemeService.SupportsMica => ThemeService.BackdropMode.Mica,
                _ => ThemeService.BackdropMode.Solid
            };
            bool enabled = expected != ThemeService.BackdropMode.Solid;
            var source = System.Windows.PresentationSource.FromVisual(win) as System.Windows.Interop.HwndSource;
            int result = UnmanagedMethods.DwmGetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(win).Handle,
                UnmanagedMethods.DWMWA_SYSTEMBACKDROP_TYPE, out int backdrop, sizeof(int));
            if (mode != expected || (ThemeService.SupportsMica &&
                (result != 0 || backdrop != (material == WindowMaterial.Mica ? 2 : 1)))) bad++;
            if (source?.CompositionTarget?.BackgroundColor.A != (enabled ? 0 : 255)) bad++;
            if (expected != ThemeService.BackdropMode.Mica &&
                ((SolidColorBrush)ThemeService.WindowSurfaceBrush).Color.A != (enabled ? 0 : 255)) bad++;
            if (enabled && ((SolidColorBrush)ThemeService.CardSurfaceBrush).Color.A == 255) bad++;
            Console.WriteLine($"[native-backdrop] requested={material} mode={mode} DWM={backdrop} renderAlpha={source?.CompositionTarget?.BackgroundColor.A}");
        }
        if (ThemeService.SupportsMica)
        {
            var card = new DeviceCardWindow(new DeviceReading { Name = "PRO X Wireless", Percent = 38, IsOnline = true }, () => { });
            Render(card, Path.Combine(outDir, "card_before_mica.png"));
            var mica = FindElements<System.Windows.Controls.Button>((DependencyObject)win.Content)
                .Single(b => Equals(b.Tag, WindowMaterial.Mica));
            mica.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            foreach (string theme in new[] { "light", "dark" })
            {
                ThemeService.SetThemeMode(theme);
                foreach (Window target in new Window[] { win, card })
                {
                    string name = target == win ? "settings" : "card";
                    // 模拟 DWM 接受材质却返回全黑的情况。深色主题还要防止白底透出。
                    var (_, _, _, bitmap) = Render(target, Path.Combine(outDir, $"mica_{name}_{theme}.png"),
                        backdrop: theme == "light" ? Brushes.Black : Brushes.White);
                    bad += CheckWindowButtons(target);
                    foreach (int y in new[] { 24, bitmap.PixelHeight - 28 })
                    {
                        var pixel = new byte[4];
                        bitmap.CopyPixels(new Int32Rect(10, y, 1, 1), pixel, 4, 0);
                        bool readable = theme == "light" ? pixel[1] >= 210 : pixel[1] is >= 20 and <= 72;
                        if (!readable) bad++;
                        Console.WriteLine($"[mica/{name}/{theme}] y={y} RGB={pixel[2]},{pixel[1]},{pixel[0]} {(readable ? "PASS" : "FAIL")}");
                    }
                }
            }
            card.Close();
        }
        var close = FindElements<System.Windows.Controls.Button>((DependencyObject)win.Content)
            .Single(b => Equals(b.ToolTip, "关闭"));
        close.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if (win.IsVisible) bad++;
        return bad;
    }

    private static int CheckSettingsLayout(BatterySettingsWindow win, string tag)
    {
        var content = (FrameworkElement)win.Content;
        Rect Bounds(FrameworkElement element) => element.TransformToAncestor(content)
            .TransformBounds(new Rect(element.RenderSize));
        var scroll = FindElements<System.Windows.Controls.ScrollViewer>(content).Single(v => v.Content is System.Windows.Controls.ContentControl);
        var footer = FindElements<System.Windows.Controls.Button>(content)
            .Where(b => b.Content is "关于" or "保存设置" or "取消").Select(Bounds).ToList();
        var window = new Rect(content.RenderSize);
        var groups = FindElements<System.Windows.Controls.TextBlock>(content);
        var alerts = Bounds(groups.Single(t => t.Text == "电量阈值与提醒"));
        var appearance = Bounds(groups.Single(t => t.Text == "外观与任务栏"));
        var displayText = groups.Single(t => t.Text == "托盘与胶囊显示");
        var intervalText = groups.Single(t => t.Text == "后台刷新间隔");
        var display = Bounds(displayText);
        var interval = Bounds(intervalText);
        var startup = Bounds(groups.Single(t => t.Text == "开机自动启动"));
        DependencyObject Ancestor(DependencyObject node, int levels)
        {
            for (int i = 0; i < levels; i++) node = VisualTreeHelper.GetParent(node);
            return node;
        }
        var intervalCard = Bounds((FrameworkElement)Ancestor(intervalText, 5));
        var displayCard = Bounds((FrameworkElement)Ancestor(displayText, 3));
        var choiceLabels = groups.Where(t => t.Text is "静默时段" or "提醒冷却" or "托盘图标")
            .Select(t => (text: t.Text, bounds: Bounds(t), desired: t.DesiredSize)).ToList();
        bool labelsFit = choiceLabels.All(item => item.desired.Width > 0 &&
            item.bounds.Width + 0.5 >= item.desired.Width - 14 &&
            item.bounds.Height + 0.5 >= item.desired.Height);
        foreach (var button in FindElements<System.Windows.Controls.Button>(content).Where(b =>
            b.Style == win.TryFindResource("SettingsSegmentStyle") || b.Style == win.TryFindResource("SettingsSelectedSegmentStyle")))
        {
            var text = new FormattedText((string)button.Content, System.Globalization.CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight, new Typeface(button.FontFamily, button.FontStyle, button.FontWeight, button.FontStretch),
                button.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(button).PixelsPerDip);
            if (button.ActualWidth >= text.Width + button.Padding.Left + button.Padding.Right + 2 - 0.5) continue;
            Console.WriteLine($"  !! [{tag}] segment {button.Content} width={button.ActualWidth} text={text.Width}");
            labelsFit = false;
        }
        var timeInputs = FindElements<System.Windows.Controls.TextBox>(content)
            .Where(t => System.Windows.Automation.AutomationProperties.GetName(t) is "静默开始时间" or "静默结束时间")
            .ToList();
        bool timeInputsFit = timeInputs.Count == 2 && timeInputs.All(t =>
        {
            var formatted = new FormattedText(t.Text, System.Globalization.CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight, new Typeface(t.FontFamily, t.FontStyle, t.FontWeight, t.FontStretch),
                t.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(t).PixelsPerDip);
            var first = t.GetRectFromCharacterIndex(0);
            var last = t.GetRectFromCharacterIndex(t.Text.Length);
            bool fits = t.TextAlignment == TextAlignment.Left && first.Left is >= 8 and <= 16 &&
                t.ActualWidth >= formatted.Width + 40 && last.Left <= t.ActualWidth - 26;
            if (!fits) Console.WriteLine($"  !! [{tag}] time input {t.ActualWidth} text={first.Left}..{last.Left}");
            return fits;
        });
        bool columns = win.ActualWidth >= 720;
        var intervalBox = Bounds((FrameworkElement)VisualTreeHelper.GetParent(
            VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(
                VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(intervalText))!))!));
        bool ok = footer.Count == 3 && footer.All(b => window.Contains(b) && b.Height >= 36 &&
            b.Top > Bounds(scroll).Bottom && b.Bottom <= window.Bottom - 12) &&
            (columns ? Math.Abs(alerts.Top - appearance.Top) < 1 && alerts.Right < appearance.Left &&
                display.Top >= appearance.Bottom + 10 && Math.Abs(display.Left - appearance.Left) < 1
                : alerts.Bottom < appearance.Top && display.Top >= appearance.Bottom - 1) &&
            (interval.Bottom < startup.Top || Math.Abs(interval.Top - startup.Top) < 2 && interval.Right < startup.Left) &&
            (columns ? interval.Top >= alerts.Bottom + 20 : interval.Top >= display.Bottom + 20) &&
            labelsFit && timeInputsFit;
        Console.WriteLine($"[settings-layout/{tag}] {win.ActualWidth}x{win.ActualHeight} scroll={scroll.ScrollableHeight} footer={footer.Count} " +
            $"alerts={alerts.Left},{alerts.Top},{alerts.Right},{alerts.Bottom} appearance={appearance.Left},{appearance.Top},{appearance.Right},{appearance.Bottom} " +
            $"display={display.Left},{display.Top},{display.Right},{display.Bottom} interval={interval.Left},{interval.Top},{interval.Right},{interval.Bottom} " +
            $"startup={startup.Left},{startup.Top},{startup.Right},{startup.Bottom} labelsFit={labelsFit} timeInputsFit={timeInputsFit} {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }

    private static int ShotCapsules(string outDir)
    {
        var readings = new List<DeviceReading>
        {
            new() { Name = "ATK Z87", Key = "atk:keyboard", Kind = DeviceKind.Keyboard, Percent = 100, IsOnline = true, IsCharging = true },
            new() { Name = "PRO X Wireless", Key = "logitech:mouse", Kind = DeviceKind.Mouse, Percent = 78, IsOnline = true },
            new() { Name = "MCHOSE V9 PRO", Key = "mchose:headset", Kind = DeviceKind.Headset, Percent = -1, IsOnline = false }
        };
        int bad = 0;
        foreach (string mode in new[] { "light", "dark" })
        {
            ThemeService.SetThemeMode(mode);
            DeviceReading? clicked = null;
            var win = new CapsuleHost(new(), (reading, _, _) => clicked = reading, () => { }, () => { });
            var capsule = win.Capsule;
            capsule.PrepareForRender(readings, animate: true);
            ((UIElement)capsule.Content).Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            win.Width = ((FrameworkElement)capsule.Content).DesiredSize.Width;
            var (_, texts, root, _) = Render(win, Path.Combine(outDir, $"capsules_{mode}.png"));
            bad += Check(texts, "capsules/" + mode, new[] { "78%" });
            if (readings.Any(r => texts.Contains(r.Name)) || FindElements<System.Windows.Shapes.Path>(root).Count != 1) bad++;
            if (texts.Contains("100%") || texts.Contains("--")) bad++;
            var buttons = FindElements<System.Windows.Controls.Button>(root);
            bad += CheckCapsuleBorderQuality(root, mode);
            var viewport = FindElements<System.Windows.Controls.ScrollViewer>(root).Single();
            var row = (System.Windows.Controls.StackPanel)viewport.Content;
            var layers = row.Children[0] as System.Windows.Controls.Grid;
            var stackCanvas = layers?.Children.OfType<System.Windows.Controls.Canvas>().SingleOrDefault();
            if (buttons.Count != 1 || layers == null || layers.Children.Count != 1 || stackCanvas?.Children.Count != 3 ||
                System.Windows.Automation.AutomationProperties.GetName(layers) != "展开设备堆叠，共 3 台设备" || viewport.ActualHeight > 40)
            {
                bad++;
                Console.WriteLine($"[capsule-check] folded controls={buttons.Count} grid={layers?.Children.Count} rims={stackCanvas?.Children.Count} height={viewport.ActualHeight}");
            }
            else
            {
                var front = (System.Windows.Controls.Button)stackCanvas!.Children.OfType<System.Windows.Controls.Button>().Single();
                var face = front.TransformToAncestor(layers).TransformBounds(new Rect(front.RenderSize));
                if (Math.Abs(face.Left - 3) > 0.5 || Math.Abs(face.Top - 2) > 0.5 ||
                    Math.Abs(face.Width - TaskbarCapsule.CapsuleWidth) > 0.5)
                { bad++; Console.WriteLine($"[capsule-check] front capsule not aligned to stack origin: {face}"); }
                var previousLayer = face;
                foreach (var rear in stackCanvas.Children.OfType<System.Windows.Controls.Border>().Reverse())
                {
                    var layer = rear.TransformToAncestor(layers).TransformBounds(new Rect(rear.RenderSize));
                    if (rear.Clip != null || layer.Size != face.Size || layer.Top != face.Top ||
                        Math.Abs(layer.Left - previousLayer.Left - 12) > 0.5 || layer.Right > layers.ActualWidth ||
                        System.Windows.Controls.Panel.GetZIndex(rear) >= System.Windows.Controls.Panel.GetZIndex(front))
                    { bad++; Console.WriteLine($"[capsule-check] incomplete or misaligned stack layer={layer}, clip={rear.Clip}"); }
                    previousLayer = layer;
                }
            }
            layers?.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
                System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
            if (clicked != null) { bad++; Console.WriteLine("[capsule-check] stack expansion invoked device click"); }
            bad += CheckCapsuleMotion(win, row, outDir, mode);
            var (_, expandedTexts, expandedRoot, _) = Render(win, Path.Combine(outDir, $"capsules_expanded_{mode}.png"));
            bad += Check(expandedTexts, "capsules-expanded/" + mode, new[] { "78%", "100%", "--" });
            bad += CheckCapsuleTextFits(expandedRoot, mode);
            if (readings.Any(r => expandedTexts.Contains(r.Name)) || FindElements<System.Windows.Shapes.Path>(expandedRoot).Count != 3) bad++;
            var deviceButtons = FindElements<System.Windows.Controls.Button>(expandedRoot).Where(b => b.Tag is string).ToList();
            bad += CheckCapsuleBorderQuality(expandedRoot, mode + "/expanded");
            if (deviceButtons.Count != 3 || deviceButtons.Any(button => !button.RenderTransform.Value.IsIdentity)) bad++;
            var (_, stableTexts, stableRoot, _) = Render(win, Path.Combine(outDir, $"capsules_expanded_stable_{mode}.png"));
            if (FindElements<System.Windows.Controls.Button>(stableRoot).Count != 3) bad++;
            var orderedButtons = TaskbarCapsule.OrderByPriority(readings).Select(reading =>
                deviceButtons.SingleOrDefault(button => button.Tag as string == DeviceCardWindow.GetDeviceKey(reading))).ToList();
            var orderedPositions = orderedButtons.Where(button => button != null)
                .Select(button => button!.TranslatePoint(new Point(), (UIElement)stableRoot).X).ToList();
            if (orderedPositions.Count != 3 || !orderedPositions.SequenceEqual(orderedPositions.OrderBy(x => x)))
            { bad++; Console.WriteLine("[capsule-check] expanded device sequence differs from ascending priority"); }
            // 视觉树按遮挡层级枚举；设备从左到右的顺序以行内逻辑顺序为准。
            deviceButtons = row.Children.OfType<System.Windows.Controls.Button>().ToList();
            Point? previous = null;
            foreach (var button in deviceButtons)
            {
                var point = button.TranslatePoint(new Point(), (UIElement)stableRoot);
                if (previous is Point p && (point.X <= p.X || Math.Abs(point.Y - p.Y) > 0.5))
                { bad++; Console.WriteLine($"[capsule-check] order {point} after {p}"); }
                previous = point;
            }
            if (deviceButtons.Count != 3 || ((FrameworkElement)stableRoot).ActualHeight > 40)
            { bad++; Console.WriteLine($"[capsule-check] final buttons={deviceButtons.Count}, height={((FrameworkElement)stableRoot).ActualHeight}"); }
            foreach (var deviceButton in deviceButtons)
            {
                deviceButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if (clicked == null || DeviceCardWindow.GetDeviceKey(clicked) != deviceButton.Tag as string ||
                    (deviceButton.ToolTip as string)?.Contains(clicked.Name, StringComparison.Ordinal) != true)
                { bad++; Console.WriteLine($"[capsule-check] button {deviceButton.Tag}, click={(clicked == null ? "null" : DeviceCardWindow.GetDeviceKey(clicked))}"); }
            }
            // 更新读数仍保持横向展开，窄屏下限制宽度并允许横向滚动。
            viewport.MaxWidth = 240;
            capsule.PrepareForRender(Enumerable.Range(0, 12).Select(i => new DeviceReading
                { Name = "设备 " + i, Percent = i + 1, IsOnline = true }).ToList());
            var (_, manyTexts, manyRoot, _) = Render(win, Path.Combine(outDir, $"capsules_many_{mode}.png"));
            if (!manyTexts.Contains("12%") || viewport.ActualWidth > 240 || viewport.ActualHeight > 36 ||
                viewport.ScrollableWidth <= 0 || viewport.ScrollableHeight > 0)
            { bad++; Console.WriteLine($"[capsule-check] many width={viewport.ActualWidth}, height={viewport.ActualHeight}, scroll=({viewport.ScrollableWidth},{viewport.ScrollableHeight}), has12={manyTexts.Contains("12%")}"); }
            viewport.ScrollToHome();
            win.UpdateLayout();
            viewport.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, -120)
                { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            win.UpdateLayout();
            if (viewport.ScrollableWidth <= 0 || viewport.HorizontalOffset <= 0)
            { bad++; Console.WriteLine($"[capsule-check] horizontal wheel offset={viewport.HorizontalOffset}, maximum={viewport.ScrollableWidth}"); }
            viewport.MaxWidth = Math.Max(36, SystemParameters.PrimaryScreenWidth - 16);
            viewport.ScrollToHome();
            capsule.PrepareForRender(readings, animate: true);
            capsule.TransitionLayout(false);
            capsule.AdvanceMotion(TimeSpan.FromMilliseconds(100));
            capsule.UpdateReadings(new[] { new DeviceReading { Name = "ATK Z87", Percent = 12, IsOnline = true }, readings[1], readings[2] });
            if (row.Children.Count != 3 || row.Children[0] is not System.Windows.Controls.Button) bad++;
            capsule.AdvanceMotion(TimeSpan.FromMilliseconds(100));
            var (_, foldedTexts, _, _) = Render(win, Path.Combine(outDir, $"capsules_folded_{mode}.png"));
            if (!foldedTexts.Contains("12%") || foldedTexts.Contains("78%") || foldedTexts.Contains("100%"))
            { bad++; Console.WriteLine("[capsule-check] delayed update lost on collapse"); }
            bad += CheckRenderingClock(capsule, row, mode);
            Console.WriteLine($"[capsules/{mode}] horizontal layers, priority, expansion and narrow viewport: {(bad == 0 ? "PASS" : "FAIL")}");
            win.Close();
        }
        return bad;
    }

    private static int CheckCapsuleDirection()
    {
        int right = (int)SystemParameters.VirtualScreenLeft - 800;
        var monitor = new UnmanagedMethods.RECT { Left = right - 1920, Top = 0, Right = right, Bottom = 1080 };
        var bar = new UnmanagedMethods.RECT { Left = monitor.Left, Top = 1032, Right = monitor.Right, Bottom = monitor.Bottom };
        var win = new CapsuleHost(new(), (_, _, _) => { }, () => { }, () => { });
        var capsule = win.Capsule;
        var readings = Enumerable.Range(1, 3).Select(i => new DeviceReading
            { Name = "设备 " + i, Percent = i * 20, IsOnline = true }).ToList();
        capsule.PrepareForRender(readings, animate: true);
        win.Show();
        var viewport = FindElements<System.Windows.Controls.ScrollViewer>((DependencyObject)capsule.Content).Single();
        var row = (System.Windows.Controls.StackPanel)viewport.Content;
        int bad = 0;
        foreach (double scale in new[] { 1.0, 1.25, 1.5, 2.0 })
        {
            var dpi = new DpiScale(scale, scale);
            var folded = capsule.MeasureForTaskbar(bar, dpi);
            win.UpdateLayout();
            double windowWidth = win.ActualWidth;
            var foldedFace = FindElements<System.Windows.Controls.Button>(row).Single();
            double foldedX = foldedFace.TranslatePoint(new Point(), capsule).X;
            var blank = new Point(10, win.ActualHeight / 2);
            bool transparent = !capsule.VisibleCapsuleBounds().Contains(blank) &&
                ((UIElement)capsule.Content).InputHitTest(blank) == null;
            capsule.TransitionLayout(true);
            var first = capsule.MeasureForTaskbar(bar, dpi);
            win.UpdateLayout();
            var buttons = row.Children.OfType<System.Windows.Controls.Button>().ToArray();
            double X(int i) => buttons[i].TranslatePoint(new Point(), capsule).X * scale;
            double start = X(0), edge = X(2);
            bool fixedWidth = win.ActualWidth == windowWidth;
            capsule.AdvanceMotion(TimeSpan.FromMilliseconds(120));
            double mid = X(0);
            double midEdge = X(2);
            capsule.AdvanceMotion(TimeSpan.FromMilliseconds(120));
            var expanded = capsule.MeasureForTaskbar(bar, dpi);
            double end = X(0), endEdge = X(2);
            capsule.TransitionLayout(false);
            win.UpdateLayout();
            capsule.AdvanceMotion(TimeSpan.FromMilliseconds(100));
            double returning = X(0), returnEdge = X(2);
            capsule.AdvanceMotion(TimeSpan.FromMilliseconds(100));
            var last = capsule.MeasureForTaskbar(bar, dpi);
            win.UpdateLayout();
            bool ok = first == expanded && last == folded && first == folded && fixedWidth && transparent &&
                start > mid && mid > end && Math.Abs(start - foldedX * scale) <= 1 && Math.Abs(returning - mid) <= 1 &&
                Math.Abs(midEdge - edge) <= 1 && Math.Abs(endEdge - edge) <= 1 && Math.Abs(returnEdge - edge) <= 1;
            if (!ok) bad++;
            Console.WriteLine($"[capsule-direction/{scale}] front={start:F1}/{mid:F1}/{end:F1}/{returning:F1} " +
                $"rear={edge:F1}/{midEdge:F1}/{endEdge:F1}/{returnEdge:F1} fixedWidth={fixedWidth} transparent={transparent} {(ok ? "PASS" : "FAIL")}");
        }
        win.Close();
        return bad;
    }

    private static int CheckFullscreenSuppression()
    {
        // 使用屏幕外窗口的真实外框作为模拟显示器，检查客户区和外框的区别。
        double x = SystemParameters.VirtualScreenLeft - 3000;
        var framed = new Window { WindowStartupLocation = WindowStartupLocation.Manual, Left = x, Top = 0,
            Width = 640, Height = 360, ShowInTaskbar = false, ShowActivated = false };
        var stack = new CapsuleHost(new(), (_, _, _) => { }, () => { }, () => { });
        var capsule = stack.Capsule;
        bool CoversOwnBounds(Window window)
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (!UnmanagedMethods.GetWindowRect(hwnd, out var bounds)) throw new InvalidOperationException("Missing window bounds");
            return TaskbarInterop.IsFullscreenWindow(bounds, hwnd);
        }
        try
        {
            framed.Show();
            bool maximized = CoversOwnBounds(framed);
            var first = new DeviceReading { Name = "Mouse", Percent = 35, IsOnline = true };
            var second = new DeviceReading { Name = "Keyboard", Percent = 50, IsOnline = true };
            capsule.PrepareForRender([first, second], animate: true);
            stack.Show();
            stack.UpdateLayout();
            bool fullscreen = CoversOwnBounds(stack);
            capsule.TransitionLayout(true);
            capsule.AdvanceMotion(TimeSpan.FromMilliseconds(110));
            capsule.UpdateReadings([first, new DeviceReading { Name = "Keyboard", Percent = 9, IsOnline = true }]);
            capsule.HideForFullscreen();
            bool hidden = capsule.Visibility is Visibility.Hidden or Visibility.Collapsed && !capsule.IsVisible;
            stack.Hide();
            bool hiddenNotFullscreen = !CoversOwnBounds(stack);
            stack.Show();
            capsule.Visibility = Visibility.Visible;
            stack.UpdateLayout();
            var root = (DependencyObject)capsule.Content;
            bool restored = capsule.Visibility == Visibility.Visible && FindElements<System.Windows.Controls.Button>(root).Count == 1 &&
                FindElements<System.Windows.Controls.TextBlock>(root).Any(t => t.Text == "9%");
            bool ok = !maximized && fullscreen && hidden && hiddenNotFullscreen && restored;
            Console.WriteLine($"[fullscreen] framed={maximized} fullscreen={fullscreen} hidden={hidden} notFullscreen={hiddenNotFullscreen} restored={restored} {(ok ? "PASS" : "FAIL")}");
            return ok ? 0 : 1;
        }
        finally { stack.Close(); framed.Close(); }
    }

    private static int CheckCapsuleMotion(CapsuleHost win, System.Windows.Controls.StackPanel row,
        string outDir, string mode)
    {
        Render(win, Path.Combine(outDir, $"capsules_start_{mode}.png"), pumpDispatcher: false);
        var buttons = row.Children.OfType<System.Windows.Controls.Button>().ToArray();
        if (buttons.Length != 3) return 1;
        int bad = 0;
        double X(int index) => buttons[index].TranslatePoint(new Point(), row).X;
        double Opacity(int index) => ((UIElement)buttons[index].Content).Opacity;
        double width = win.ActualWidth;
        double margin = 3;
        double pitch = TaskbarCapsule.CapsulePitch;
        double stackPitch = TaskbarCapsule.StackPitch;
        double fixedEdgeX = margin + (buttons.Length - 1) * pitch;
        double displacement = fixedEdgeX - (margin + (buttons.Length - 1) * stackPitch);
        double startX = margin + displacement;
        double halfX = margin + displacement / 2;
        void Inspect(string step, double first)
        {
            if (row.Children.Count == 3 && buttons.Select((b, i) => ReferenceEquals(b, row.Children[i])).All(same => same) &&
                Math.Abs(X(0) - first) < 0.1 && Math.Abs(X(2) - fixedEdgeX) < 0.1 &&
                Math.Abs(X(1) - (first + fixedEdgeX) / 2) < 0.1 &&
                buttons.All(b => b.Opacity == 1) && Opacity(0) == 1 && win.ActualWidth == width) return;
            bad++;
            Console.WriteLine($"[capsule-motion/{mode}] {step} expected left {first}, positions {X(0)}, {X(1)}, {X(2)}");
        }
        Inspect("start", startX);
        if (Opacity(1) != 0 || win.Capsule.VisibleCapsuleBounds().Contains(new Point(10, 16)) ||
            !win.Capsule.VisibleCapsuleBounds().Contains(new Point(startX + 9, 16)) ||
            System.Windows.Controls.Panel.GetZIndex(buttons[0]) <= System.Windows.Controls.Panel.GetZIndex(buttons[1])) bad++;
        win.Capsule.AdvanceMotion(TimeSpan.FromMilliseconds(120));
        Render(win, Path.Combine(outDir, $"capsules_mid_{mode}.png"), pumpDispatcher: false);
        Inspect("opening", halfX);
        if (Opacity(1) != 0) bad++;
        win.Capsule.TransitionLayout(false);
        Inspect("reverse", halfX);
        win.Capsule.AdvanceMotion(TimeSpan.FromMilliseconds(50));
        double reversing = X(0);
        if (reversing <= halfX || reversing >= startX) bad++;
        win.Capsule.TransitionLayout(true);
        Inspect("resume", reversing);
        win.Capsule.AdvanceMotion(TimeSpan.FromMilliseconds(60));
        Inspect("return", halfX);
        win.Capsule.AdvanceMotion(TimeSpan.FromMilliseconds(60));
        Render(win, Path.Combine(outDir, $"capsules_reveal_{mode}.png"), pumpDispatcher: false);
        double revealPitch = stackPitch + (pitch - stackPitch) * TaskbarCapsule.EaseTransitionProgress(0.75);
        if (Opacity(1) is <= 0 or >= 1 || Math.Abs(X(1) - X(0) - revealPitch) > 0.5)
        {
            bad++;
            Console.WriteLine($"[capsule-motion/{mode}] reveal opacity={Opacity(1):F3} pitch={X(1) - X(0):F3} expected={revealPitch:F3}");
        }
        win.Capsule.AdvanceMotion(TimeSpan.FromMilliseconds(59));
        var before = CaptureCapsulePixels(row);
        win.Capsule.AdvanceMotion(TimeSpan.FromMilliseconds(1));
        var final = CaptureCapsulePixels(row);
        win.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
        var settled = CaptureCapsulePixels(row);
        int delta = before.Zip(final, (a, b) => Math.Abs(a - b)).Max();
        bool stable = final.SequenceEqual(settled);
        if (delta > 4 || !stable) bad++;
        Console.WriteLine($"[capsule-end/{mode}] max channel delta={delta} stable={stable}");
        Inspect("expanded", 3);
        if (buttons.Any(b => !b.IsHitTestVisible) || Opacity(1) != 1) bad++;
        Console.WriteLine($"[capsule-motion/{mode}] fixed edge, reversal and content: {(bad == 0 ? "PASS" : "FAIL")}");
        return bad;
    }

    private static byte[] CaptureCapsulePixels(FrameworkElement row)
    {
        row.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(row.ActualWidth), (int)Math.Ceiling(row.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(row);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    private static int CheckRenderingClock(TaskbarCapsule win, System.Windows.Controls.StackPanel row, string mode)
    {
        var frame = new DispatcherFrame();
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timeout.Tick += (_, _) => frame.Continue = false;
        int opening = 0, closing = 0;
        bool folded = false, returning = false;
        void Observe(object? sender, EventArgs e)
        {
            if (row.Children[0] is System.Windows.Controls.Button button)
            {
                if (button.IsHitTestVisible)
                {
                    returning = true;
                    win.TransitionLayout(false);
                }
                else if (button.RenderTransform is TranslateTransform { X: > 0 and < 148 })
                {
                    if (returning) closing++;
                    else opening++;
                }
                return;
            }
            folded = row.Children[0] is System.Windows.Controls.Grid;
            frame.Continue = false;
        }
        win.TransitionLayout(true);
        CompositionTarget.Rendering += Observe;
        timeout.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timeout.Stop(); CompositionTarget.Rendering -= Observe; }
        Console.WriteLine($"[capsule-clock/{mode}] opening={opening} closing={closing} folded={folded}");
        return folded && opening > 0 && closing > 0 ? 0 : 1;
    }

    private static int CheckCapsuleBorderQuality(DependencyObject root, string tag)
    {
        var borders = FindElements<System.Windows.Controls.Border>(root)
            .Where(border => Math.Abs(border.CornerRadius.TopLeft - 16) < 0.01).ToList();
        int bad = 0;
        if (borders.Count == 0) return 1;
        foreach (var border in borders)
        {
            var thickness = border.BorderThickness;
            if (border.UseLayoutRounding || border.SnapsToDevicePixels ||
                Math.Abs(thickness.Left - 0.8) > 0.01 || Math.Abs(thickness.Top - 0.8) > 0.01 ||
                Math.Abs(thickness.Right - 0.8) > 0.01 || Math.Abs(thickness.Bottom - 0.8) > 0.01)
            {
                bad++;
            }
        }
        Console.WriteLine($"[capsule-borders/{tag}] {borders.Count} fractional-DIP antialiased outlines {(bad == 0 ? "PASS" : "FAIL")}");
        return bad;
    }

    private static int CheckCapsuleTextFits(DependencyObject root, string mode)
    {
        int bad = 0, count = 0;
        foreach (var value in FindElements<System.Windows.Controls.TextBlock>(root)
            .Where(t => t.Text == "100%" || t.Text == "78%"))
        {
            var content = (FrameworkElement)value.Parent;
            var text = value.TransformToAncestor(content).TransformBounds(new Rect(value.RenderSize));
            var surface = FindElements<System.Windows.Controls.Border>(root)
                .Single(b => b.TemplatedParent is System.Windows.Controls.Button && b.IsAncestorOf(content));
            var viewport = new Rect(surface.RenderSize);
            double measured = value.ActualWidth;
            var formatted = new FormattedText(value.Text, System.Globalization.CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight, new Typeface(value.FontFamily, value.FontStyle, value.FontWeight,
                value.FontStretch), value.FontSize, value.Foreground, VisualTreeHelper.GetDpi(value).PixelsPerDip);
            bool fits = surface.Padding.Left == 12 && surface.Padding.Right == 12 &&
                text.Right <= viewport.Right - 12 - 1.5 &&
                measured + 1.5 >= formatted.WidthIncludingTrailingWhitespace &&
                text.Top >= 0 && text.Bottom <= viewport.Bottom &&
                Math.Abs(value.FontSize - 14) < 0.01 &&
                TextOptions.GetTextFormattingMode(value) == TextFormattingMode.Display;
            if (!fits) bad++;
            Console.WriteLine($"[capsule-number/{mode}] {value.Text} glyph={formatted.WidthIncludingTrailingWhitespace:F1} " +
                $"text={measured:F1} rightPad={viewport.Right - text.Right:F1} size={value.FontSize:F0} " +
                $"mode={TextOptions.GetTextFormattingMode(value)} {(fits ? "PASS" : "FAIL")}");
            count++;
        }
        return count == 2 ? bad : 1;
    }

    private static int CheckCapsulesInsideTaskbar(string outDir)
    {
        int bad = 0;
        var win = new CapsuleHost(new(), (_, _, _) => { }, () => { }, () => { });
        var capsule = win.Capsule;
        capsule.PrepareForRender(new[] { new DeviceReading { Name = "PRO X Wireless", Percent = 12, IsOnline = true },
            new DeviceReading { Name = "ATK Z87", Percent = 80, IsOnline = true } });
        foreach (int barHeight in new[] { 32, 48, 72 })
        foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
        {
            var bar = new UnmanagedMethods.RECT { Left = 100, Top = 1080 - barHeight, Right = 1820, Bottom = 1080 };
            var size = capsule.MeasureForTaskbar(bar, new DpiScale(scale, scale));
            var point = TaskbarInterop.Place(bar, size.width, size.height, 1);
            if (size.width <= 0 || size.height <= 0 || point.x < bar.Left || point.x + size.width > bar.Right ||
                point.y < bar.Top || point.y + size.height > bar.Bottom)
            {
                bad++;
                Console.WriteLine($"[taskbar/inside] FAIL barHeight={barHeight} DPI={scale} capsule=({point.x},{point.y},{size.width},{size.height})");
            }
        }
        var viewport = FindElements<System.Windows.Controls.ScrollViewer>((DependencyObject)capsule.Content).Single();
        var row = (System.Windows.Controls.StackPanel)viewport.Content;
        FindElements<System.Windows.Controls.Grid>(row).Find(g => System.Windows.Automation.AutomationProperties.GetName(g) == "展开设备堆叠，共 2 台设备")?.RaiseEvent(
            new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
        var testBar = new UnmanagedMethods.RECT { Left = 0, Top = 1032, Right = 1920, Bottom = 1080 };
        var narrowArea = new UnmanagedMethods.RECT { Left = 1000, Top = 1032, Right = 1160, Bottom = 1080 };
        var narrowSize = capsule.MeasureForTaskbar(testBar, new DpiScale(1, 1), narrowArea);
        win.Width = narrowSize.width;
        var (_, _, narrowRoot, _) = Render(win, Path.Combine(outDir, "capsules_before_tray.png"));
        var narrowPoint = TaskbarInterop.Place(narrowArea, narrowSize.width, narrowSize.height, 1);
        if (narrowPoint.x + narrowSize.width > narrowArea.Right || viewport.ScrollableWidth <= 0 ||
            viewport.ActualWidth > narrowArea.Right - narrowArea.Left) bad++;
        capsule.CollapseForTest();
        // 读取真实底部任务栏矩形做同样检查；只测量，不创建屏幕内预览。
        if (TaskbarInterop.TryGetTaskbar(out var parent, out var actualBar, out _))
        {
            if (!TaskbarInterop.TryGetCapsuleArea(parent, actualBar, out var area, out var notification)) bad++;
            else
            {
                var size = capsule.MeasureForTaskbar(actualBar, new DpiScale(1.5, 1.5), area);
                var point = TaskbarInterop.Place(area, size.width, size.height, 1);
                var rect = new UnmanagedMethods.RECT { Left = point.x, Top = point.y, Right = point.x + size.width, Bottom = point.y + size.height };
                bool overlap = TaskbarInterop.Intersects(rect, notification);
                if (point.x < actualBar.Left || point.x + size.width > area.Right || point.y < actualBar.Top ||
                    point.y + size.height > actualBar.Bottom || overlap) bad++;
                Console.WriteLine($"[taskbar/native] tray=({notification.Left},{notification.Top})-({notification.Right},{notification.Bottom}) capsule=({point.x},{point.y},{size.width},{size.height}) overlap={overlap}");
            }
        }
        else Console.WriteLine("[taskbar/native] taskbar hidden; synthetic geometry checks only");
        win.Close();
        Console.WriteLine($"[taskbar/inside] compact height and DPI 100–200%: {(bad == 0 ? "PASS" : "FAIL")}");
        return bad;
    }

    private static int CheckTaskbarChild()
    {
        // 用两个离屏父窗口模拟任务栏销毁与重建，验证真正的 Win32 父子关系和客户区坐标。
        using var capsule = new TaskbarCapsule(new(), (_, _, _) => { }, () => { }, () => { });
        capsule.PrepareForRender([new DeviceReading { Name = "Mouse", Percent = 42, IsOnline = true }]);
        for (int pass = 0; pass < 2; pass++)
        {
            var bar = new Window { Width = 640, Height = 80, ShowActivated = false, ShowInTaskbar = false,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = SystemParameters.VirtualScreenLeft - 2000, Top = 0 };
            bar.Show();
            try
            {
                var parent = new System.Windows.Interop.WindowInteropHelper(bar).Handle;
                var origin = bar.PointToScreen(new Point(32, 8));
                int x = (int)origin.X, y = (int)origin.Y;
                capsule.ApplyPlacement(parent, (x, y, 200, 48));
                if (PresentationSource.FromVisual(capsule) is not System.Windows.Interop.HwndSource source)
                {
                    Console.WriteLine($"[taskbar/child] pass={pass} missing native child FAIL");
                    return 1;
                }
                var child = source.Handle;
                int style = UnmanagedMethods.GetWindowLong(child, UnmanagedMethods.GWL_STYLE);
                int extended = UnmanagedMethods.GetWindowLong(child, -20);
                bool ok = TaskbarInterop.IsChildOf(child, parent) && (style & 0x40000000) != 0 &&
                    (style & 0x80000000) == 0 && (extended & 0x00000008) == 0 &&
                    UnmanagedMethods.GetWindowRect(child, out var rect) && rect.Left == x && rect.Top == y &&
                    rect.Right == x + 200 && rect.Bottom == y + 48;
                Console.WriteLine($"[taskbar/child] pass={pass} style={style:X8} ex={extended:X8} {(ok ? "PASS" : "FAIL")}");
                if (!ok) return 1;
                if (pass == 1)
                {
                    capsule.Dispose();
                    if (TaskbarInterop.IsWindow(child)) return 1;
                }
            }
            finally { bar.Close(); }
        }
        return 0;
    }

    private static int ShotDeviceBubbles(string outDir)
    {
        int bad = 0;
        var readings = new List<DeviceReading>
        {
            new() { Key = "mouse:1", Name = "PRO X Wireless", Kind = DeviceKind.Mouse, Percent = 18, IsOnline = true },
            new() { Key = "mouse:2", Name = "PRO X Wireless", Kind = DeviceKind.Mouse, Percent = 66, IsOnline = true },
            new() { Key = "keyboard:1", Name = "ATK Z87", Kind = DeviceKind.Keyboard, Percent = 100, IsOnline = true, IsCharging = true },
            new() { Key = "headset:1", Name = "MCHOSE V9 PRO", Kind = DeviceKind.Headset, Percent = -1, IsOnline = false }
        };
        foreach (string mode in new[] { "light", "dark" })
        {
            ThemeService.SetThemeMode(mode);
            DeviceCardWindow? bubble = null;
            var capsules = new CapsuleHost(new(), (reading, _, _) => bubble = new DeviceCardWindow(reading, () => { }),
                () => { }, () => { });
            capsules.Capsule.PrepareForRender(readings);
            ((UIElement)capsules.Capsule.Content).Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            capsules.Width = ((FrameworkElement)capsules.Capsule.Content).DesiredSize.Width;
            var (_, _, folded, _) = Render(capsules, Path.Combine(outDir, $"device_buttons_{mode}.png"));
            FindElements<System.Windows.Controls.Grid>(folded).Find(g => System.Windows.Automation.AutomationProperties.GetName(g) == "展开设备堆叠，共 4 台设备")?.RaiseEvent(
                new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
                    { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
            var (_, _, expanded, _) = Render(capsules, Path.Combine(outDir, $"device_buttons_expanded_{mode}.png"));
            int index = 0;
            foreach (var button in FindElements<System.Windows.Controls.Button>(expanded).Where(b => b.Tag is string))
            {
                var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                if (!capsules.Capsule.IsDeviceCapsuleAt(center) || capsules.Capsule.IsDeviceCapsuleAt(
                    button.PointToScreen(new Point(button.ActualWidth + 2, button.ActualHeight / 2)))) bad++;
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                var reading = readings.Single(r => DeviceCardWindow.GetDeviceKey(r) == button.Tag as string);
                if (bubble == null || bubble.DeviceKey != reading.Key) { bad++; continue; }
                bubble.UpdateData(readings);
                var (_, texts, root, _) = Render(bubble, Path.Combine(outDir, $"device_bubble_{index}_{mode}.png"));
                if (!texts.Contains(reading.Name) || texts.Contains("设备详情") ||
                    !texts.Contains("近 24 小时电量") || FindElements<System.Windows.Controls.Expander>(root).Count != 0) bad++;
                foreach (var other in readings.Where(r => r.Key != reading.Key))
                {
                    if (other.Name != reading.Name && texts.Contains(other.Name)) bad++;
                    if (other.Percent >= 0 && texts.Contains($"{other.Percent}%")) bad++;
                }
                var changed = new DeviceReading { Key = reading.Key, Name = reading.Name, Kind = reading.Kind,
                    IsOnline = true, Percent = 42 };
                bubble.UpdateData(readings.Where(r => r.Key != reading.Key).Append(changed).ToList());
                var (_, changedTexts, changedRoot, _) = Render(bubble, Path.Combine(outDir, $"device_bubble_updated_{index}_{mode}.png"));
                if (!changedTexts.Contains("42%") || !changedTexts.Contains("近 24 小时电量") ||
                    FindElements<System.Windows.Controls.Expander>(changedRoot).Count != 0) bad++;
                bubble.UpdateData(readings.Where(r => r.Key != reading.Key).ToList());
                var (_, missingTexts, _, _) = Render(bubble, Path.Combine(outDir, $"device_bubble_offline_{index}_{mode}.png"));
                if (!missingTexts.Contains(reading.Name) || !missingTexts.Contains("--%") ||
                    missingTexts.Contains("66%") || missingTexts.Contains("100%")) bad++;
                bubble.UpdateData(readings);
                var (_, returnedTexts, _, _) = Render(bubble, Path.Combine(outDir, $"device_bubble_returned_{index}_{mode}.png"));
                if (!returnedTexts.Contains(reading.Percent >= 0 ? $"{reading.Percent}%" : "--%")) bad++;
                bubble.Close();
                bubble = null;
                index++;
            }
            if (index != readings.Count) bad++;
            capsules.Close();
            Console.WriteLine($"[device-bubbles/{mode}] selected device, duplicate names, refresh, offline and reconnect: {(bad == 0 ? "PASS" : "FAIL")}");
        }
        return bad;
    }

    private static int CheckBubbleSlide()
    {
        var mouse = new DeviceReading { Key = "mouse", Name = "Mouse", Percent = 18, IsOnline = true };
        var keyboard = new DeviceReading { Key = "keyboard", Name = "Keyboard", Percent = 65, IsOnline = true,
            Analysis = new BatteryAnalysis { RatePerHour = 1.2, MinPercent = 65, MaxPercent = 88,
                Hours = Enumerable.Range(0, 24).Select(i => new BatteryHour(DateTimeOffset.Now.AddHours(i - 23), 88 - i, true)).ToList() } };
        var capsule = new Point(100, 0);
        var card = new DeviceCardWindow(mouse, () => { }, () => { })
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Opacity = 0, Topmost = false,
            IsHitTestVisible = false, IsDeviceCapsuleAt = point => point == capsule
        };
        int errors = 0, right = 0, left = 0, hidden = 0, growing = 0, shrinking = 0, intermediateBars = 0;
        void Fail(string message)
        {
            errors++;
            Console.WriteLine($"[bubble-morph] {message}, bounds={card.Left},{card.Top} {card.ActualWidth}x{card.ActualHeight}");
        }
        try
        {
            card.Show();
            card.Dispatcher.Invoke(() => { }, DispatcherPriority.Loaded);
            var hwnd = new System.Windows.Interop.WindowInteropHelper(card).Handle;
            var scale = VisualTreeHelper.GetDpi(card).DpiScaleX;
            double origin = SystemParameters.WorkArea.Left + 32;
            double x = (origin + card.Width / 2) * scale;
            card.Left = origin;
            double bottom = card.Top + card.ActualHeight;
            double initialHeight = card.ActualHeight;
            card.IsVisibleChanged += (_, _) => { if (!card.IsVisible) hidden++; };
            card.HandleOutsidePress(capsule);
            if (!card.IsVisible) errors++;
            card.ShowReading(keyboard, x + 172 * scale, 0, true);
            var frame = new DispatcherFrame();
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            timeout.Tick += (_, _) => { Fail("timeout"); frame.Continue = false; };
            bool reversed = false;
            double previous = origin;
            double previousHeight = initialHeight;
            void Observe(object? sender, EventArgs args)
            {
                if (!UnmanagedMethods.GetWindowRect(hwnd, out var rect)) errors++;
                double current = rect.Left / scale;
                double height = (rect.Bottom - rect.Top) / scale;
                if (Math.Abs(rect.Bottom / scale - bottom) > 1.1) Fail($"native bottom {rect.Bottom / scale} expected {bottom}");
                if (reversed ? height > previousHeight + 1 : height < previousHeight - 1) Fail($"unexpected height {previousHeight}->{height}");
                if (height > previousHeight + 0.1) growing++;
                if (height < previousHeight - 0.1) shrinking++;
                previousHeight = height;
                var bars = FindElements<DeviceCardWidgets.BatteryBar>((DependencyObject)card.Content);
                if (bars.Any(b => b.Child is FrameworkElement fill && fill.ActualWidth > b.ActualWidth * 0.19 &&
                    fill.ActualWidth < b.ActualWidth * 0.64)) intermediateBars++;
                if (Math.Abs(card.Top + card.ActualHeight - bottom) > 1.1 || !card.IsVisible) Fail($"layout bottom expected {bottom}");
                if (reversed ? current > previous + 1 : current < previous - 1) Fail($"unexpected X {previous}->{current}");
                if (current > previous + 0.1) right++;
                if (current < previous - 0.1) left++;
                previous = current;
                if (!reversed && current > origin + 65)
                {
                    if (!card.IsSwitchAnimating || card.DeviceKey != keyboard.Key) Fail("unexpected destination");
                    double ModelOpacity(string name) => FindElements<System.Windows.Controls.TextBlock>((DependencyObject)card.Content)
                        .Single(t => t.Text == name).Opacity;
                    double mouseOpacity = ModelOpacity(mouse.Name);
                    double keyboardOpacity = ModelOpacity(keyboard.Name);
                    card.ShowReading(mouse, x, 0, true);
                    card.UpdateData(new() { keyboard, mouse });
                    if (Math.Abs(ModelOpacity(mouse.Name) - mouseOpacity) > 0.01 ||
                        Math.Abs(ModelOpacity(keyboard.Name) - keyboardOpacity) > 0.01) Fail("opacity jumped on reversal");
                    if (!UnmanagedMethods.GetWindowRect(hwnd, out var interrupted) ||
                        interrupted.Left != rect.Left || interrupted.Top != rect.Top || interrupted.Bottom != rect.Bottom)
                        Fail($"interrupted at x={current} height={height}");
                    reversed = true;
                }
                if (!card.IsSwitchAnimating) frame.Continue = false;
            }
            CompositionTarget.Rendering += Observe;
            timeout.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timeout.Stop(); CompositionTarget.Rendering -= Observe; }
            if (right < 2 || left < 2 || growing < 2 || shrinking < 2 || intermediateBars < 2 || hidden != 0 ||
                card.DeviceKey != mouse.Key || Math.Abs(card.Left - origin) > 1 || card.IsSwitchAnimating ||
                Math.Abs(card.ActualHeight - initialHeight) > 1 || card.SizeToContent != SizeToContent.Height) Fail("reversal");

            // 锚点因屏幕边缘限制而重合时，仍应完成高度过渡，结束后只留下新设备。
            card.ShowReading(keyboard, x, 0, true);
            if (!card.IsSwitchAnimating) Fail("same-anchor switch did not start");
            frame = new DispatcherFrame();
            int sizes = 0;
            void CheckHeight(object? sender, EventArgs args)
            {
                if (Math.Abs(card.Left - origin) > 1.1 || Math.Abs(card.Top + card.ActualHeight - bottom) > 1.1) Fail("anchor moved");
                if (card.ActualHeight > initialHeight + 5 && card.ActualHeight < initialHeight + 100) sizes++;
                if (!card.IsSwitchAnimating) frame.Continue = false;
            }
            CompositionTarget.Rendering += CheckHeight;
            timeout.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timeout.Stop(); CompositionTarget.Rendering -= CheckHeight; }
            card.UpdateLayout();
            var labels = new List<string>();
            Collect((DependencyObject)card.Content, labels);
            if (sizes < 2 || card.ActualHeight < initialHeight + 100 || labels.Contains(mouse.Name) ||
                !labels.Contains(keyboard.Name) || !labels.Contains("65%") || !labels.Contains("预测置信度")) Fail("new content");
            Console.WriteLine($"[bubble-morph] height={initialHeight:F0}->{card.ActualHeight:F0} growing={growing} shrinking={shrinking} bars={intermediateBars} same-anchor={sizes} errors={errors}");
            card.ShowReading(mouse, x, 0, false);
            card.ShowReading(keyboard, x + 86 * scale, 0, false);
            if (card.IsSwitchAnimating || Math.Abs(card.Left - origin - 86) > 1) errors++;
            card.ShowReading(mouse, x, 0, true);
            card.HandleOutsidePress(new Point(0, 0));
            if (card.IsVisible || card.IsSwitchAnimating) errors++;
            card.ShowReading(mouse, x, 0, true);
            if (!card.IsVisible || card.IsSwitchAnimating) errors++;
            card.ShowReading(mouse, x, 0, true);
            if (card.IsVisible) errors++;
        }
        finally { card.Close(); }
        Console.WriteLine($"[bubble-slide] right={right} left={left} errors={errors}");
        return errors;
    }

    private static int CheckRapidBubbleClicks()
    {
        var device = new DeviceReading { Key = "fixture:mouse", Name = "Test", Percent = 52, IsOnline = true };
        var ui = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        using var releaseReader = new ManualResetEventSlim();
        int reads = 0, publishes = 0, nested = 0, errors = 0;
        using var refresh = new DeviceRefresh(results =>
        {
            publishes++;
            if (!ui.CheckAccess() || results.Single() != device) errors++;
            frame.Continue = false;
        }, () =>
        {
            Interlocked.Increment(ref reads);
            if (ui.CheckAccess() || !releaseReader.Wait(5000)) Interlocked.Increment(ref errors);
            return new() { device };
        });
        // 创建真实 HWND，在 Show 返回前再次请求开窗。透明且不激活，不占用桌面输入。
        var card = new DeviceCardWindow(device, () => { }, refresh.Request)
        { WindowStyle = WindowStyle.None, AllowsTransparency = true, Opacity = 0, IsHitTestVisible = false, Topmost = false };
        card.SourceInitialized += (_, _) =>
        {
            for (int i = 0; i < 10; i++) { nested++; card.ToggleNear(50, 50); }
        };
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timeout.Tick += (_, _) => { errors++; frame.Continue = false; };
        try
        {
            refresh.Request();
            for (int i = 0; i < 100; i++)
            {
                card.ToggleNear(50, 50);
                if (card.IsVisible != (i % 2 == 0)) errors++;
                var button = FindElements<System.Windows.Controls.Button>((DependencyObject)card.Content)
                    .Single(b => b.ToolTip as string == "立即刷新");
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
            releaseReader.Set();
            timeout.Start();
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            releaseReader.Set();
            timeout.Stop();
            card.Close();
        }
        if (nested != 10 || reads != 1 || publishes != 1) errors++;
        Console.WriteLine($"[rapid-click] toggles=100 nested={nested} reads={reads} published={publishes} errors={errors}");
        return errors;
    }

    private static int CheckRefreshRecovery()
    {
        var frame = new DispatcherFrame();
        var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        timeout.Tick += (_, _) => frame.Continue = false;
        var snapshots = new List<DeviceReading>();
        int reads = 0;
        var elapsed = new System.Diagnostics.Stopwatch();
        using var refresh = new DeviceRefresh(results =>
        {
            if (results.Count != 1) { frame.Continue = false; return; }
            snapshots.Add(results[0]);
            if (snapshots.Count == 2) elapsed.Start();
            if (snapshots.Count == 3) frame.Continue = false;
        }, () => Interlocked.Increment(ref reads) switch
        {
            1 => [new() { Key = "mouse", Percent = 42, IsOnline = true }],
            2 => [],
            _ => [new() { Key = "mouse", Percent = 41, IsOnline = true }]
        });
        refresh.Poll();
        for (int i = 0; i < 40; i++) { refresh.DeviceChanged(); refresh.Poll(); refresh.Request(); }
        timeout.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timeout.Stop(); }
        bool ok = reads == 3 && snapshots is [{ Percent: 42 }, { IsRetrying: true, DisplayPercent: 42, Percent: -1 },
            { Percent: 41, IsOnline: true }] && elapsed.ElapsedMilliseconds >= 1800;
        Console.WriteLine($"[refresh-recovery] reads={reads} snapshots={snapshots.Count} retry={elapsed.ElapsedMilliseconds}ms ok={ok}");
        return ok ? 0 : 1;
    }

    private static int CheckRangeResize(DeviceCardWindow card, Action<string> selectRange)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(card).Handle;
        if (!UnmanagedMethods.GetWindowRect(hwnd, out var start)) return 1;
        int errors = 0;
        using var host = new CapsuleHost(new(), (_, _, _) => { }, () => { }, () => { }, card.ContainsScreenPoint);
        var capsule = host.Capsule;
        capsule.PrepareForRender([new() { Key = "mouse" }, new() { Key = "keyboard" }]);
        capsule.TransitionLayout(true);
        host.Show();
        host.UpdateLayout();
        var first = FindElements<System.Windows.Controls.Button>(capsule).First();
        var center = first.PointToScreen(new Point(first.ActualWidth / 2, first.ActualHeight / 2));
        if (!capsule.IsDeviceCapsuleAt(center)) errors++;

        void SwitchTo(string label)
        {
            var button = FindElements<System.Windows.Controls.Button>(card).Single(b => Equals(b.Content, label));
            var click = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
            capsule.HandleOutsidePress(click);
            selectRange(label);
            if (!capsule.IsDeviceCapsuleAt(center)) errors++;
        }

        int Top()
        {
            if (!UnmanagedMethods.GetWindowRect(hwnd, out var rect) || rect.Left != start.Left ||
                rect.Right != start.Right || Math.Abs(rect.Bottom - start.Bottom) > 1)
            {
                Console.WriteLine($"[range-anchor] expected=({start.Left},{start.Bottom}) got=({rect.Left},{rect.Bottom})");
                errors++;
            }
            return rect.Top;
        }

        int ResizeTo(string label)
        {
            int from = Top();
            SwitchTo(label);
            if (!SystemParameters.ClientAreaAnimation)
            {
                card.UpdateLayout();
                if (card.IsSwitchAnimating) errors++;
                return Top();
            }
            if (!card.IsSwitchAnimating || Top() != from)
            {
                Console.WriteLine($"[range-start] from={from} top={Top()} active={card.IsSwitchAnimating}");
                errors++;
            }
            // 使用实际 HWND，在等间隔的进度点核对位移，避免断言依赖机器帧率。
            var positions = new List<int>();
            for (int i = 1; i <= 4; i++)
            {
                card.ApplySwitchFrame(i / 4.0);
                positions.Add(Top());
            }
            card.UpdateLayout();
            int to = Top();
            Console.WriteLine($"[range-frames] {from} -> {string.Join(",",positions)} expected={to}");
            for (int i = 0; i < positions.Count; i++)
                if (Math.Abs(positions[i] - (from + (to - from) * (i + 1) / 4.0)) > 1) errors++;
            if (card.IsSwitchAnimating || card.SizeToContent != SizeToContent.Height) errors++;
            return to;
        }

        int daily = ResizeTo("近 30 天趋势");
        if (daily >= start.Top || Math.Abs(ResizeTo("近 24 小时电量") - start.Top) > 1) errors++;
        if (SystemParameters.ClientAreaAnimation)
        {
            SwitchTo("近 30 天趋势");
            card.ApplySwitchFrame(0.5);
            if (Math.Abs(Top() - (daily + start.Top) / 2.0) > 1) errors++;
            if (Math.Abs(ResizeTo("近 24 小时电量") - start.Top) > 1) errors++;
        }
        SwitchTo("近 30 天趋势");
        capsule.HandleOutsidePress(new Point(start.Left - 20, start.Bottom - 10));
        if (capsule.IsDeviceCapsuleAt(center)) errors++;
        Console.WriteLine($"[range-resize] height={start.Bottom - start.Top}->{start.Bottom - daily} errors={errors}");
        return errors;
    }

    private static int ShotAnalysis(string outDir)
    {
        var now = new DateTimeOffset(DateTime.Today.AddHours(18));
        var samples = Enumerable.Range(0, 73).Select(i => new BatterySample(now.AddHours(-6).AddMinutes(i * 5), 100 - i / 6, false)).ToList();
        var device = new DeviceReading { Name = "PRO X Wireless", Key = "fixture:mouse", Kind = DeviceKind.Mouse,
            Percent = 88, IsOnline = true };
        var history = new List<BatterySample>();
        for (int i = 29; i > 0; i--)
        {
            if (i is 21 or 10) continue;
            int high = 100 - (29 - i) % 7 * 12;
            var start = now.AddDays(-i).AddHours(-6);
            for (int j = 0; j <= 72; j++) history.Add(new(start.AddMinutes(5 * j), high - j / 6, false));
            if ((29 - i) % 7 == 6)
            {
                for (int j = 0; j <= 6; j++) history.Add(new(start.AddMinutes(365 + j * 5), high - 12 + j * 14, true));
                history.Add(new(start.AddMinutes(400), 100, false));
            }
        }
        history.AddRange(samples);
        device.Analysis = BatteryTimeline.Analyze(samples, device, now, BatteryTrend.Aggregate(history));
        var bluetooth = BluetoothBatteryProvider.ReadPairedAsync([new("paired-mouse", "Travel Mouse", true)],
            (_, _) => Task.FromResult<BluetoothBatteryProvider.Level?>(new(68, DeviceKind.Mouse)),
            CancellationToken.None).GetAwaiter().GetResult().Single();
        var percentages = samples.Select(s => s with { Percent = s.Percent - 20, Charging = null }).ToList();
        bluetooth.Analysis = BatteryTimeline.Analyze(percentages, bluetooth, now);
        int bad = 0;
        foreach (var mode in new[] { "light", "dark" })
        {
            ThemeService.SetThemeMode(mode);
            var bluetoothCard = new DeviceCardWindow(bluetooth, () => { });
            var (_, bleText, _, _) = Render(bluetoothCard, Path.Combine(outDir, $"bluetooth_{mode}.png"));
            bad += Check(bleText, "bluetooth/" + mode, ["蓝牙鼠标", "68%", "充电状态未知，预测暂停", "近 30 天趋势"]);
            if (bleText.Contains("放电速率") || bleText.Contains("预测置信度")) bad++;
            bluetoothCard.Close();
            var win = new DeviceCardWindow(device, () => { })
                { WindowStyle = WindowStyle.None, AllowsTransparency = true, Opacity = 0, IsHitTestVisible = false, Topmost = false };
            var (_, texts, root, _) = Render(win, Path.Combine(outDir, $"analysis_{mode}.png"));
            bad += Check(texts, "analysis/" + mode, new[] { "预计剩余使用", "放电速率", "预测置信度", "近 24 小时电量", "记录电量区间", "约 1 天 20 小时" });
            bad += ShotInformationTip(root, "最近充电", "充电后已记录放电 12 小时", Path.Combine(outDir, $"charge_{mode}.png"));
            bad += ShotInformationTip(root, "预测置信度", "电量下降 12%", Path.Combine(outDir, $"confidence_{mode}.png"));
            void SwitchTo(string label) => FindElements<System.Windows.Controls.Button>(root)
                .Single(button => Equals(button.Content, label)).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            bad += CheckRangeResize(win, SwitchTo);
            win.UpdateData([device]);
            win.ApplySwitchFrame(1);
            var (_, daily, dailyRoot, _) = Render(win, Path.Combine(outDir, $"trend_{mode}.png"));
            bad += Check(daily, "trend/" + mode, ["已记录 28 天", "日均耗电", "最低电量", "16%", "充电次数", "4 次", "典型续航", "约 2 天 2 小时"]);
            if (daily.Contains("记录电量区间") || FindElements<BatteryHistoryChart>(dailyRoot).Count != 1) bad++;
            win.UpdateData([]);
            var (_, sleeping, _, _) = Render(win, Path.Combine(outDir, $"trend_offline_{mode}.png"));
            bad += Check(sleeping, "trend-offline/" + mode, ["--%", "已记录 28 天", "设备已断开，暂停预测"]);
            var retry = new List<DeviceReading>();
            DevicePresence.Reconcile([device], retry, DateTime.Now);
            retry[0].Analysis = BatteryTimeline.Analyze(samples, retry[0], now, device.Analysis.Days);
            win.UpdateData(retry);
            win.ApplySwitchFrame(1);
            var (_, retrying, _, _) = Render(win, Path.Combine(outDir, $"trend_retry_{mode}.png"));
            bad += Check(retrying, "trend-retry/" + mode, ["88%", "正在重试", "上次读数", "等待读数，预测暂停", "已记录 28 天"]);
            if (retrying.Contains("放电速率") || retrying.Contains("--%")) bad++;
            SwitchTo("近 24 小时电量");
            win.UpdateData(new() { device });
            win.ApplySwitchFrame(1);
            if (FindElements<System.Windows.Controls.Expander>(win.Content as DependencyObject ?? win).Count != 0 ||
                !texts.Contains(device.Name)) bad++;
            var scroll = win.Content as System.Windows.Controls.ScrollViewer;
            if (scroll == null) bad++;
            else
            {
                scroll.MaxHeight = 240;
                win.UpdateLayout();
                var (_, compact, _, _) = Render(win, Path.Combine(outDir, $"analysis_compact_{mode}.png"));
                if (scroll.ScrollableHeight <= 0 || !compact.Contains("记录电量区间")) bad++;
                SwitchTo("近 30 天趋势");
                if (win.IsSwitchAnimating || scroll.VerticalScrollBarVisibility != System.Windows.Controls.ScrollBarVisibility.Auto) bad++;
                scroll.ScrollToBottom();
            }
            win.Close();
        }
        return bad;
    }

    private static int ShotCard(string outDir)
    {
        var readings = DeviceReader.ReadAll();

        int bad = 0;
        foreach (var (mode, tag) in new[] { ("light", "light"), ("dark", "dark") })
        {
            ThemeService.SetThemeMode(mode);
            int index = 0;
            foreach (var reading in readings.Cast<DeviceReading?>().DefaultIfEmpty())
            {
                var selected = reading == null ? new List<DeviceReading>() : new List<DeviceReading> { reading };
                var win = new DeviceCardWindow(reading, () => { });
                string path = Path.Combine(outDir, index++ == 0 ? $"card_{tag}.png" : $"card_{index}_{tag}.png");
                var (bytes, texts, root, bmp) = Render(win, path);

                Console.WriteLine($"[card/{tag}] {path}  {bytes} bytes");
                if (reading != null) bad += Check(texts, tag, new[] { reading.Name, "近 24 小时电量" });
                else bad += Check(texts, tag, new[] { "设备详情" });
                bad += CheckCardContent(texts, selected, tag);
                bad += CheckAbsent(texts, tag, new[]
                {
                    "来源",
                    "唤醒设备后点",
                    "低电量提醒",
                    // 底部按钮已按要求移除：刷新改为标题栏图标，关闭改为点击外侧
                    "立即刷新",
                    "关闭",
                });
                bad += CheckCardIcons(root, tag);
                bad += CheckChargeBoltVisible(root, bmp, selected, tag);
                win.Close();
            }
        }
        return bad;
    }

    /// <summary>
    /// 休眠设备的卡片：大号数字保持「--%」，第二行小字给出睡前电量。
    ///
    /// 为什么必须单独造合成读数：真机驱动 <see cref="ShotCard"/> 时三台设备
    /// 通常都在线，休眠分支根本不会被渲染，那条路径就永远没有覆盖。
    ///
    /// 用户需求（逐字）：「设备休眠的时候增加小字显示休眠之前的最后一次电量」。
    /// 这里同时守住两条容易互相打架的约束：
    ///   1) 小字必须出现（否则需求没实现）；
    ///   2) 大号数字必须仍是不含数字的「--%」—— 若被历史值顶替成「77%」，
    ///      用户会以为设备现在还有那么多电，比不显示更糟。
    /// </summary>
    private static int ShotSleepingCard(string outDir)
    {

        var readings = new List<DeviceReading>
        {
            // 有记忆：应显示「上次 77% · N 小时前」
            new()
            {
                Name = "PRO X Wireless",
                Key = "logitech:PRO X Wireless",
                Kind = DeviceKind.Mouse,
                Source = "HID++",
                Percent = -1,
                IsOnline = false,
                Reason = OfflineReason.Sleeping,
                LastKnownPercent = 77,
                LastKnownAt = DateTime.Now.AddHours(-2),
            },
            // 无记忆：第二行必须留空，不能编造数字
            new()
            {
                Name = "MCHOSE V9 PRO",
                Key = "mchose:none",
                Kind = DeviceKind.Headset,
                Source = "迈从",
                Percent = -1,
                IsOnline = false,
                Reason = OfflineReason.Sleeping,
            },
        };

        int bad = 0;
        foreach (var (mode, tag) in new[] { ("light", "sleep-light"), ("dark", "sleep-dark") })
        {
            ThemeService.SetThemeMode(mode);
            var win = new DeviceCardWindow(readings[0], () => { });
            win.UpdateData(readings);
            string path = Path.Combine(outDir, $"card_{tag}.png");
            var (bytes, texts, _, _) = Render(win, path);

            Console.WriteLine($"[card/{tag}] {path}  {bytes} bytes");

            bad += Check(texts, tag, new[] { "PRO X Wireless" });
            if (texts.Contains("设备详情")) bad++;
            if (texts.Contains("MCHOSE V9 PRO")) bad++;

            // 小字本体：允许时间档位不同，但「上次 77%」必须原样出现
            if (!texts.Exists(t => t.Contains("上次 77%", StringComparison.Ordinal)))
            {
                Console.WriteLine($"  !! [{tag}] 休眠设备未显示休眠前电量小字（期望含「上次 77%」）");
                bad++;
            }
            else
            {
                Console.WriteLine($"  [{tag}] 休眠前电量小字 "
                    + texts.Find(t => t.Contains("上次 77%", StringComparison.Ordinal)));
            }

            // 大号数字必须仍是 --%：历史值不得冒充当前读数
            if (!texts.Exists(t => t.Contains("--%", StringComparison.Ordinal)))
            {
                Console.WriteLine($"  !! [{tag}] 休眠设备缺少「--%」（当前读数被历史值顶替了？）");
                bad++;
            }
            if (texts.Exists(t => t.Trim() == "77%"))
            {
                Console.WriteLine($"  !! [{tag}] 休眠设备的大号数字显示成了 77%（应用 --%）");
                bad++;
            }

            // 无记忆的设备不得凭空出现历史小字
            if (texts.Exists(t => t.Contains("上次 0%", StringComparison.Ordinal)))
            {
                Console.WriteLine($"  !! [{tag}] 无记忆设备凭空显示了历史电量");
                bad++;
            }

            win.Close();
            var noHistory = new DeviceCardWindow(readings[1], () => { });
            var (_, noHistoryTexts, _, _) = Render(noHistory, Path.Combine(outDir, $"card_no_history_{tag}.png"));
            if (!noHistoryTexts.Contains("MCHOSE V9 PRO") || noHistoryTexts.Contains("PRO X Wireless") ||
                noHistoryTexts.Any(t => t.Contains("上次", StringComparison.Ordinal))) bad++;
            noHistory.Close();
        }
        return bad;
    }

    /// <summary>
    /// 「休眠前最后一次电量」文案的纯逻辑自检。
    ///
    /// 使用 <see cref="BatteryHistoryText"/> 的共享实现与合成数据，
    /// 断言不依赖任何窗口或真机状态，纯字符串比较。
    /// </summary>
    private static int CheckHistoryText()
    {
        int bad = 0;
        var now = new DateTime(2026, 3, 14, 12, 0, 0, DateTimeKind.Local);

        void Expect(string what, string actual, string expected)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                Console.WriteLine($"  !! [history] {what} 期望「{expected}」，实际「{actual}」");
                bad++;
            }
        }

        // 时间档位：刚刚 / 分钟 / 小时 / 天
        Expect("同一时刻", BatteryHistoryText.FormatAge(now, now), "刚刚");
        Expect("30 秒前", BatteryHistoryText.FormatAge(now.AddSeconds(-30), now), "刚刚");
        Expect("5 分钟前", BatteryHistoryText.FormatAge(now.AddMinutes(-5), now), "5 分钟前");
        Expect("59 分钟前", BatteryHistoryText.FormatAge(now.AddMinutes(-59), now), "59 分钟前");
        Expect("2 小时前", BatteryHistoryText.FormatAge(now.AddHours(-2), now), "2 小时前");
        Expect("23 小时前", BatteryHistoryText.FormatAge(now.AddHours(-23), now), "23 小时前");
        Expect("3 天前", BatteryHistoryText.FormatAge(now.AddDays(-3), now), "3 天前");

        // 时钟回拨：差值变负数时不得出现「-1 分钟前」
        Expect("未来时间", BatteryHistoryText.FormatAge(now.AddMinutes(10), now), "刚刚");

        // Describe 的两条分支
        Expect("带时间", BatteryHistoryText.Describe(77, now.AddHours(-2), now), "上次 77% · 2 小时前");
        Expect("无时间", BatteryHistoryText.Describe(42, null, now), "上次 42%");

        // HasLastKnown：三个条件缺一不可。
        // 注意判定内部会拿真实当前时间比有效期，所以这里的时间必须相对
        // DateTime.Now 构造 —— 用固定日期的话过几个月这条用例会自己失效。
        DateTime realNow = DateTime.Now;
        bool H(int percent, int last, DateTime? at) =>
            BatteryHistoryText.HasLastKnown(percent, last, at);

        if (!H(-1, 77, realNow.AddHours(-1)))
        {
            Console.WriteLine("  !! [history] 读不到且有记忆时应为 true");
            bad++;
        }
        // StaleGrace 窗口内 IsConnected 仍为 true，但本轮就是没读到数 ——
        // 这时必须照常给睡前电量，否则设备刚睡着的几分钟卡片会莫名留白。
        if (!H(-1, 77, realNow.AddHours(-1)))
        {
            Console.WriteLine("  !! [history] 容忍窗口内（IsConnected 尚为 true）也应显示睡前电量");
            bad++;
        }
        if (H(-1, -1, realNow.AddHours(-1)))
        {
            Console.WriteLine("  !! [history] 无记忆时不得凭空显示");
            bad++;
        }
        if (H(-1, 77, null))
        {
            Console.WriteLine("  !! [history] 缺时间时不得显示（无法说明多久之前）");
            bad++;
        }
        if (H(50, 77, realNow.AddHours(-1)))
        {
            Console.WriteLine("  !! [history] 有当前读数时不得用小字顶替");
            bad++;
        }
        if (H(-1, 77, realNow.AddDays(-31)))
        {
            Console.WriteLine("  !! [history] 超过 30 天的记忆必须失效");
            bad++;
        }

        // 记忆的有效期
        if (!BatteryHistoryText.IsFresh(now.AddDays(-29), now))
        {
            Console.WriteLine("  !! [history] 29 天前的记忆应仍在有效期内");
            bad++;
        }
        if (BatteryHistoryText.IsFresh(now.AddDays(-31), now))
        {
            Console.WriteLine("  !! [history] 超过 30 天的记忆必须失效");
            bad++;
        }

        // 第二行副文案：有记忆给「上次 X%」，没记忆必须留空 —— 不得出现
        // 「电量等级 · 已休眠」这类会让人误以为是刚读到状态的兜底。
        Expect("读不到有记忆",
            BatteryHistoryText.OfflineSubtitle(-1, 77, realNow.AddHours(-2), realNow),
            "上次 77% · 2 小时前");
        Expect("读不到无记忆", BatteryHistoryText.OfflineSubtitle(-1, -1, null, realNow), "");
        Expect("有实时读数", BatteryHistoryText.OfflineSubtitle(77, -1, null, realNow), "");
        Expect("记忆已过期", BatteryHistoryText.OfflineSubtitle(-1, 77, realNow.AddDays(-31), realNow), "");

        if (bad == 0)
        {
            Console.WriteLine("[history] 休眠前电量文案自检通过 ✓");
        }
        return bad;
    }

    /// <summary>
    /// 托盘提示第三段（充放电状态）的纯逻辑自检。
    ///
    /// 充放电状态与电量档位分别显示，避免不同设备的提示混用两种含义。
    ///
    /// 断言不依赖窗口、不依赖真机，纯字符串比较。
    /// </summary>
    private static int CheckStatusText()
    {
        int bad = 0;

        void Expect(string what, string actual, string expected)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                Console.WriteLine($"  !! [status] {what} 期望「{expected}」，实际「{actual}」");
                bad++;
            }
        }

        // 三种基本状态
        Expect("充电",
            BatteryStatusText.For(online: true, chargeStateKnown: true, charging: true),
            "充电中");
        Expect("放电",
            BatteryStatusText.For(online: true, chargeStateKnown: true, charging: false),
            "放电中");
        Expect("离线",
            BatteryStatusText.For(online: false, chargeStateKnown: true, charging: true),
            BatteryStatusText.Sleeping);

        // 状态位未校准（迈从耳机）：既不谎称充电，也不反过来断言放电
        Expect("充电状态未知",
            BatteryStatusText.For(online: true, chargeStateKnown: false, charging: false),
            "充电状态未知");

        // 原生给的更详细信息要保留，不能被笼统的「充电中」抹平
        Expect("已充满原样保留",
            BatteryStatusText.For(true, true, charging: true, detail: "已充满"),
            "已充满");
        Expect("慢充原样保留",
            BatteryStatusText.For(true, true, charging: true, detail: "充电中（慢充）"),
            "充电中（慢充）");
        Expect("充电异常原样保留",
            BatteryStatusText.For(true, true, charging: true, detail: "充电异常"),
            "充电异常");

        // 原生状态位无法识别时给「未知 (0x12)」这种十六进制调试串，
        // 对用户是天书，必须收成「充电状态未知」。
        Expect("十六进制调试串",
            BatteryStatusText.For(true, true, charging: false, detail: "未知 (0x12)"),
            "充电状态未知");

        // 关键回归：电量档位词混进状态位置时不得原样透出。
        // 「充足」含「充」，若用 Contains("充") 判断会被当成状态词。
        Expect("档位词不得当状态显示",
            BatteryStatusText.For(true, true, charging: false, detail: "充足"),
            "放电中");
        Expect("档位词良好不得当状态显示",
            BatteryStatusText.For(true, true, charging: true, detail: "良好"),
            "充电中");

        // IsChargeWord 的前缀判定
        if (!BatteryStatusText.IsChargeWord("充电中") ||
            !BatteryStatusText.IsChargeWord("放电中") ||
            !BatteryStatusText.IsChargeWord("已充满"))
        {
            Console.WriteLine("  !! [status] 正常状态词应被判为状态词");
            bad++;
        }
        if (BatteryStatusText.IsChargeWord("充足") ||
            BatteryStatusText.IsChargeWord("良好") ||
            BatteryStatusText.IsChargeWord("一般"))
        {
            Console.WriteLine("  !! [status] 电量档位词不得被判为状态词");
            bad++;
        }

        // 离线优先于一切：设备都没应答，不该报任何充放电状态
        Expect("离线优先于详情",
            BatteryStatusText.For(online: false, chargeStateKnown: true, charging: true,
                                  detail: "充电中"),
            BatteryStatusText.Sleeping);

        // 使用共享状态文案。
        Expect("充电常量", BatteryStatusText.Charging, "充电中");
        Expect("放电常量", BatteryStatusText.Discharging, "放电中");
        Expect("未知常量", BatteryStatusText.ChargeUnknown, "充电状态未知");
        Expect("休眠常量", BatteryStatusText.Sleeping, "已休眠");

        // 托盘提示整行：名称  电量%  状态。
        // 使用共享格式函数，确保每台设备的提示结构一致。
        // 格式里用双空格分隔，与多品牌版原本的写法一致。
        Expect("在线行",
            BatteryStatusText.DeviceLine("PRO X Wireless", 73, true, true, false),
            "PRO X Wireless  73%  放电中");
        Expect("充电行",
            BatteryStatusText.DeviceLine("PRO X Wireless", 73, true, true, true),
            "PRO X Wireless  73%  充电中");
        Expect("离线行电量位置显示 --%",
            BatteryStatusText.DeviceLine("PRO X Wireless", -1, false, true, false),
            "PRO X Wireless  --%  已休眠");
        Expect("状态未知行",
            BatteryStatusText.DeviceLine("MCHOSE V9 PRO", 100, true, false, false),
            "MCHOSE V9 PRO  100%  充电状态未知");
        // 档位词不得泄进提示行 —— 这是用户报告的那个 bug 的整行回归
        Expect("档位词不泄进提示行",
            BatteryStatusText.DeviceLine("ATK Z87 Dongle", 72, true, true, false, "良好"),
            "ATK Z87 Dongle  72%  放电中");
        // 离线设备即使带着状态词，也只能说「已休眠」
        Expect("离线行不带状态词",
            BatteryStatusText.DeviceLine("PRO X Wireless", -1, false, true, false, "充电中"),
            "PRO X Wireless  --%  已休眠");

        // 原生行「冒号之后」的判定顺序。这段判定以前埋在 BatteryService 的
        // 解析循环里、没有任何断言覆盖 —— 而顺序写错不会报错，只会安静地
        // 说错话，所以在这里用合成字符串钉死每一条分支。
        CheckTail("完整行：放电中 · 良好", " 73% · 放电中 · 良好", "放电中", false, "良好");
        // 「已充满」里不含「充电」这个连续子串，若先判「充电」，
        // 插着线的鼠标就会被说成在放电 —— 这条是全表里最重要的一条。
        CheckTail("完整行：已充满", " 100% · 已充满 · 满", "已充满", false, "满");
        CheckTail("完整行：充电中", " 64% · 充电中", "充电中", true, "良好");
        CheckTail("完整行：慢充", " 64% · 充电中（慢充）", "充电中", true, "良好");
        // 原生状态位无法识别时给的是调试串；漏掉这条分支，
        // 状态词会停在初值「放电中」，界面替设备宣称在放电。
        CheckTail("完整行：状态位未知", " 50% · 未知 (0x12)", "未知", false, "良好");
        CheckTail("完整行：满（放电）", " 88% · 放电中 · 满", "放电中", false, "满");
        CheckTail("完整行：仅档位", " 88% · 良好", "放电中", false, "良好");
        CheckTail("完整行：什么都没有", " 88%", "放电中", false, "良好");
        // 「充满」优先于「满」：都是满，但插着线和没插线是两回事
        CheckTail("充满优先于满", " 100% · 已充满", "已充满", false, "满");

        if (bad == 0)
        {
            Console.WriteLine("[status] 充放电状态文案自检通过 ✓");
        }
        return bad;

        void CheckTail(string what, string tail, string status, bool charging, string level)
        {
            var got = BatteryStatusText.FromNativeTail(tail);
            if (got.StatusText != status || got.IsCharging != charging || got.LevelText != level)
            {
                Console.WriteLine($"  !! [status] {what} 期望「{status}/{charging}/{level}」，" +
                    $"实际「{got.StatusText}/{got.IsCharging}/{got.LevelText}」");
                bad++;
                return;
            }

            // 提示行必须与解析结果自洽：档位词不得因解析而泄进状态位。
            // 比的是状态**那一段**而不是子串包含 —— 档位「满」本来就是
            // 状态词「已充满」的一部分，用 Contains 会把它误判成泄漏。
            string line = BatteryStatusText.DeviceLine("PRO X Wireless", 73, true, true,
                                                       got.IsCharging, got.StatusText);
            int sep = line.LastIndexOf("  ", StringComparison.Ordinal);
            string slot = sep >= 0 ? line[(sep + 2)..] : line;
            if (slot == got.LevelText && !BatteryStatusText.IsChargeWord(got.LevelText))
            {
                Console.WriteLine($"  !! [status] {what} 档位词「{got.LevelText}」泄进了状态位：「{line}」");
                bad++;
            }
        }
    }

    /// <summary>卡片应展示选中设备的名称、电量与充电状态。</summary>
    private static int CheckCardContent(List<string> found, List<DeviceReading> readings,
                                        string tag)
    {
        int missing = 0;
        foreach (var r in readings)
        {
            bool hasName = found.Exists(t => t.Contains(r.Name, StringComparison.Ordinal));
            if (!hasName)
            {
                Console.WriteLine($"  !! [{tag}] 卡片缺少设备: {r.Name}");
                missing++;
            }

            string expect = r.Percent >= 0 ? $"{r.Percent}%" : "--%";
            bool hasPct = found.Exists(t => t.Contains(expect, StringComparison.Ordinal));
            if (!hasPct)
            {
                Console.WriteLine($"  !! [{tag}] 卡片缺少电量 {expect}（{r.Name}）");
                missing++;
            }

            // 充电状态未知的设备（迈从耳机：状态字节尚未校准）必须如实标注，
            // 且绝不能出现「正在充电」—— 那正是用户报告的 bug。
            if (r.IsOnline && !r.ChargeStateKnown)
            {
                if (!found.Exists(t => t.Contains("充电状态未知", StringComparison.Ordinal)))
                {
                    Console.WriteLine(
                        $"  !! [{tag}] {r.Name} 状态未知，卡片未显示「充电状态未知」");
                    missing++;
                }
                if (found.Exists(t => t.Contains("正在充电", StringComparison.Ordinal)))
                {
                    Console.WriteLine(
                        $"  !! [{tag}] {r.Name} 状态未知，卡片却显示「正在充电」");
                    missing++;
                }
            }
        }
        Console.WriteLine(
            $"  [{tag}] 卡片设备 {readings.Count - missing}/{readings.Count} 完整");
        return missing;
    }

    /// <summary>
    /// 把窗口视觉树离屏渲染并收集其中所有文本。
    /// 返回渲染字节数与文本集合，供调用方断言关键文案确实存在。
    /// </summary>
    private static (int bytes, List<string> texts, DependencyObject root,
                    RenderTargetBitmap bmp) Render(Window win, string path, bool pumpDispatcher = true, Brush? backdrop = null)
    {
        // 把窗口**移到所有显示器之外**再渲染。
        //
        // 为什么不用「摘出内容再离屏布局」：内容一旦与窗口脱离视觉树，
        // DynamicResource 就查不到窗口的 MergedDictionaries，
        // FluentToggleSwitchStyle 会静默失效、开关退化成系统默认复选框。
        // 那是宿主自己制造的假象 —— 真实应用里开关是正常的蓝色胶囊（用户截图可见）。
        //
        // 移到屏幕外则资源查找、样式应用、布局流程与真实运行**完全一致**，
        // 同时因为坐标在所有显示器左外侧，用户什么也看不到，不会打扰。
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.ShowInTaskbar = false;
        win.ShowActivated = false;
        double offscreenWidth = double.IsFinite(win.Width) ? win.Width : win.ActualWidth;
        if (!double.IsFinite(offscreenWidth) || offscreenWidth <= 0) offscreenWidth = 600;
        win.Left = SystemParameters.VirtualScreenLeft - offscreenWidth - 400;
        win.Top = SystemParameters.VirtualScreenTop - 400;

        win.Show();
        win.UpdateLayout();

        // 布局与动画要给调度器留出一次机会，否则拿到的是未完成状态
        if (pumpDispatcher) win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        win.UpdateLayout();

        int w = (int)Math.Ceiling(win.ActualWidth > 0 ? win.ActualWidth : win.Width);
        int h = (int)Math.Ceiling(win.ActualHeight > 0
            ? win.ActualHeight
            : win.DesiredSize.Height);
        if (h <= 0) h = 600;

        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);

        // 离屏渲染没有 DWM 亚克力，窗口透明底会渲染成透明，
        // 深色主题下就看不出「黑字」。先铺一层实色底再叠加窗口内容。
        var bg = new System.Windows.Media.DrawingVisual();
        using (var dc = bg.RenderOpen())
        {
            dc.DrawRectangle(backdrop ?? ThemeService.SolidSurfaceBrush, null, new Rect(0, 0, w, h));
        }
        bmp.Render(bg);

        if (win.Content is UIElement content)
        {
            bmp.Render(content);
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using (var fs = File.Create(path)) encoder.Save(fs);

        var texts = new List<string>();
        DependencyObject? root = win.Content as DependencyObject;
        if (root != null) Collect(root, texts);

        return ((int)new FileInfo(path).Length, texts, root ?? win, bmp);
    }

    private static void Collect(DependencyObject node, List<string> into)
    {
        if (node is System.Windows.Controls.TextBlock tb && !string.IsNullOrEmpty(tb.Text))
        {
            into.Add(tb.Text);
        }
        else if (node is System.Windows.Controls.ContentControl cc &&
                 cc.Content is string s && !string.IsNullOrEmpty(s))
        {
            into.Add(s);
        }

        int n = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < n; i++)
        {
            Collect(VisualTreeHelper.GetChild(node, i), into);
        }
    }

    /// <summary>
    /// 校验所有开关都是 Fluent 胶囊样式，而不是退化成系统默认方形复选框。
    ///
    /// 判据用布局后的实际宽度：胶囊开关整体宽 40px，而系统默认复选框只有约 13px。
    /// 这条断言能抓住「样式没被应用」和「Content 被模板丢弃」这两类静默失败 ——
    /// 它们都不会报错，只会让界面看起来空荡荡（用户实际遇到的就是这个）。
    /// </summary>
    private static int CheckToggleStyle(DependencyObject root, string tag)
    {
        var boxes = new List<System.Windows.Controls.CheckBox>();
        FindCheckBoxes(root, boxes);

        if (boxes.Count == 0)
        {
            Console.WriteLine($"  !! [{tag}] 没有找到任何开关");
            return 1;
        }

        int wrong = 0;
        foreach (var b in boxes)
        {
            if (b.ActualWidth < 30 || b.ActualHeight < 16)
            {
                Console.WriteLine(
                    $"  !! [{tag}] 开关未套用 Fluent 样式: {b.ActualWidth:F1}x{b.ActualHeight:F1}");
                wrong++;
            }
        }

        Console.WriteLine(
            $"  [{tag}] 开关样式 {boxes.Count - wrong}/{boxes.Count} 是 Fluent 胶囊");
        return wrong;
    }

    /// <summary>
    /// 断言开启状态的胶囊内部是**干净的单色蓝**，没有多余圆弧。
    ///
    /// 用户报过：「这个开关在开关里面看到莫名其妙的细的白色圆弧段」。
    /// 根因是同一个 Border 上同时画 1.5px 同色描边和填充，圆角内缘两层
    /// 抗锯齿覆盖率互相抵消（约 76%），底色从缝里透出来成一道浅弧 ——
    /// **开关尺寸、颜色、文案全部正常**，所以 CheckToggleStyle 抓不到。
    ///
    /// 这里直接读渲染像素：把描边最外 2px 和把手圆盘排除掉，剩下区域应当
    /// 只有一种亮度；出现明显偏亮（或偏暗）的孤岛即判失败。
    /// </summary>
    private static int CheckTogglePillFlat(DependencyObject root,
                                           RenderTargetBitmap bmp,
                                           string tag)
    {
        var content = root as FrameworkElement;
        if (content == null || content.ActualWidth <= 0)
        {
            Console.WriteLine($"  !! [{tag}] 无法定位渲染内容，开关平整度检查跳过");
            return 1;
        }

        var boxes = new List<System.Windows.Controls.CheckBox>();
        FindCheckBoxes(root, boxes);
        boxes = boxes.FindAll(b => b.IsChecked == true);
        if (boxes.Count == 0)
        {
            Console.WriteLine($"  [{tag}] 没有开启状态的开关，跳过平整度检查");
            return 0;
        }

        double scale = bmp.PixelWidth / content.ActualWidth;
        int bad = 0, checkedCount = 0;

        foreach (var box in boxes)
        {
            var fill = FindTemplateChild<System.Windows.Controls.Border>(box, "SwitchPillFill");
            if (fill == null || fill.ActualWidth <= 0 || fill.ActualHeight <= 0)
            {
                Console.WriteLine($"  !! [{tag}] 找不到胶囊填充层 SwitchPillFill");
                bad++;
                continue;
            }

            System.Windows.Point p;
            try
            {
                p = fill.TransformToAncestor(content)
                          .Transform(new System.Windows.Point(0, 0));
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            // 滚动区域外的控件仍在视觉树中，但其像素被裁切或由页脚覆盖。
            // 只检查完整可见的填充层；另在滚动到底部后覆盖其余开关。
            var fillBounds = new Rect(p, new Size(fill.ActualWidth, fill.ActualHeight));
            bool clipped = !new Rect(0, 0, content.ActualWidth, content.ActualHeight).Contains(fillBounds);
            for (DependencyObject? parent = VisualTreeHelper.GetParent(fill); parent != null && parent != content; parent = VisualTreeHelper.GetParent(parent))
            {
                if (parent is not System.Windows.Controls.ScrollContentPresenter viewport) continue;
                var viewportBounds = viewport.TransformToAncestor(content).TransformBounds(new Rect(0, 0, viewport.ActualWidth, viewport.ActualHeight));
                if (!viewportBounds.Contains(fillBounds)) clipped = true;
            }
            if (clipped) continue;

            int x0 = (int)Math.Round(p.X * scale);
            int y0 = (int)Math.Round(p.Y * scale);
            int w = (int)Math.Round(fill.ActualWidth * scale);
            int h = (int)Math.Round(fill.ActualHeight * scale);
            if (w < 8 || h < 8) { bad++; continue; }

            x0 = Math.Clamp(x0, 0, Math.Max(0, bmp.PixelWidth - 1));
            y0 = Math.Clamp(y0, 0, Math.Max(0, bmp.PixelHeight - 1));
            w = Math.Min(w, bmp.PixelWidth - x0);
            h = Math.Min(h, bmp.PixelHeight - y0);
            if (w < 8 || h < 8) { bad++; continue; }

            var px = new byte[w * h * 4];
            bmp.CopyPixels(new Int32Rect(x0, y0, w, h), px, w * 4, 0);

            double Luminance(int x, int y)
            {
                int i = (y * w + x) * 4;
                return 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
            }

            // 把手圆盘（含外沿抗锯齿）要排除，它本来就是亮色圆
            double kcx = 0, kcy = 0;
            int kn = 0;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (Luminance(x, y) > 200) { kcx += x; kcy += y; kn++; }
                }
            }
            if (kn > 0) { kcx /= kn; kcy /= kn; }
            double kr = Math.Max(w, h) * 0.55;   // 足够包住把手及其阴影

            // 只取内部：剥掉描边与圆角的抗锯齿带
            int inset = (int)Math.Ceiling(2.5 * scale);
            var vals = new List<double>();
            for (int y = inset; y < h - inset; y++)
            {
                for (int x = inset; x < w - inset; x++)
                {
                    if (kn > 0)
                    {
                        double dx = x - kcx, dy = y - kcy;
                        if (dx * dx + dy * dy <= kr * kr * 0.30) continue;
                    }
                    double l = Luminance(x, y);
                    if (l > 200) continue;        // 把手本体
                    vals.Add(l);
                }
            }
            if (vals.Count < 40) { bad++; continue; }

            vals.Sort();
            double body = vals[vals.Count / 2];   // 中位数就是蓝色本体
            // 双向统计：浅色主题下缝比本体亮，深色主题下比本体暗
            int outliers = 0;
            foreach (var l in vals)
            {
                if (Math.Abs(l - body) > 8) outliers++;
            }

            checkedCount++;
            // 实测（1:1 离屏渲染，浅色主题）：
            //   有缺陷的模板 inset=3 区域 158 像素里 13 个偏亮（8.2%）
            //   修复后的模板 164 像素里 0 个（0.0%）
            // 阈值取 1/16（6.25%），两侧都留出充裕余量。
            if (outliers * 16 > vals.Count)
            {
                Console.WriteLine(
                    $"  !! [{tag}] 胶囊内部有多余圆弧：{outliers}/{vals.Count} 个像素偏离本体 " +
                    $"超过 8（本体亮度 {body:F0}，范围 {vals[0]:F0}~{vals[vals.Count - 1]:F0}）");
                bad++;
            }
        }

        Console.WriteLine($"  [{tag}] 胶囊内部平整度 {checkedCount - bad}/{checkedCount} 通过");
        return bad;
    }

    private static T? FindTemplateChild<T>(System.Windows.Controls.Control control, string name)
        where T : class
    {
        if (control.Template == null) return null;
        return control.Template.FindName(name, control) as T;
    }

    private static void FindCheckBoxes(DependencyObject node,
                                       List<System.Windows.Controls.CheckBox> into)
    {
        if (node is System.Windows.Controls.CheckBox { Content: null } cb) into.Add(cb);
        int n = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < n; i++)
        {
            FindCheckBoxes(VisualTreeHelper.GetChild(node, i), into);
        }
    }

    /// <summary>
    /// 卡片标题栏应有两个图标按钮（刷新、设置）。
    ///
    /// 图标是字体字形，不是字符串，常规的文案断言看不到它们；
    /// 这里按控件类型找 Button，并核对它的字形码点，
    /// 避免出现「按钮在但图标缺失/写错码点」这种看不出来的问题。
    /// </summary>
    private static int CheckCardIcons(DependencyObject root, string tag)
    {
        var buttons = new List<System.Windows.Controls.Button>();
        FindButtons(root, buttons);

        var glyphs = new List<string>();
        foreach (var b in buttons)
        {
            if (b.Content is string s) glyphs.Add(s);
        }

        int bad = 0;
        if (!glyphs.Contains("\ue145"))
        {
            Console.WriteLine($"  !! [{tag}] 缺少刷新图标按钮");
            bad++;
        }
        if (!glyphs.Contains(BatteryTray.Shared.LucideIcons.Settings))
        {
            Console.WriteLine($"  !! [{tag}] 缺少设置图标按钮");
            bad++;
        }

        Console.WriteLine($"  [{tag}] 图标按钮 {2 - bad}/2 存在（共发现 {buttons.Count} 个按钮）");
        return bad;
    }

    /// <summary>
    /// 断言「充电闪电」真的**看得见**，而不只是存在于视觉树里。
    ///
    /// 这条断言来自一个真实的静默失败：闪电原先用白色绘制，而它恒定位于
    /// 电池正中、填充条却是从左向右生长的 —— 电量 30% 时填充只覆盖左侧
    /// 三成，闪电落在浅色卡片底色上，白底白字，整个充电标记等于不存在
    /// （用户反馈「充电咋没有充电的图标呢」）。
    ///
    /// 之前的断言全都抓不到它：文案断言只看 TextBlock.Text，
    /// 图标断言只看字形码点 —— 而这类 bug 里**字形、位置、尺寸全对**，
    /// 错的只有颜色。所以这里直接读渲染出的像素，要求闪电所在的矩形里
    /// 存在足够的明暗反差；单色（例如白底白字、或强调色压在同色填充上）
    /// 会被判为失败。
    /// </summary>
    private static int CheckChargeBoltVisible(DependencyObject root,
                                              RenderTargetBitmap bmp,
                                              List<DeviceReading> readings,
                                              string tag)
    {
        var bolts = new List<System.Windows.Controls.TextBlock>();
        FindTextBlocks(root, bolts);
        bolts = bolts.FindAll(tb => tb.Text == BatteryTray.Shared.LucideIcons.Zap);

        int charging = readings.FindAll(r => r.IsOnline && r.IsCharging).Count;
        if (charging == 0)
        {
            Console.WriteLine($"  [{tag}] 无充电设备，跳过闪电可见性检查");
            return 0;
        }
        if (bolts.Count < charging)
        {
            Console.WriteLine(
                $"  !! [{tag}] 有 {charging} 台设备在充电，却只找到 {bolts.Count} 个闪电字形");
            return 1;
        }

        var content = root as FrameworkElement;
        if (content == null || content.ActualWidth <= 0)
        {
            Console.WriteLine($"  !! [{tag}] 无法定位渲染内容，闪电检查跳过");
            return 1;
        }

        // 位图是 96dpi 下按 content 的逻辑尺寸渲染的，用它换算像素坐标
        double scale = bmp.PixelWidth / content.ActualWidth;

        int invisible = 0;
        foreach (var bolt in bolts)
        {
            if (bolt.ActualWidth <= 0 || bolt.ActualHeight <= 0) continue;

            System.Windows.Point p;
            try
            {
                p = bolt.TransformToAncestor(content).Transform(new System.Windows.Point(0, 0));
            }
            catch (InvalidOperationException)
            {
                continue; // 不在同一棵视觉树里
            }

            int x0 = (int)Math.Floor(p.X * scale);
            int y0 = (int)Math.Floor(p.Y * scale);
            int w = Math.Max(1, (int)Math.Ceiling(bolt.ActualWidth * scale));
            int h = Math.Max(1, (int)Math.Ceiling(bolt.ActualHeight * scale));
            x0 = Math.Clamp(x0, 0, Math.Max(0, bmp.PixelWidth - 1));
            y0 = Math.Clamp(y0, 0, Math.Max(0, bmp.PixelHeight - 1));
            w = Math.Min(w, bmp.PixelWidth - x0);
            h = Math.Min(h, bmp.PixelHeight - y0);
            if (w <= 0 || h <= 0) continue;

            var px = new byte[w * h * 4];
            bmp.CopyPixels(new Int32Rect(x0, y0, w, h), px, w * 4, 0);

            double lo = double.MaxValue, hi = double.MinValue;
            for (int i = 0; i < px.Length; i += 4)
            {
                // Pbgra32 -> 近似亮度（alpha 恒为 255，这里不做合成）
                double lum = 0.114 * px[i] + 0.587 * px[i + 1] + 0.299 * px[i + 2];
                if (lum < lo) lo = lum;
                if (lum > hi) hi = lum;
            }

            // 阈值 60/255：白底白字约 5，强调色压同色填充约 0
            if (hi - lo < 60)
            {
                Console.WriteLine(
                    $"  !! [{tag}] 闪电在 {w}x{h} 区域内几乎没有明暗反差 " +
                    $"(亮度 {lo:F0}~{hi:F0})：字形存在但看不见");
                invisible++;
            }
        }

        Console.WriteLine(
            $"  [{tag}] 充电闪电可见性 {bolts.Count - invisible}/{bolts.Count} 通过");
        return invisible;
    }

    private static void FindTextBlocks(DependencyObject node,
                                       List<System.Windows.Controls.TextBlock> into)
    {
        if (node is System.Windows.Controls.TextBlock tb) into.Add(tb);
        int n = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < n; i++)
        {
            FindTextBlocks(VisualTreeHelper.GetChild(node, i), into);
        }
    }

    /// <summary>
    /// 断言关于页顶部的应用图标真的加载出来了。
    ///
    /// 只检查「有没有 Image 控件」不够：Image 存在但 Source 为 null 时
    /// 界面是一片空白，不报任何错。必须确认 Source 非空且已解码出像素。
    /// </summary>
    private static int CheckAboutIcon(DependencyObject root, string tag)
    {
        var images = new List<System.Windows.Controls.Image>();
        FindImages(root, images);

        if (images.Count == 0)
        {
            Console.WriteLine($"  !! [{tag}] 关于页没有图标控件");
            return 1;
        }

        var img = images[0];
        if (img.Source == null)
        {
            Console.WriteLine($"  !! [{tag}] 关于页图标 Source 为空（界面会是空白）");
            return 1;
        }

        int pw = img.Source.Width > 0 ? (int)img.Source.Width : 0;
        if (pw <= 0)
        {
            Console.WriteLine($"  !! [{tag}] 关于页图标尺寸异常: {pw}");
            return 1;
        }

        Console.WriteLine($"  [{tag}] 关于页图标已加载 {pw}px");
        return 0;
    }

    private static void FindImages(DependencyObject node,
                                   List<System.Windows.Controls.Image> into)
    {
        if (node is System.Windows.Controls.Image im) into.Add(im);
        int n = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < n; i++)
        {
            FindImages(VisualTreeHelper.GetChild(node, i), into);
        }
    }

    /// <summary>断言某个按钮文案存在（用于「关于」入口与检查更新按钮）。</summary>
    private static int CheckButtonPresent(DependencyObject root, string tag, string label)
    {
        var buttons = new List<System.Windows.Controls.Button>();
        FindButtons(root, buttons);

        bool found = buttons.Exists(b => b.Content is string s && s.Contains(label));
        if (!found)
        {
            Console.WriteLine($"  !! [{tag}] 缺少按钮: {label}");
            return 1;
        }
        Console.WriteLine($"  [{tag}] 按钮「{label}」存在");
        return 0;
    }

    private static void FindButtons(DependencyObject node,
                                    List<System.Windows.Controls.Button> into)
    {
        if (node is System.Windows.Controls.Button b) into.Add(b);
        int n = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < n; i++)
        {
            FindButtons(VisualTreeHelper.GetChild(node, i), into);
        }
    }

    /// <summary>
    /// 断言这些文案**不**出现在界面上。
    ///
    /// 用户明确要求移除卡片底部的说明与离线设备那行提示；
    /// 只靠肉眼比对截图容易漏（先前就漏掉过空开关），因此固化成断言。
    /// </summary>
    private static int CheckAbsent(List<string> found, string tag, string[] forbidden)
    {
        int present = 0;
        foreach (string f in forbidden)
        {
            if (found.Exists(t => t.Contains(f, StringComparison.Ordinal)))
            {
                Console.WriteLine($"  !! [{tag}] 仍有文案未移除: {f}");
                present++;
            }
        }
        Console.WriteLine(
            $"  [{tag}] 应移除文案 {forbidden.Length - present}/{forbidden.Length} 已移除");
        return present;
    }

    private static int Check(List<string> found, string tag, string[] required)
    {
        int missing = 0;
        foreach (string r in required)
        {
            bool ok = found.Exists(t => t.Contains(r, StringComparison.Ordinal));
            if (!ok)
            {
                Console.WriteLine($"  !! [{tag}] 缺少文案: {r}");
                missing++;
            }
        }
        Console.WriteLine($"  [{tag}] 文案检查 {required.Length - missing}/{required.Length} 通过");
        return missing;
    }
}

/// <summary>仅用于离屏自检的透明无边框宿主，关闭时同步释放内部胶囊控件。</summary>
internal sealed class CapsuleHost : Window, IDisposable
{
    private bool _disposed;

    internal TaskbarCapsule Capsule { get; }

    internal CapsuleHost(BatterySettings settings, Action<DeviceReading, double, double> openDetails,
        Action openSettings, Action hideCapsules, Func<Point, bool>? isDeviceCardAt = null)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = SystemParameters.VirtualScreenLeft - 4096;
        Top = SystemParameters.VirtualScreenTop - 2048;
        UseLayoutRounding = false;
        SnapsToDevicePixels = false;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Capsule = new TaskbarCapsule(settings, openDetails, openSettings, hideCapsules) { IsDeviceCardAt = isDeviceCardAt };
        Content = Capsule;
        Closed += (_, _) => Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (IsVisible && !Dispatcher.HasShutdownStarted) Close();
        Capsule.Dispose();
        Content = null;
    }
}
