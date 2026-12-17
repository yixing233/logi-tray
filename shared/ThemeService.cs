using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Media;
using Microsoft.Win32;

namespace BatteryTray.Shared;

public enum AppTheme
{
    Light,
    Dark
}

public enum WindowMaterial { Solid, Mica, Acrylic }

public static class LucideIcons
{
    public const string Settings = "\ue154";
    public const string X = "\ue1b2";
    public const string Battery = "\ue053";
    public const string Circle = "\ue076";
    public const string Hash = "\ue0ef";
    public const string Monitor = "\ue11d";
    public const string Sun = "\ue178";
    public const string Moon = "\ue11e";
    public const string Zap = "\ue1b4";
    public const string Check = "\ue06c";

    /// <summary>圆圈感叹号，用于「关于」入口。</summary>
    public const string Info = "\ue077";

    /// <summary>左箭头，用于二级页面的返回按钮。</summary>
    public const string ArrowLeft = "\ue048";

    /// <summary>圆环刻度（旋转/刷新），用于「检查更新」。</summary>
    public const string Refresh = "\ue0ac";

    /// <summary>右上方箭头，用于打开外部链接。</summary>
    public const string ExternalLink = "\ue04d";
}

public static class ThemeService
{
    public static System.Windows.Media.FontFamily LucideFont { get; } = InitializeLucideFont();

