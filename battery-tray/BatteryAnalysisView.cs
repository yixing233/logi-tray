using System.Globalization;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>设备详情里的续航指标、小时记录和每日趋势。</summary>
internal static class BatteryAnalysisView
{
    internal static FrameworkElement Create(BatteryAnalysis analysis, bool showDaily, Action<bool> onRangeChanged)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 4) };
        AddMetric(panel, "预计剩余使用", analysis.ForecastText,
            "按最近连续放电段估算，使用强度变化会影响结果。至少积累 30 分钟、三个样本并观察到电量下降后显示。充电、离线或充电状态未知时暂停预测。");
        if (analysis.RatePerHour is double rate)
        {
            string comparison = analysis.UsualRate is double usual
                ? $"近 30 天通常为 {usual:F1}% / 小时。取今天之前至少 3 个有效日的放电速率中位数。"
                : "积累足够的历史放电记录后，会与平时的耗电速度比较。";
            AddMetric(panel, "放电速率", (analysis.FastDrain ? "耗电偏快 · " : "") + $"{rate:F1}% / 小时", comparison);
            AddMetric(panel, "预测置信度", analysis.Confidence,
                $"连续放电 {Duration(analysis.DischargeDuration)}，电量下降 {analysis.DischargeDrop}%。只下降 1% 时误差较大，连续记录满 4 小时且下降至少 3% 时置信度高。");
        }
        if (analysis.LastCharge is { } charge)
            AddMetric(panel, "最近充电", ChargeSummary(charge),
                ChargeDetails(charge));
        var ranges = new UniformGrid { Columns = 2, Margin = new Thickness(0, 12, 0, 10) };
        var history = new StackPanel();
        foreach (var (label, daily) in new[] { ("近 24 小时电量", false), ("近 30 天趋势", true) })
        {
            var button = new Button { Content = label, Tag = daily, Height = 28, FontSize = 11 };
            button.Click += (_, _) =>
            {
                if (showDaily == daily) return;
                showDaily = daily;
                ShowRange();
                onRangeChanged(daily);
            };
            ranges.Children.Add(button);
        }
        panel.Children.Add(ranges);
        panel.Children.Add(history);
        ShowRange();
        return panel;

        void ShowRange()
        {
            foreach (Button button in ranges.Children)
            {
                bool selected = Equals(button.Tag, showDaily);
                button.SetResourceReference(Button.StyleProperty, selected ? "FluentSelectedSegmentStyle" : "FluentSegmentedButtonStyle");
                System.Windows.Automation.AutomationProperties.SetItemStatus(button, selected ? "已选择" : "");
            }
            history.Children.Clear();
            if (showDaily) AddDays(history, analysis.Days);
            else AddHours(history, analysis);
        }
    }

    private static void AddHours(StackPanel panel, BatteryAnalysis analysis)
    {
        if (analysis.Hours.Any(h => h.Percent >= 0))
        {
            panel.Children.Add(new BatteryHistoryChart(analysis.Hours));
            AddLabels(panel, analysis.Hours[0].At.ToLocalTime().ToString("HH:mm"), "现在");
            if (analysis.MinPercent >= 0)
                AddMetric(panel, "记录电量区间", $"{analysis.MinPercent}% ~ {analysis.MaxPercent}%");
            AddChartInfo(panel, $"有读数 {analysis.ReadingHours} 小时 · 沿用上次 {analysis.RememberedHours} 小时",
                "悬停查看采样时间、充放电状态和这一小时的电量变化。淡色柱沿用上次电量，空白表示尚无记录。变化量只累计相隔不超过 10 分钟的连续读数。");
        }
        else AddChartInfo(panel, "暂无小时记录", "保持运行以积累记录，读到设备电量后会显示图表。");
    }

    internal static string Duration(TimeSpan duration)
    {
        int minutes = (int)duration.TotalMinutes;
        if (minutes < 1) return "不足 1 分钟";
        if (minutes < 60) return $"{minutes} 分钟";
        return $"{minutes / 60} 小时" + (minutes % 60 > 0 ? $" {minutes % 60} 分钟" : "");
    }

    internal static string ChargeSummary(ChargeSession charge) => charge.StartPercent == charge.LastPercent
        ? $"{charge.Start:MM/dd HH:mm} · {charge.LastPercent}%"
        : $"{charge.Start:MM/dd HH:mm} · {charge.StartPercent}% → {charge.LastPercent}%";

    private static string ChargeDetails(ChargeSession charge)
    {
        if (charge.Start == charge.Last) return $"{charge.Start:MM/dd HH:mm} 记录到充电状态，暂无连续读数。";
        string span = $"{charge.Start:MM/dd HH:mm} – {charge.Last:MM/dd HH:mm}";
        string length = Duration(charge.Last - charge.Start);
        string text = charge.SawStart && charge.SawEnd ? $"{span}，充电时长：{length}。"
            : $"{span}，已记录 {length} 的充电过程，起止时间不完整。";
        if (charge.UsageTicks > 0)
            text += $"\n充电后已记录放电 {Duration(TimeSpan.FromTicks(charge.UsageTicks))}，不计离线和采样中断的时间。";
        return text;
    }

    private static void AddDays(StackPanel panel, IReadOnlyList<BatteryDay> days)
    {
        var recorded = days.Where(day => day.MinPercent >= 0).ToList();
        if (recorded.Count == 0)
        {
            AddChartInfo(panel, "暂无日记录", "首次读到设备电量后开始统计，显示今天及之前 29 个本地自然日。缺少读数的日期留空。");
            return;
        }
        panel.Children.Add(new BatteryHistoryChart(days));
        AddLabels(panel, days[0].Date.ToString("MM/dd"), "今天");
        AddChartInfo(panel, $"已记录 {recorded.Count} 天", "实色为每日最低电量，淡色延伸至最高电量。缺少读数的日期留空，悬停柱状图可查看当天详情。");
        double? average = recorded.Average(d => (double?)d.Drain);
        AddMetric(panel, "日均耗电", average.HasValue ? $"{average:F1}%" : "—",
            "只统计有连续读数的日期。先累计每天的电量降幅，再取平均值。离线或间隔超过 10 分钟的时段会跳过。");
        AddMetric(panel, "最低电量", $"{recorded.Min(d => d.MinPercent)}%");
        AddMetric(panel, "充电次数", recorded.Any(d => d.ChargeStarts.HasValue) ? $"{recorded.Sum(d => d.ChargeStarts)} 次" : "—",
            "仅统计连续读数中从放电转为充电的次数。设备只上报电量时显示横线。");
        double? typical = BatteryTrend.TypicalHours(recorded);
        AddMetric(panel, "典型续航", typical.HasValue ? BatteryTimeline.FormatRemaining(typical.Value) : "—",
            "每天累计放电至少 30 分钟且电量下降后，按当天放电速度折算满电续航，取各天的中位数。");
    }

    private static void AddLabels(StackPanel panel, string start, string end)
    {
        var labels = new Grid { Margin = new Thickness(24, 0, 0, 4) };
        labels.Children.Add(new TextBlock { Text = start, FontSize = 9, Foreground = ThemeService.FaintTextBrush });
        labels.Children.Add(new TextBlock { Text = end, HorizontalAlignment = HorizontalAlignment.Right,
            FontSize = 9, Foreground = ThemeService.FaintTextBrush });
        panel.Children.Add(labels);
    }

    private static void AddMetric(StackPanel panel, string name, string value, string? hint = null)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(InformationTip.Label(name, hint, 10.5, "ThemeTextSecondary"));
        var text = new TextBlock { Text = value, FontSize = 10.5, Foreground = ThemeService.PrimaryTextBrush,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Right, Margin = new Thickness(10, 0, 0, 0) };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        panel.Children.Add(row);
    }

    private static void AddChartInfo(StackPanel panel, string label, string hint)
    {
        var row = InformationTip.Label(label, hint, 10.5, "ThemeTextSecondary");
        row.HorizontalAlignment = HorizontalAlignment.Left;
        row.Margin = new Thickness(0, 3, 0, 0);
        panel.Children.Add(row);
    }
}

