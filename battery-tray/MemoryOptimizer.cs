using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BatteryTray;

/// <summary>窗口全部收起后修剪一次工作集，不启动常驻轮询定时器。</summary>
internal static class MemoryOptimizer
{
    private static readonly HashSet<Window> Windows = new();
    private static DispatcherTimer? _pending;

    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    internal static void Track(Window window)
    {
        if (!Windows.Add(window)) return;
        window.IsVisibleChanged += VisibilityChanged;
        window.Closed += WindowClosed;
    }

    private static void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => Schedule();

    private static void WindowClosed(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            window.IsVisibleChanged -= VisibilityChanged;
            window.Closed -= WindowClosed;
            Windows.Remove(window);
        }
        Schedule();
    }

    private static void Schedule()
    {
        _pending?.Stop();
        if (Application.Current == null || Windows.Any(w => w.IsVisible)) return;
        _pending ??= new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _pending.Tick -= TrimOnce;
        _pending.Tick += TrimOnce;
        _pending.Start();
    }

    private static void TrimOnce(object? sender, EventArgs e)
    {
        _pending?.Stop();
        if (Windows.Any(w => w.IsVisible)) return;
        try
        {
            using var process = Process.GetCurrentProcess();
            if (process.WorkingSet64 < 40L * 1024 * 1024) return;
            SetProcessWorkingSetSize(process.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch { /* 换出页失败不影响应用。 */ }
    }

    internal static void Stop() => _pending?.Stop();
}