    private static System.Windows.Media.FontFamily InitializeLucideFont()
    {
        try
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string fontDir = System.IO.Path.Combine(baseDir, "Fonts");
            if (System.IO.File.Exists(System.IO.Path.Combine(fontDir, "lucide.ttf")))
            {
                var folderUri = new Uri(fontDir + System.IO.Path.DirectorySeparatorChar);
                return new System.Windows.Media.FontFamily(folderUri, "./#lucide");
            }
        }
        catch { }
        string assemblyName = typeof(ThemeService).Assembly.GetName().Name ?? AppIdentity.Name;
        return new System.Windows.Media.FontFamily(
            $"pack://application:,,,/{assemblyName};component/Fonts/#lucide");
    }

    public static string ConfiguredThemeMode { get; private set; } = "system"; // "system", "light", "dark"
    public static WindowMaterial Material { get; private set; } = WindowMaterial.Acrylic;
    public static bool SupportsMica => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
    private static bool UsesBackdrop => Material == WindowMaterial.Acrylic || (Material == WindowMaterial.Mica && SupportsMica);

    public static event Action? ThemeChanged;

    public static void SetMaterial(WindowMaterial material)
    {
        if (Material == material) return;
        Material = material;
        ThemeChanged?.Invoke();
    }

    public static System.Windows.Media.FontFamily BodyFont { get; } = new("Segoe UI Variable Text, Microsoft YaHei UI");
    public static System.Windows.Media.FontFamily DisplayFont { get; } = new("Segoe UI Variable Display, Microsoft YaHei UI");

    private static SolidColorBrush Paint(uint rgb, byte alpha = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    public static Brush SolidSurfaceBrush => CurrentTheme == AppTheme.Dark
        ? Paint(0x122129) : Paint(0xF4F7F5);
    // 部分显卡/系统组合即使接受了 DWMSBT_MAINWINDOW，也只合成出黑色。
    // 让主题色承担基本对比度，保留一部分透明度给系统壁纸色调。
    public static Brush WindowSurfaceBrush => Material switch
    {
        WindowMaterial.Acrylic => Brushes.Transparent,
        WindowMaterial.Mica when SupportsMica => CurrentTheme == AppTheme.Dark
            ? Paint(0x122129, 220) : Paint(0xF4F7F5, 228),
        _ => SolidSurfaceBrush
    };
    public static Brush CardSurfaceBrush => CurrentTheme == AppTheme.Dark
        ? Paint(0x1B2D34, UsesBackdrop ? (byte)150 : (byte)255)
        : Paint(0xFFFFFF, UsesBackdrop ? (byte)170 : (byte)255);

    static ThemeService()
    {
        try
        {
            SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                if (ConfiguredThemeMode == "system")
                {
                    ThemeChanged?.Invoke();
                }
            };
        }
        catch { }
    }

    public static AppTheme CurrentTheme
    {
        get
        {
            if (ConfiguredThemeMode == "dark") return AppTheme.Dark;
            if (ConfiguredThemeMode == "light") return AppTheme.Light;
            return IsSystemDark() ? AppTheme.Dark : AppTheme.Light;
        }
    }

    public static void SetThemeMode(string mode)
    {
        if (ConfiguredThemeMode == mode) return;
        ConfiguredThemeMode = mode;
        ThemeChanged?.Invoke();
    }

    public static bool IsSystemDark() => AppPalette.IsSystemDark();

    public static Brush BorderBrush => CurrentTheme == AppTheme.Dark ? Paint(0x2E4349) : Paint(0xDEE8E2);
    public static Brush CapsuleBorderBrush => CurrentTheme == AppTheme.Dark
        ? Paint(0x40575B, 180) : Paint(0xCFDCD4, 180);
    public static Brush SeparatorBrush => CurrentTheme == AppTheme.Dark ? Paint(0x2A3E45) : Paint(0xE3EBE6);
    public static Brush TrackBackgroundBrush => CurrentTheme == AppTheme.Dark ? Paint(0x34484F) : Paint(0xE3ECE6);
    // Historical property name retained for shared widgets; the accent follows the app icon.
    public static Brush TechBlueBrush => CurrentTheme == AppTheme.Dark ? Paint(0x48D9AD) : Paint(0x087D60);
    public static Brush AccentTintBrush => CurrentTheme == AppTheme.Dark ? Paint(0x20483E) : Paint(0xE3F3EB);
    public static Brush PrimaryTextBrush => CurrentTheme == AppTheme.Dark ? Paint(0xEDF5F1) : Paint(0x18342E);
    public static Brush SecondaryTextBrush => CurrentTheme == AppTheme.Dark ? Paint(0xB3C6C4) : Paint(0x526B64);
    public static Brush FaintTextBrush => CurrentTheme == AppTheme.Dark ? Paint(0x90A8A7) : Paint(0x6A8179);

    public static void ApplyThemeResources(ResourceDictionary dict)
    {
        bool dark = CurrentTheme == AppTheme.Dark;
        dict["ThemeGroupHeader"] = PrimaryTextBrush;
        dict["ThemeTextPrimary"] = PrimaryTextBrush;
        dict["ThemeTextSecondary"] = SecondaryTextBrush;
        dict["ThemeTextFaint"] = FaintTextBrush;
        dict["ThemeAccent"] = TechBlueBrush;
        dict["ThemeAccentTint"] = AccentTintBrush;
        dict["ThemeAccentForeground"] = dark ? Paint(0x102E24) : Paint(0xFFFFFF);
        dict["ThemeWindowBackground"] = WindowSurfaceBrush;
        dict["ThemeCardBackground"] = CardSurfaceBrush;
        dict["ThemeCardBorder"] = BorderBrush;
        dict["ThemeControlTrack"] = dark ? Paint(0x102329) : Paint(0xEDF2EF);
        dict["ThemeControlSurface"] = dark ? Paint(0x284047) : Paint(0xFFFFFF);
        dict["ThemeControlBorder"] = dark ? Paint(0x486066) : Paint(0xCAD9D2);
        dict["ThemeButtonSecondaryBackground"] = Brushes.Transparent;
        dict["ThemeButtonSecondaryForeground"] = SecondaryTextBrush;
        dict["ThemeButtonSecondaryHoverBackground"] = dark ? Paint(0x2B4146) : Paint(0xE6EEE8);
        dict["ThemeButtonSecondaryHoverForeground"] = PrimaryTextBrush;
        dict["ThemeSliderTrackBackground"] = TrackBackgroundBrush;
        dict["ThemeTogglePillBackground"] = dark ? Paint(0x41545A) : Paint(0xCEDBD3);
        dict["ThemeTogglePillBorder"] = Brushes.Transparent;
        dict["ThemeToggleKnobFill"] = Paint(0xFFFFFF);
        dict["ThemeCritical"] = dark ? Paint(0xF1A38E) : Paint(0xBF6044);
    }

    public static Color GetBatteryColor(int percent, bool charging)
    {
        bool dark = CurrentTheme == AppTheme.Dark;
        if (percent < 0) return dark ? Color.FromRgb(144, 168, 167) : Color.FromRgb(106, 129, 121);
        if (!charging && percent <= 10)
            return dark ? Color.FromRgb(241, 163, 142) : Color.FromRgb(191, 96, 68);
        if (!charging && percent <= 20)
            return dark ? Color.FromRgb(229, 193, 120) : Color.FromRgb(165, 116, 30);
        return dark ? Color.FromRgb(72, 217, 173) : Color.FromRgb(8, 125, 96);
    }

    public static Brush GetBatteryBrush(int percent, bool charging)
    {
        var brush = new SolidColorBrush(GetBatteryColor(percent, charging));
        brush.Freeze();
        return brush;
    }

    internal static void ConfigureWindowChrome(Window window)
    {
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 0,
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(0)
        });
    }

    internal static System.Windows.Controls.Border CreateWindowSurface(UIElement content)
    {
        // DWM 统一裁剪窗口和材质。保留原有内容间距，避免再画一条内侧轮廓。
        var surface = new System.Windows.Controls.Border { Padding = new Thickness(1), Child = content };
        surface.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ThemeWindowBackground");
        return surface;
    }

    public static BackdropMode ApplyBackdrop(Window window)
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return BackdropMode.Solid;

            var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(window);
            if (chrome is { UseAeroCaptionButtons: false } && window.ResizeMode == ResizeMode.NoResize)
            {
                // WindowChrome 只接管命中测试。保留 Mica 需要的 WS_CAPTION，去掉透过背景的系统 ×。
                int style = UnmanagedMethods.GetWindowLong(handle, UnmanagedMethods.GWL_STYLE);
                if ((style & UnmanagedMethods.WS_SYSMENU) != 0)
                {
                    UnmanagedMethods.SetWindowLong(handle, UnmanagedMethods.GWL_STYLE, style & ~UnmanagedMethods.WS_SYSMENU);
                    UnmanagedMethods.SetWindowPos(handle, IntPtr.Zero, 0, 0, 0, 0,
                        UnmanagedMethods.SWP_FRAMECHANGED | UnmanagedMethods.SWP_NOSIZE | UnmanagedMethods.SWP_NOMOVE |
                        UnmanagedMethods.SWP_NOZORDER | UnmanagedMethods.SWP_NOACTIVATE);
                }
            }

            // WPF 的 HWND 渲染底也必须透明，仅设置 Window.Background 不足以透出 DWM。
            if (PresentationSource.FromVisual(window) is HwndSource source && source.CompositionTarget != null)
                source.CompositionTarget.BackgroundColor = UsesBackdrop ? Colors.Transparent : ((SolidColorBrush)SolidSurfaceBrush).Color;
            bool dark = CurrentTheme == AppTheme.Dark;

            // 1. Windows 11 DWM rounded corners & dark mode preference
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                int cornerPreference = (int)UnmanagedMethods.DwmWindowCornerPreference.DWMWCP_ROUND;
                UnmanagedMethods.DwmSetWindowAttribute(
                    handle,
                    UnmanagedMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                    ref cornerPreference,
                    sizeof(int));

                int darkMode = dark ? 1 : 0;
                UnmanagedMethods.DwmSetWindowAttribute(
                    handle,
                    UnmanagedMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
                    ref darkMode,
                    sizeof(int));
            }

            // Mica 需要把系统框架扩展到整个客户区。亚克力直接合成在客户区下方，
            // 继续保留全窗玻璃框架会遮住后方内容，即使 SetAccent 返回成功。
            bool mica = Material == WindowMaterial.Mica && SupportsMica;
            bool acrylic = Material == WindowMaterial.Acrylic;
            if (!acrylic) SetAccent(handle, false, dark);
            var margins = mica
                ? new UnmanagedMethods.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 }
                : default;
            int frameResult = UnmanagedMethods.DwmExtendFrameIntoClientArea(handle, ref margins);
            if (SupportsMica)
            {
                int type = (int)(mica ? UnmanagedMethods.DwmSystemBackdropType.DWMSBT_MAINWINDOW
                    : UnmanagedMethods.DwmSystemBackdropType.DWMSBT_NONE);
                int result = UnmanagedMethods.DwmSetWindowAttribute(handle,
                    UnmanagedMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
                if (mica && result == 0 && frameResult == 0) return BackdropMode.Mica;
            }
            if (!UsesBackdrop) return BackdropMode.Solid;
            if (acrylic)
            {
                if (frameResult == 0 && SetAccent(handle, true, dark)) return BackdropMode.LegacyAcrylic;
                if (SupportsMica)
                {
                    var fullFrame = new UnmanagedMethods.MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
                    int type = (int)UnmanagedMethods.DwmSystemBackdropType.DWMSBT_TRANSIENTWINDOW;
                    if (UnmanagedMethods.DwmExtendFrameIntoClientArea(handle, ref fullFrame) == 0 &&
                        UnmanagedMethods.DwmSetWindowAttribute(handle, UnmanagedMethods.DWMWA_SYSTEMBACKDROP_TYPE,
                            ref type, sizeof(int)) == 0) return BackdropMode.SystemAcrylic;
                }
            }
        }
        catch { }
        // API 失败时显示可读的纯色，避免透明窗口变成黑底。
        if (PresentationSource.FromVisual(window) is HwndSource fallback && fallback.CompositionTarget != null)
            fallback.CompositionTarget.BackgroundColor = ((SolidColorBrush)SolidSurfaceBrush).Color;
        return BackdropMode.Solid;
    }

    public enum BackdropMode { Solid, Mica, SystemAcrylic, LegacyAcrylic }

    private static bool SetAccent(IntPtr handle, bool enabled, bool dark)
    {

            // 2. SetWindowCompositionAttribute with ACCENT_ENABLE_ACRYLICBLURBEHIND (TinyBar's technique)
            var accent = new UnmanagedMethods.AccentPolicy();
            if (enabled)
            {
                int tintOpacity = dark ? 150 : 135;
                Color tintColor = dark
                    ? Color.FromArgb((byte)tintOpacity, 18, 33, 41)
                    : Color.FromArgb((byte)tintOpacity, 244, 247, 245);

                accent.AccentState = UnmanagedMethods.AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND;
                accent.AccentFlags = 2;
                accent.GradientColor = ToAccentColor(tintColor);
                accent.AnimationId = 0;
            }
            else
            {
                accent.AccentState = UnmanagedMethods.AccentState.ACCENT_DISABLED;
                accent.AccentFlags = 0;
                accent.GradientColor = 0;
                accent.AnimationId = 0;
            }

            int size = Marshal.SizeOf<UnmanagedMethods.AccentPolicy>();
            IntPtr data = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, data, false);
                var attribute = new UnmanagedMethods.WindowCompositionAttributeData
                {
                    Attribute = UnmanagedMethods.WindowCompositionAttribute.WCA_ACCENT_POLICY,
                    Data = data,
                    SizeOfData = size
                };
                return UnmanagedMethods.SetWindowCompositionAttribute(handle, ref attribute) != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(data);
            }
    }

    private static int ToAccentColor(Color c)
    {
        return unchecked((int)((c.A << 24) | (c.B << 16) | (c.G << 8) | c.R));
    }
}
