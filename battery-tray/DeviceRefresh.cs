using System.Windows.Threading;

namespace BatteryTray;

/// <summary>同一时间只让一轮读取访问接收器。状态和结果只在 UI 线程处理。</summary>
internal sealed class DeviceRefresh(Action<List<DeviceReading>> publish,
    Func<List<DeviceReading>>? read = null, DeviceReading? initial = null) : IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private IReadOnlyList<DeviceReading> _previous = initial == null ? [] : [initial];
    private DispatcherTimer? _retry;
    private enum Trigger { Poll, Manual, Change }
    private Trigger? _running;
    private bool _pending;
    private bool _stopped;

    internal void Request() => Start(Trigger.Manual);
    internal void Poll() => Start(Trigger.Poll);
    internal void DeviceChanged() => Start(Trigger.Change);

    private void Start(Trigger trigger)
    {
        _dispatcher.VerifyAccess();
        if (_stopped) return;
        if (_running != null)
        {
            // 同一轮手动点击和定时轮询可以合并；刚发生的插拔、唤醒不能被旧结果覆盖。
            _pending |= trigger == Trigger.Change || (trigger == Trigger.Manual && _running == Trigger.Poll);
            return;
        }
        _retry?.Stop();
        _running = trigger;
        var previous = _previous;
        _ = Task.Run(() =>
        {
            List<DeviceReading> readings;
            try { readings = (read ?? DeviceReader.ReadCurrent)(); }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Device polling failed: {ex}");
                readings = [];
            }
            DevicePresence.Reconcile(previous, readings, DateTime.Now);
            if (read == null)
            {
                try { BatteryTimeline.Apply(readings); }
                catch (Exception ex) { Console.Error.WriteLine($"Battery history failed: {ex}"); }
            }
            if (!_dispatcher.HasShutdownStarted)
                _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Complete(readings)));
        });
    }

    private void Complete(List<DeviceReading> readings)
    {
        if (_stopped) return;
        _previous = readings;
        publish(readings);
        _running = null;
        if (_stopped) return;
        if (_pending)
        {
            _pending = false;
            Start(Trigger.Change);
        }
        else if (readings.Any(r => r.IsRetrying))
        {
            _retry ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background,
                (_, _) => Poll(), _dispatcher);
            _retry.Start();
        }
    }

    public void Dispose()
    {
        _stopped = true;
        _retry?.Stop();
    }
}
