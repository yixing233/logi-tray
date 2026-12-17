using Microsoft.Win32;
using System.Windows.Interop;
using System.Windows.Threading;

namespace BatteryTray;

/// <summary>
/// 插拔、休眠恢复和会话切换时立即刷新一次；定时器仍然保留，作为设备静默
/// 唤醒或系统未发出通知时的兜底。事件在后台线程触发，统一转回 UI 调度器。
/// </summary>
internal sealed class DeviceEventMonitor : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Action _refresh;
    private readonly Action _settingsChanged;
    private readonly System.Windows.Forms.Timer _debounce;
    private readonly HwndSource _messageWindow;
    private bool _disposed;

    public DeviceEventMonitor(Dispatcher dispatcher, Action refresh, Action settingsChanged)
    {
        _dispatcher = dispatcher;
        _refresh = refresh;
        _settingsChanged = settingsChanged;
        _debounce = new System.Windows.Forms.Timer { Interval = 350 };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            if (!_disposed) _refresh();
        };
        // WM_DEVICECHANGE 广播只发给顶层窗口，message-only 窗口收不到。
        // 这里建一个不可见、不激活的顶层窗口，仅用于接收广播。
        const int WS_POPUP = unchecked((int)0x80000000);
        const int WS_EX_TOOLWINDOW = 0x00000080;
        const int WS_EX_NOACTIVATE = 0x08000000;
        var parameters = new HwndSourceParameters("battery-tray · device events")
        {
            Width = 0,
            Height = 0,
            WindowStyle = WS_POPUP,
            ExtendedWindowStyle = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
        };
        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(OnWindowMessage);
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmDeviceChange = 0x0219;
        if (msg == WmDeviceChange) QueueRefresh();
        return IntPtr.Zero;
    }
    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is PowerModes.Resume or PowerModes.StatusChange) QueueRefresh();
    }
    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon)
            QueueRefresh();
    }
    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e) => QueueSettingsChanged();

    private void QueueRefresh()
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_disposed) return;
            _debounce.Stop();
            _debounce.Start();
        }));
    }

    private void QueueSettingsChanged()
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!_disposed) _settingsChanged();
        }));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _messageWindow.RemoveHook(OnWindowMessage);
        _messageWindow.Dispose();
        _debounce.Stop();
        _debounce.Dispose();
    }
}
