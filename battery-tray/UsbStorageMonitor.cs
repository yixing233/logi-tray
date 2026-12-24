using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace BatteryTray;

/// <summary>
/// 在窗口可见期间每秒读取 USB 存储活动。首次样本建立基线，后续样本发布速率。
/// </summary>
internal sealed class UsbStorageMonitor : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly UsbStorageReader? _reader;
    private readonly Func<UsbStorageSnapshot> _read;
    private readonly DispatcherTimer _timer;
    private bool _active;
    private bool _running;
    private bool _pending;
    private bool _disposed;
    private int _generation;

    public event Action<UsbStorageSnapshot>? Updated;

    internal UsbStorageMonitor(Func<UsbStorageSnapshot>? read = null, TimeSpan? interval = null)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _reader = read == null ? new UsbStorageReader() : null;
        _read = read ?? _reader!.Read;

        TimeSpan effectiveInterval = interval ?? TimeSpan.FromSeconds(1);
        if (effectiveInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval));

        _timer = new DispatcherTimer(
            effectiveInterval,
            DispatcherPriority.Background,
            (_, _) => RequestRefresh(),
            _dispatcher);
    }

    internal void Start()
    {
        _dispatcher.VerifyAccess();
        if (_disposed || _active) return;

        _active = true;
        _generation++;
        _reader?.ResetBaseline();
        _timer.Start();
        RequestRefresh();
    }

    internal void Pause()
    {
        _dispatcher.VerifyAccess();
        if (!_active) return;

        _active = false;
        _pending = false;
        _generation++;
        _timer.Stop();
        _reader?.ResetBaseline();
    }

    internal void RequestRefresh()
    {
        _dispatcher.VerifyAccess();
        if (!_active || _disposed) return;
        if (_running)
        {
            _pending = true;
            return;
        }

        _running = true;
        int generation = _generation;
        _ = Task.Run(() =>
        {
            UsbStorageSnapshot snapshot;
            try
            {
                snapshot = _read();
            }
            catch (Exception ex)
            {
                snapshot = new UsbStorageSnapshot
                {
                    SampledAt = DateTimeOffset.Now,
                    Error = $"USB 存储采样失败: {ex.Message}",
                };
            }

            if (!_dispatcher.HasShutdownStarted)
                _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Complete(snapshot, generation)));
        });
    }

    private void Complete(UsbStorageSnapshot snapshot, int generation)
    {
        _running = false;
        if (_disposed || !_active) return;

        if (generation == _generation)
        {
            try
            {
                Updated?.Invoke(snapshot);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"USB storage publish failed: {ex}");
            }
        }
        if (_pending)
        {
            _pending = false;
            RequestRefresh();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _active = false;
        _pending = false;
        _generation++;
        _timer.Stop();
        _reader?.Dispose();
    }
}
