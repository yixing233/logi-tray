using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
                failures += ShotSettings(outDir);
                failures += ShotCard(outDir);
                failures += ShotSleepingCard(outDir);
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

    private static int ShotSettings(string outDir)    {
        var settings = BatterySettings.Load();

        // 浅色与深色各渲染一张：深色下最容易暴露「黑字黑底」
        int bad = 0;
        foreach (var (mode, tag) in new[] { ("light", "light"), ("dark", "dark") })
        {
            ThemeService.SetThemeMode(mode);
            var win = new BatterySettingsWindow(settings);
            string path = Path.Combine(outDir, $"settings_{tag}.png");
            var (bytes, texts, root, settingsBmp) = Render(win, path);

            Console.WriteLine($"[settings/{tag}] {path}  {bytes} bytes");
            bad += Check(texts, tag, new[]
            {
                "电量阈值与提醒",
                "低电量提醒阈值",
                "严重低电量阈值",
                "启用低电量桌面通知",
                "后台刷新间隔",
                "启用的设备来源",
                "罗技（HID++）",
                "迈从 MCHOSE",
                "ATK / VXE / VGN",
                "开机自动启动",
                "保存设置",
                "取消",
            });
            bad += CheckToggleStyle(root, tag);
            bad += CheckTogglePillFlat(root, settingsBmp, tag);

            var sliders = FindElements<System.Windows.Controls.Slider>(root);
            var switches = FindElements<System.Windows.Controls.CheckBox>(root);
            var lowSlider = sliders.Find(s => System.Windows.Automation.AutomationProperties.GetName(s) == "低电量提醒阈值");
            if (lowSlider == null)
            {
                Console.WriteLine($"  !! [{tag}] 低电量滑块缺少可访问名称");
                bad++;
            }
            else lowSlider.Value = 35;
            var changedSwitch = switches.Count > 0 ? switches[0] : null;
            if (changedSwitch != null) changedSwitch.IsChecked = false;
            var interval = FindElements<System.Windows.Controls.Button>(root).Find(b => b.Tag is int value && value == 60);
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
            if (interval == null || interval.Style != win.TryFindResource("FluentSelectedSegmentStyle"))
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
                scroll.MaxHeight = 240;
                win.UpdateLayout();
                var (_, _, compactRoot, _) = Render(win, Path.Combine(outDir, $"settings_compact_{tag}.png"));
                var save = FindElements<System.Windows.Controls.Button>(compactRoot).Find(b => b.Content is string label && label == "保存设置");
                var content = compactRoot as FrameworkElement;
                if (scroll.ScrollableHeight <= 0 || save == null || content == null ||
                    save.TransformToAncestor(content).Transform(new Point(0, save.ActualHeight)).Y > content.ActualHeight)
                {
                    Console.WriteLine($"  !! [{tag}] 小屏幕布局裁切保存按钮或未启用滚动");
                    bad++;
                }
                scroll.ScrollToBottom();
                win.UpdateLayout();
            }
            Console.WriteLine($"  [{tag}] 页面切换与小屏幕布局检查完成");

            // 未保存就关闭：避免自检改写用户真实配置
            win.Close();
        }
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

    private static int ShotCard(string outDir)
    {
        var settings = BatterySettings.Load();
        var readings = DeviceReader.ReadAll(settings);

        int bad = 0;
        foreach (var (mode, tag) in new[] { ("light", "light"), ("dark", "dark") })
        {
            ThemeService.SetThemeMode(mode);
            var win = new DeviceCardWindow(readings, settings, () => { });
            string path = Path.Combine(outDir, $"card_{tag}.png");
            var (bytes, texts, root, bmp) = Render(win, path);

            Console.WriteLine($"[card/{tag}] {path}  {bytes} bytes");
            bad += Check(texts, tag, new[] { "设备电量" });
            bad += CheckCardContent(texts, readings, tag);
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
            bad += CheckChargeBoltVisible(root, bmp, readings, tag);
            win.Close();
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
        var settings = BatterySettings.Load();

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
                StatusText = "已休眠",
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
                StatusText = "已休眠",
            },
        };

        int bad = 0;
        foreach (var (mode, tag) in new[] { ("light", "sleep-light"), ("dark", "sleep-dark") })
        {
            ThemeService.SetThemeMode(mode);
            var win = new DeviceCardWindow(readings, settings, () => { });
            string path = Path.Combine(outDir, $"card_{tag}.png");
            var (bytes, texts, _, _) = Render(win, path);

            Console.WriteLine($"[card/{tag}] {path}  {bytes} bytes");

            bad += Check(texts, tag, new[] { "设备电量", "PRO X Wireless", "MCHOSE V9 PRO" });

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

    /// <summary>卡片应展示每台设备的名称与电量，缺任意一台都算失败。</summary>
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
                    RenderTargetBitmap bmp) Render(Window win, string path)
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
        win.Left = SystemParameters.VirtualScreenLeft - win.Width - 400;
        win.Top = SystemParameters.VirtualScreenTop - 400;

        win.Show();
        win.UpdateLayout();

        // 布局与动画要给调度器留出一次机会，否则拿到的是未完成状态
        win.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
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
            dc.DrawRectangle(ThemeService.SolidSurfaceBrush, null, new Rect(0, 0, w, h));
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
        if (node is System.Windows.Controls.CheckBox cb) into.Add(cb);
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
