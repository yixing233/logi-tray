using Path = System.Windows.Shapes.Path;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>设备类型线条图标，采用项目提供的 Lucide 外设图标轮廓。</summary>
internal static class DeviceTypeIcon
{
    internal static string Label(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => "鼠标",
        DeviceKind.Keyboard => "键盘",
        DeviceKind.Headset => "耳机",
        _ => "设备"
    };

    internal static Geometry Outline(DeviceKind kind)
    {
        string data = kind switch
        {
            DeviceKind.Mouse => "M12,2 A7,7 0 0 1 19,9 V15 A7,7 0 0 1 5,15 V9 A7,7 0 0 1 12,2 Z M12,6 V10",
            DeviceKind.Keyboard => "M4,4 H20 A2,2 0 0 1 22,6 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V6 A2,2 0 0 1 4,4 Z M6,8 H6.01 M10,8 H10.01 M14,8 H14.01 M18,8 H18.01 M6,12 H6.01 M10,12 H10.01 M14,12 H14.01 M18,12 H18.01 M7,16 H17",
            DeviceKind.Headset => "M3,14 V11 A9,9 0 0 1 21,11 V14 M21,15 A2,2 0 0 1 19,17 H18 A2,2 0 0 1 16,15 V12 A2,2 0 0 1 18,10 H21 Z M3,15 A2,2 0 0 0 5,17 H6 A2,2 0 0 0 8,15 V12 A2,2 0 0 0 6,10 H3 Z M19,17 V18 A3,3 0 0 1 16,21 H12",
            _ => "M4,6 H18 Q20,6 20,8 V16 Q20,18 18,18 H4 Q2,18 2,16 V8 Q2,6 4,6 Z M22,10 V14"
        };
        return Geometry.Parse(data);
    }

    internal static Path Create(DeviceKind kind, Brush? stroke = null)
    {
        var icon = new Path { Data = Outline(kind), Width = 16, Height = 16,
            Stretch = Stretch.Uniform, Stroke = stroke ?? ThemeService.SecondaryTextBrush, StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        System.Windows.Automation.AutomationProperties.SetName(icon, Label(kind));
        return icon;
    }
}