internal sealed class BatteryHistoryChart : FrameworkElement
{
    private const double LabelWidth = 24;
    private readonly record struct Column(int Low, int High, bool Faded);
    private readonly Column[] _columns;
    private int _selected = -1;

    internal BatteryHistoryChart(IReadOnlyList<BatteryHour> hours)
    {
        _columns = hours.Select(h => new Column(h.Percent, h.Percent, !h.HasReading)).ToArray();
        Height = 78;
        System.Windows.Automation.AutomationProperties.SetName(this, "近 24 小时电量柱状图，范围 0 到 100 百分比");
        EnableDetails(i => Describe(hours[i]));
    }

    internal BatteryHistoryChart(IReadOnlyList<BatteryDay> days)
    {
        _columns = days.Select(d => new Column(d.MinPercent, d.MaxPercent, false)).ToArray();
        Height = 78;
        System.Windows.Automation.AutomationProperties.SetName(this, "近 30 天每日最低与最高电量柱状图");
        EnableDetails(i => Describe(days[i]));
    }

    internal static string Describe(BatteryHour hour)
    {
        string label = $"{hour.At.ToLocalTime():MM/dd HH:mm}";
        if (hour.LastReading is not { } last) return $"{label}  暂无记录";
        var at = last.At.ToLocalTime();
        if (!hour.HasReading) return $"{label}  沿用 {last.Percent}%\n上次读数 {at:MM/dd HH:mm}";
        var state = BatteryStatusText.For(true, last.Charging.HasValue, last.Charging == true);
        string details = $"{at:MM/dd HH:mm}  {last.Percent}% · {state}";
        if (hour.Drain.HasValue) details += $"\n本小时耗电 {hour.Drain}%";
        if (hour.Gain.HasValue) details += $"\n本小时回升 {hour.Gain}%";
        return details;
    }

