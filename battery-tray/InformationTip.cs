using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BatteryTray.Shared;
using ToolTip = System.Windows.Controls.ToolTip;

namespace BatteryTray;

/// <summary>将解释放在信息按钮的悬停卡片里，也支持键盘和点击查看。</summary>
internal static class InformationTip
{
    internal static Button Create(string title, string description)
    {
        var content = new StackPanel { MaxWidth = 272 };
        content.Children.Add(new TextBlock { Text = title, FontSize = 12, FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5) }
            .WithResource(TextBlock.ForegroundProperty, "ThemeTextPrimary"));
        content.Children.Add(new TextBlock { Text = description, FontSize = 12, LineHeight = 18,
            TextWrapping = TextWrapping.Wrap }.WithResource(TextBlock.ForegroundProperty, "ThemeTextSecondary"));
        var tip = new ToolTip { Content = content, FontFamily = ThemeService.BodyFont,
            Placement = PlacementMode.Bottom, VerticalOffset = 6 };
        tip.SetResourceReference(FrameworkElement.StyleProperty, "InformationToolTipStyle");
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 Z M12,16 V12 M12,8 H12.01"),
            Width = 15, Height = 15, Stretch = Stretch.Uniform, StrokeThickness = 1.7,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "ThemeTextFaint");
        var button = new Button { Content = icon, ToolTip = tip, Width = 24, Height = 24,
            Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        button.SetResourceReference(FrameworkElement.StyleProperty, "InformationButtonStyle");
        tip.PlacementTarget = button;
        System.Windows.Automation.AutomationProperties.SetName(button, title + "说明");
        System.Windows.Automation.AutomationProperties.SetHelpText(button, description);
        ToolTipService.SetInitialShowDelay(button, 250);
        ToolTipService.SetBetweenShowDelay(button, 100);
        ToolTipService.SetShowDuration(button, 30000);
        tip.Opened += (_, _) =>
        {
            tip.Style = button.TryFindResource("InformationToolTipStyle") as Style;
            ThemeService.ApplyThemeResources(tip.Resources);
            ThemeService.ThemeChanged += CloseTip;
        };
        void CloseTip() => tip.IsOpen = false;
        tip.Closed += (_, _) => ThemeService.ThemeChanged -= CloseTip;
        button.Click += (_, _) => tip.IsOpen = true;
        button.GotKeyboardFocus += (_, _) => tip.IsOpen = true;
        button.LostKeyboardFocus += (_, _) => tip.IsOpen = false;
        button.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !tip.IsOpen) return;
            tip.IsOpen = false;
            e.Handled = true;
        };
        button.Unloaded += (_, _) => tip.IsOpen = false;
        button.MouseLeave += (_, _) => tip.IsOpen = false;
        button.IsVisibleChanged += (_, _) => { if (!button.IsVisible) tip.IsOpen = false; };
        return button;
    }

    internal static FrameworkElement Label(string text, string? description = null, double fontSize = 13,
        string foreground = "ThemeTextPrimary", FontWeight? weight = null)
    {
        var label = new TextBlock { Text = text, FontSize = fontSize, FontWeight = weight ?? FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(TextBlock.ForegroundProperty, foreground);
        if (description == null) return label;
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(label);
        var info = Create(text, description);
        Grid.SetColumn(info, 1);
        row.Children.Add(info);
        return row;
    }
}
