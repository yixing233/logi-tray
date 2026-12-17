using System.Runtime.InteropServices;
using BatteryTray.Shared;

namespace BatteryTray;

internal static class TaskbarInterop
{
    private const long WsCaption = 0x00C00000;
    private const long WsThickFrame = 0x00040000;
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public UnmanagedMethods.RECT Monitor;
        public UnmanagedMethods.RECT Work;
        public uint Flags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out UnmanagedMethods.RECT rect);
    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hwnd, ref UnmanagedMethods.POINT point);
    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hwnd, ref UnmanagedMethods.POINT point);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hwnd);
    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int objectId, int childId,
        uint thread, uint time);
    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc callback,
        uint processId, uint threadId, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr hwnd);

    // 前台切换与前台窗口尺寸变化用于全屏检测。
    internal sealed class TaskbarEvents : IDisposable
    {
        private const uint Foreground = 0x0003, LocationChange = 0x800B;
        private const uint SkipOwnProcess = 2; // OUTOFCONTEXT，在注册线程的消息循环内回调。
        private readonly WinEventProc _callback;
        private readonly IntPtr _foregroundHook;
        private readonly Action _refresh;
        private IntPtr _locationHook;
        private IntPtr _foreground;

        internal TaskbarEvents(Action refresh)
        {
            _refresh = refresh;
            _callback = OnEvent;
            _foregroundHook = SetWinEventHook(Foreground, Foreground, IntPtr.Zero, _callback, 0, 0, SkipOwnProcess);
            TrackForeground();
        }

        // F11 或视频全屏常常只改变窗口大小。仅订阅前台线程，避免接收全桌面的位置事件。
        private void TrackForeground()
        {
            var handle = GetForegroundWindow();
            if (handle == _foreground) return;
            _foreground = handle;
            if (_locationHook != IntPtr.Zero) UnhookWinEvent(_locationHook);
            uint thread = handle == IntPtr.Zero ? 0 : GetWindowThreadProcessId(handle, IntPtr.Zero);
            _locationHook = thread == 0 ? IntPtr.Zero :
                SetWinEventHook(LocationChange, LocationChange, IntPtr.Zero, _callback, 0, thread, SkipOwnProcess);
        }

        private void OnEvent(IntPtr hook, uint eventType, IntPtr hwnd, int objectId, int childId, uint thread, uint time)
        {
            if (eventType == Foreground) TrackForeground();
            if (eventType == LocationChange && (objectId != 0 || childId != 0 || hwnd != _foreground)) return;
            _refresh();
        }

        public void Dispose()
        {
            if (_locationHook != IntPtr.Zero) UnhookWinEvent(_locationHook);
            if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
            GC.KeepAlive(_callback);
        }
    }

    internal static bool TryGetCapsuleArea(IntPtr handle, UnmanagedMethods.RECT bar, out UnmanagedMethods.RECT available,
        out UnmanagedMethods.RECT notification)
    {
        available = notification = default;
        if (handle == IntPtr.Zero) return false;
        var protectedAreas = new List<UnmanagedMethods.RECT>();
        UnmanagedMethods.EnumChildWindows(handle, (child, _) =>
        {
            if (!UnmanagedMethods.IsWindowVisible(child)) return true;
            var name = new System.Text.StringBuilder(128);
            UnmanagedMethods.GetClassName(child, name, name.Capacity);
            if ((name.ToString() is "TrayNotifyWnd" or "TrayClockWClass" or "ClockButton" or "TrayShowDesktopButtonWClass") &&
                UnmanagedMethods.GetWindowRect(child, out var rect) && Intersects(bar, rect)) protectedAreas.Add(rect);
            return true;
        }, IntPtr.Zero);
        // 检测缺失由调用方处理，避免用估算宽度覆盖通知区域。
        if (protectedAreas.Count == 0) return false;
        notification = new UnmanagedMethods.RECT
        {
            Left = Math.Max(bar.Left, protectedAreas.Min(r => r.Left)),
            Top = Math.Max(bar.Top, protectedAreas.Min(r => r.Top)),
            Right = Math.Min(bar.Right, protectedAreas.Max(r => r.Right)),
            Bottom = Math.Min(bar.Bottom, protectedAreas.Max(r => r.Bottom))
        };
        int gap = Math.Max(8, (int)Math.Ceiling(8 * GetDpiForWindow(handle) / 96.0));
        available = ExcludeNotificationArea(bar, protectedAreas, gap);
        return available.Right > available.Left && available.Bottom > available.Top;
    }

    internal static bool Intersects(UnmanagedMethods.RECT a, UnmanagedMethods.RECT b) =>
        a.Left < a.Right && a.Top < a.Bottom && b.Left < b.Right && b.Top < b.Bottom &&
        a.Left < b.Right && a.Right > b.Left && a.Top < b.Bottom && a.Bottom > b.Top;

    internal static UnmanagedMethods.RECT ExcludeNotificationArea(UnmanagedMethods.RECT bar,
        IReadOnlyList<UnmanagedMethods.RECT> protectedAreas, int gap)
    {
        var available = bar;
        bool horizontal = bar.Right - bar.Left >= bar.Bottom - bar.Top;
        gap = Math.Max(0, gap);
        foreach (var rect in protectedAreas)
        {
            if (!Intersects(bar, rect)) continue;
            if (horizontal)
            {
                if (rect.Left + (rect.Right - rect.Left) / 2 >= bar.Left + (bar.Right - bar.Left) / 2)
                    available.Right = Math.Min(available.Right, Math.Max(bar.Left, rect.Left - gap));
                else available.Left = Math.Max(available.Left, Math.Min(bar.Right, rect.Right + gap));
            }
            else
            {
                if (rect.Top + (rect.Bottom - rect.Top) / 2 >= bar.Top + (bar.Bottom - bar.Top) / 2)
                    available.Bottom = Math.Min(available.Bottom, Math.Max(bar.Top, rect.Top - gap));
                else available.Top = Math.Max(available.Top, Math.Min(bar.Bottom, rect.Bottom + gap));
            }
        }
        available.Right = Math.Max(available.Left, available.Right);
        available.Bottom = Math.Max(available.Top, available.Bottom);
        return available;
    }

    internal static bool IsChildOf(IntPtr child, IntPtr parent) =>
        child != IntPtr.Zero && parent != IntPtr.Zero && IsWindow(child) && IsWindow(parent) && GetParent(child) == parent;

    internal static bool ScreenToClient(IntPtr hwnd, int screenX, int screenY, out int clientX, out int clientY)
    {
        var point = new UnmanagedMethods.POINT { X = screenX, Y = screenY };
        bool converted = ScreenToClient(hwnd, ref point);
        clientX = point.X;
        clientY = point.Y;
        return converted;
    }

    internal static bool TryGetTaskbar(out IntPtr handle, out UnmanagedMethods.RECT taskbar, out UnmanagedMethods.RECT monitor)
    {
        taskbar = monitor = default;
        handle = FindWindow("Shell_TrayWnd", null);
        if (handle == IntPtr.Zero || !UnmanagedMethods.IsWindowVisible(handle) ||
            !UnmanagedMethods.GetWindowRect(handle, out taskbar)) return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(handle, 2), ref info)) return false;
        monitor = info.Monitor;
        // 自动隐藏任务栏退到屏幕边缘时，胶囊也收起。
        return Math.Min(taskbar.Bottom, monitor.Bottom) - Math.Max(taskbar.Top, monitor.Top) > 4 &&
            Math.Min(taskbar.Right, monitor.Right) - Math.Max(taskbar.Left, monitor.Left) > 4;
    }

    internal static bool IsFullscreenOnWindowMonitor(IntPtr ownWindow)
    {
        if (ownWindow == IntPtr.Zero) return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(ownWindow, 2), ref info) && IsFullscreen(info.Monitor, ownWindow);
    }

    internal static bool IsForegroundFullscreen()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero) return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(handle, 2), ref info) && IsFullscreenWindow(info.Monitor, handle);
    }

    internal static bool IsFullscreen(UnmanagedMethods.RECT monitor, IntPtr ownWindow)
    {
        var handle = GetForegroundWindow();
        return handle != IntPtr.Zero && handle != ownWindow && IsFullscreenWindow(monitor, handle);
    }

    internal static bool IsFullscreenWindow(UnmanagedMethods.RECT monitor, IntPtr handle)
    {
        if (!UnmanagedMethods.IsWindowVisible(handle) || IsIconic(handle) ||
            !UnmanagedMethods.GetWindowRect(handle, out var rect) || !CoversMonitor(monitor, rect)) return false;
        var name = new System.Text.StringBuilder(128);
        UnmanagedMethods.GetClassName(handle, name, name.Capacity);
        if (IsTaskbarSurfaceClass(name.ToString())) return false;
        // F11、视频播放器和无边框游戏可能仍带 WS_CAPTION / WS_THICKFRAME。
        // 最大化窗口的外框也可能越过屏幕边界，实际客户区通常只占工作区。
        var origin = new UnmanagedMethods.POINT();
        if (GetClientRect(handle, out var client) && ClientToScreen(handle, ref origin))
        {
            client.Left += origin.X;
            client.Right += origin.X;
            client.Top += origin.Y;
            client.Bottom += origin.Y;
            return CoversMonitor(monitor, client);
        }
        return (GetWindowLongPtr(handle, -16).ToInt64() & (WsCaption | WsThickFrame)) == 0;
    }

    internal static bool IsTaskbarSurfaceClass(string className) =>
        className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or
            "MultitaskingViewFrame" or "XamlExplorerHostIslandWindow" or UnmanagedMethods.OverflowPanelClassName;

    // 不同 DPI 下物理像素取整可能使某条边差 1 px。
    internal static bool CoversMonitor(UnmanagedMethods.RECT monitor, UnmanagedMethods.RECT window) =>
        monitor.Right > monitor.Left && monitor.Bottom > monitor.Top &&
        window.Left <= monitor.Left + 1 && window.Top <= monitor.Top + 1 &&
        window.Right >= monitor.Right - 1 && window.Bottom >= monitor.Bottom - 1;

    internal static bool CanKeepCurrentCapsulePosition(bool visible, UnmanagedMethods.RECT capsule,
        UnmanagedMethods.RECT taskbar, UnmanagedMethods.RECT notification) => visible &&
        capsule.Left >= taskbar.Left && capsule.Top >= taskbar.Top &&
        capsule.Right <= taskbar.Right && capsule.Bottom <= taskbar.Bottom &&
        !Intersects(capsule, notification);

    internal static (int x, int y) Place(UnmanagedMethods.RECT bar, int width, int height, double position)
    {
        position = double.IsFinite(position) ? Math.Clamp(position, 0, 1) : 1;
        // 坐标由传入的任务栏可用区域约束；刚性右边缘用于折叠/展开时保持同一锚点。
        bool horizontal = bar.Right - bar.Left >= bar.Bottom - bar.Top;
        int insetY = Math.Min(8, Math.Max(0, (bar.Bottom - bar.Top - height) / 2));
        int innerX = horizontal
            ? bar.Left + (int)Math.Round((bar.Right - bar.Left) * position) - width
            : bar.Left + (bar.Right - bar.Left - width) / 2;
        int innerY = horizontal ? bar.Top + (bar.Bottom - bar.Top - height) / 2
            : bar.Top + insetY + (int)Math.Round(Math.Max(0, bar.Bottom - bar.Top - height - 2 * insetY) * position);
        return (Math.Clamp(innerX, bar.Left, Math.Max(bar.Left, bar.Right - width)),
            Math.Clamp(innerY, bar.Top, Math.Max(bar.Top, bar.Bottom - height)));
    }
}