    internal static string Describe(BatteryDay day)
    {
        if (day.MinPercent < 0) return $"{day.Date:MM/dd}  暂无记录";
        string details = $"{day.Date:MM/dd}  {day.MinPercent}% – {day.MaxPercent}%";
        if (day.Drain.HasValue) details += $"\n耗电 {day.Drain}%";
        if (day.DischargeTicks > 0)
        {
            var duration = TimeSpan.FromTicks(day.DischargeTicks);
            details += $"\n放电 {BatteryAnalysisView.Duration(duration)}";
            if (duration.TotalMinutes >= 30 && day.DischargeDrop > 0)
                details += $" · {day.DischargeDrop / duration.TotalHours:F1}% / 小时";
        }
        if (day.ChargeStarts.HasValue) details += $"\n充电 {day.ChargeStarts} 次";
        if (day.LastCharge is { } charge)
        {
            details += $"\n最近充电 {BatteryAnalysisView.ChargeSummary(charge)}";
            if (charge.SawStart && charge.SawEnd) details += $"\n充电时长 {BatteryAnalysisView.Duration(charge.Last - charge.Start)}";
        }
        return details;
    }

    private void EnableDetails(Func<int, string> describe)
    {
        var detail = new TextBlock { FontSize = 12, LineHeight = 19, Foreground = ThemeService.PrimaryTextBrush };
        var tip = new System.Windows.Controls.ToolTip { Content = detail, Placement = PlacementMode.Top,
            PlacementTarget = this, VerticalOffset = -4, FontFamily = ThemeService.BodyFont };
        tip.Opened += (_, _) =>
        {
            tip.Style = TryFindResource("InformationToolTipStyle") as Style;
            ThemeService.ApplyThemeResources(tip.Resources);
        };
        ToolTip = tip;
        ToolTipService.SetInitialShowDelay(this, 150);
        ToolTipService.SetShowDuration(this, 30000);
        MouseMove += (_, e) =>
        {
            if (ActualWidth <= LabelWidth || _columns.Length == 0) return;
            double x = e.GetPosition(this).X - LabelWidth;
            int index = Math.Clamp((int)(x * _columns.Length / (ActualWidth - LabelWidth)), 0, _columns.Length - 1);
            if (index == _selected) return;
            _selected = index;
            detail.Text = describe(index);
            InvalidateVisual();
        };
        MouseLeave += (_, _) => { _selected = -1; InvalidateVisual(); };
        Unloaded += (_, _) => tip.IsOpen = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_columns.Length == 0 || ActualWidth <= LabelWidth) return;
        double width = ActualWidth - LabelWidth;
        double step = width / _columns.Length;
        double chartHeight = ActualHeight - 6;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(LabelWidth, 0, width, ActualHeight));
        if (_selected >= 0)
        {
            dc.PushOpacity(0.14);
            dc.DrawRoundedRectangle(ThemeService.TechBlueBrush, null,
                new Rect(LabelWidth + _selected * step, 0, step, ActualHeight), 3, 3);
            dc.Pop();
        }
        var line = new System.Windows.Media.Pen(ThemeService.SeparatorBrush, 1);
        dc.DrawLine(line, new Point(LabelWidth, 3), new Point(ActualWidth, 3));
        dc.DrawLine(line, new Point(LabelWidth, chartHeight), new Point(ActualWidth, chartHeight));
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var (text, y) in new[] { ("100", 0.0), ("0", chartHeight - 10) })
            dc.DrawText(new FormattedText(text, CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight,
                new Typeface(ThemeService.BodyFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                8, ThemeService.FaintTextBrush, dpi), new Point(0, y));
        for (int i = 0; i < _columns.Length; i++)
        {
            var column = _columns[i];
            if (column.Low < 0) continue;
            if (column.High > column.Low) DrawBar(i, column.High, 0.32);
            DrawBar(i, column.Low, column.Faded ? 0.28 : 1);
        }

        void DrawBar(int index, int percent, double opacity)
        {
            double height = Math.Max(2, (chartHeight - 3) * percent / 100.0);
            dc.PushOpacity(opacity);
            dc.DrawRoundedRectangle(ThemeService.TechBlueBrush, null,
                new Rect(LabelWidth + index * step + 1, chartHeight - height, Math.Max(1, step - 2), height), 1.5, 1.5);
            dc.Pop();
        }
    }
}
