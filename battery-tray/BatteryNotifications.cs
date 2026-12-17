using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace BatteryTray;

/// <summary>向已有的托盘图标发送带设备图案的 Windows 通知。</summary>
internal static class BatteryNotifications
{
    private const uint NimModify = 0x00000001;
    private const uint NifInfo = 0x00000010;
    private const uint NiifUser = 0x00000004;
    private const uint NiifLargeIcon = 0x00000020;
    private const uint NiifRespectQuietTime = 0x00000080;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool NotifyIcon(uint operation, ref NotifyIconData data);

    internal static void Show(Forms.NotifyIcon tray, DeviceReading reading, AlertDecision alert)
    {
        try
        {
            using var icon = CreateIcon(reading.Kind, alert.Kind);
            if (TrySend(tray, icon, alert.Title, alert.Message)) return;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Device notification failed: {ex.Message}");
        }
        // 运行时更新后若 WinForms 内部结构变化，仍保留带设备类别和电量的文字提醒。
        tray.ShowBalloonTip(6000, alert.Title, alert.Message, Forms.ToolTipIcon.None);
    }

    internal static bool TrySend(Forms.NotifyIcon tray, System.Drawing.Icon icon, string title, string message)
    {
        // .NET 8 的 NotifyIcon 没有公开 Shell 使用的 HWND 和图标 ID。
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        if (typeof(Forms.NotifyIcon).GetField("_window", fields)?.GetValue(tray) is not Forms.NativeWindow window ||
            window.Handle == 0 || typeof(Forms.NotifyIcon).GetField("_id", fields)?.GetValue(tray) is not { } id)
            return false;
        var data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(), Window = window.Handle, Id = Convert.ToUInt32(id),
            Flags = NifInfo, Timeout = 6000, Title = title, Info = message,
            InfoFlags = NiifUser | NiifLargeIcon | NiifRespectQuietTime, BalloonIcon = icon.Handle
        };
        bool accepted = NotifyIcon(NimModify, ref data);
        GC.KeepAlive(icon);
        return accepted;
    }

    internal static System.Drawing.Icon CreateIcon(DeviceKind device, BatteryAlertKind alert)
    {
        var background = alert switch
        {
            BatteryAlertKind.ChargeComplete => Color.FromRgb(8, 125, 96),
            BatteryAlertKind.Critical => Color.FromRgb(185, 61, 43),
            _ => Color.FromRgb(163, 99, 14)
        };
        var size = Forms.SystemInformation.IconSize;
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            // 在 32 × 32 的图块里居中复用胶囊的 24 × 24 设备轮廓。
            dc.PushTransform(new ScaleTransform(size.Width / 32.0, size.Height / 32.0));
            dc.DrawRoundedRectangle(new SolidColorBrush(background), null, new Rect(0, 0, 32, 32), 8, 8);
            dc.PushTransform(new TranslateTransform(4, 4));
            var pen = new System.Windows.Media.Pen(Brushes.White, 1.9)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
            };
            dc.DrawGeometry(null, pen, DeviceTypeIcon.Outline(device));
            dc.Pop();
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(size.Width, size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        using var surface = new System.Drawing.Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var pixels = surface.LockBits(new System.Drawing.Rectangle(System.Drawing.Point.Empty, size),
            System.Drawing.Imaging.ImageLockMode.WriteOnly, surface.PixelFormat);
        try
        {
            bitmap.CopyPixels(Int32Rect.Empty, pixels.Scan0, pixels.Stride * size.Height, pixels.Stride);
        }
        finally { surface.UnlockBits(pixels); }
        return TrayIconRenderer.ToIcon(surface);
    }
}
