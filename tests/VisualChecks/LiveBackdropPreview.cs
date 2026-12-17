using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BatteryTray;
using BatteryTray.Shared;

/// <summary>可见的受控背景，用于核对真实 DWM 模糊；不读取或保存用户配置。</summary>
internal static class LiveBackdropPreview
{
    [STAThread]
    private static int Main() => Run();

    internal static int Run()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += (_, _) =>
        {
            ThemeService.SetThemeMode("light");
            ThemeService.SetMaterial(WindowMaterial.Acrylic);
            var wa = SystemParameters.WorkArea;
            var pattern = new Canvas();
            for (int i = 0; i < 70; i++)
            {
                var strip = new Border { Width = 9, Height = 1200,
                    Background = new SolidColorBrush(i % 2 == 0 ? Color.FromRgb(60, 120, 220) : Color.FromRgb(245, 120, 70)) };
                Canvas.SetLeft(strip, i * 9);
                pattern.Children.Add(strip);
            }
            var background = new Window { Title = "battery-tray · 模糊测试背景", Width = 620,
                Height = Math.Min(1100, wa.Height - 40), Left = wa.Left + (wa.Width - 620) / 2,
                Top = wa.Top + 20, WindowStartupLocation = WindowStartupLocation.Manual,
                ShowInTaskbar = false, Topmost = true, Content = pattern };
            background.Show();
            var settings = new BatterySettingsWindow(new()) { Title = "battery-tray · 亚克力实测",
                WindowStartupLocation = WindowStartupLocation.Manual, Left = background.Left + 60,
                Top = background.Top + 35, ShowInTaskbar = true, Owner = background, Topmost = true };
            settings.Show();
            settings.Activate();
            var capsules = new TaskbarCapsule(new(), (_, _, _) => { }, () => { }, () => { });
            capsules.UpdateReadings(new List<DeviceReading>
            {
                new() { Name = "PRO X Wireless", Percent = 78, IsOnline = true },
                new() { Name = "ATK Z87", Percent = 100, IsOnline = true, IsCharging = true },
                new() { Name = "MCHOSE V9 PRO", Percent = 30, IsOnline = true }
            });
            Console.WriteLine("Live backdrop: " + ThemeService.ApplyBackdrop(settings));
            settings.Closed += (_, _) => { capsules.Dispose(); background.Close(); app.Shutdown(); };
        };
        app.Run();
        return 0;
    }
}
