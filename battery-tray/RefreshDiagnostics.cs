using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using BatteryTray.Shared;

namespace BatteryTray;

/// <summary>
/// 可选刷新诊断。默认关闭；启用后写入有界内存队列，由后台任务按 JSONL 落盘。
/// 写入失败不会向刷新链路抛异常，队列满时淘汰旧记录以控制内存占用。
/// </summary>
internal static class RefreshDiagnostics
{
    private static readonly object Gate = new();
    private static Session? _current;

    internal static bool IsEnabled => Volatile.Read(ref _current) != null;

    internal static IDisposable Enable(string? directory = null, int capacity = 512,
        long maxFileBytes = 5 * 1024 * 1024)
    {
        try
        {
            string path = directory ?? Path.Combine(AppIdentity.DataDirectory, "diagnostics");
            var session = new Session(path, capacity, maxFileBytes);
            Session? previous;
            lock (Gate)
            {
                previous = _current;
                _current = session;
            }
            previous?.Dispose();
            return new EnableHandle(session);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"Refresh diagnostics disabled: {ex.GetType().Name}");
            return NoopHandle.Instance;
        }
    }

    internal static void ProviderCompleted(long roundId, string trigger, string providerId,
        TimeSpan duration, int readingCount, int onlineCount, bool timedOut,
        string? errorType = null, int? hResult = null)
    {
        Write(new DiagnosticEvent
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Kind = "provider",
            Round = roundId,
            Trigger = trigger,
            Provider = providerId,
            DurationMs = Milliseconds(duration),
            Readings = readingCount,
            Online = onlineCount,
            TimedOut = timedOut,
            ErrorType = errorType,
            HResult = hResult,
        });
    }

    internal static void SnapshotPublished(long roundId, string trigger, TimeSpan duration,
        int readingCount, int changedCount, bool complete)
    {
        Write(new DiagnosticEvent
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Kind = "snapshot",
            Round = roundId,
            Trigger = trigger,
            DurationMs = Milliseconds(duration),
            Readings = readingCount,
            ChangedCount = changedCount,
            Complete = complete,
        });
    }

    internal static void UiUpdated(long roundId, string consumer, TimeSpan duration,
        bool changed, string? outcome = null)
    {
        Write(new DiagnosticEvent
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Kind = "ui",
            Round = roundId,
            Consumer = consumer,
            DurationMs = Milliseconds(duration),
            Changed = changed,
            Outcome = outcome,
        });
    }

    internal static void ScheduleUpdated(long roundId, string scope, string reason, TimeSpan nextDelay)
    {
        Write(new DiagnosticEvent
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Kind = "schedule",
            Round = roundId,
            Scope = scope,
            Reason = reason,
            NextDelayMs = Milliseconds(nextDelay),
        });
    }

    internal static void Error(string scope, Exception exception, long? roundId = null)
    {
        Write(new DiagnosticEvent
        {
            TimestampUtc = DateTimeOffset.UtcNow,
            Kind = "error",
            Round = roundId,
            Scope = scope,
            ErrorType = exception.GetType().FullName,
            HResult = exception.HResult,
        });
    }

    private static void Write(DiagnosticEvent entry) =>
        Volatile.Read(ref _current)?.TryWrite(entry);

    private static double Milliseconds(TimeSpan duration) =>
        Math.Round(Math.Max(0, duration.TotalMilliseconds), 3);

    private sealed class EnableHandle(Session session) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            bool release = false;
            lock (Gate)
            {
                if (ReferenceEquals(_current, session))
                {
                    _current = null;
                    release = true;
                }
            }
            if (release) session.Dispose();
        }
    }

    private sealed class NoopHandle : IDisposable
    {
        internal static readonly NoopHandle Instance = new();
        public void Dispose() { }
    }

    private sealed class Session : IDisposable
    {
        private const int RetainedFiles = 12;
        private static readonly TimeSpan Retention = TimeSpan.FromDays(7);
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        private readonly string _directory;
        private readonly long _maxFileBytes;
        private readonly Channel<DiagnosticEvent> _channel;
        private readonly Task _writerTask;
        private StreamWriter? _writer;
        private DateOnly _segmentDate;
        private int _segment;
        private int _disposed;

        internal Session(string directory, int capacity, long maxFileBytes)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (maxFileBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxFileBytes));
            _directory = Path.GetFullPath(directory);
            _maxFileBytes = maxFileBytes;
            Directory.CreateDirectory(_directory);
            PruneOldFiles();
            _channel = Channel.CreateBounded<DiagnosticEvent>(new BoundedChannelOptions(capacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest,
            });
            TryWrite(new DiagnosticEvent
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Kind = "session",
                Outcome = "started",
            });
            _writerTask = Task.Run(WriteLoopAsync);
        }

        internal void TryWrite(DiagnosticEvent entry)
        {
            try
            {
                _channel.Writer.TryWrite(entry);
            }
            catch
            {
                // 诊断链路不得影响刷新主流程。
            }
        }

        private async Task WriteLoopAsync()
        {
            try
            {
                await foreach (DiagnosticEvent entry in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
                {
                    EnsureWriter(DateTime.Now);
                    string line = JsonSerializer.Serialize(entry, JsonOptions);
                    await _writer!.WriteLineAsync(line).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                // 磁盘空间、权限或外部占用变化只终止本次日志写入。
            }
        }

        private void EnsureWriter(DateTime now)
        {
            DateOnly today = DateOnly.FromDateTime(now);
            if (_writer != null && _segmentDate == today &&
                _writer.BaseStream.Length < _maxFileBytes)
                return;

            CloseWriter();
            if (_segmentDate != today)
            {
                _segmentDate = today;
                _segment = 0;
            }
            else
            {
                _segment++;
            }
            while (true)
            {
                string path = SegmentPath(_segmentDate, _segment);
                var info = new FileInfo(path);
                if (!info.Exists || info.Length < _maxFileBytes)
                {
                    var stream = new FileStream(path, FileMode.Append, FileAccess.Write,
                        FileShare.ReadWrite, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    _writer = new StreamWriter(stream, new UTF8Encoding(false))
                    {
                        AutoFlush = true,
                    };
                    return;
                }
                _segment++;
            }
        }

        private string SegmentPath(DateOnly date, int segment)
        {
            string dateText = date.ToString("yyyyMMdd");
            string name = segment == 0 ? $"refresh-{dateText}.jsonl" : $"refresh-{dateText}-{segment}.jsonl";
            return Path.Combine(_directory, name);
        }

        private void PruneOldFiles()
        {
            try
            {
                DateTime cutoff = DateTime.UtcNow - Retention;
                var files = new DirectoryInfo(_directory)
                    .EnumerateFiles("refresh-*.jsonl")
                    .OrderByDescending(file => file.LastWriteTimeUtc)
                    .ToList();
                for (int index = 0; index < files.Count; index++)
                {
                    if (index >= RetainedFiles || files[index].LastWriteTimeUtc < cutoff)
                        files[index].Delete();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 清理旧诊断文件失败不影响新日志写入。
            }
        }

        private void CloseWriter()
        {
            _writer?.Dispose();
            _writer = null;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _channel.Writer.TryComplete();
            try
            {
                if (!_writerTask.Wait(TimeSpan.FromSeconds(2)))
                    Debug.WriteLine("Refresh diagnostics writer did not drain before exit.");
            }
            catch (AggregateException)
            {
                // 写盘失败已由后台循环处理。
            }
            finally
            {
                CloseWriter();
            }
        }
    }

    private sealed class DiagnosticEvent
    {
        public DateTimeOffset TimestampUtc { get; init; }
        public string Kind { get; init; } = "";
        public long? Round { get; init; }
        public string? Trigger { get; init; }
        public string? Provider { get; init; }
        public string? Consumer { get; init; }
        public string? Scope { get; init; }
        public double? DurationMs { get; init; }
        public int? Readings { get; init; }
        public int? Online { get; init; }
        public int? ChangedCount { get; init; }
        public bool? Changed { get; init; }
        public bool? TimedOut { get; init; }
        public bool? Complete { get; init; }
        public string? ErrorType { get; init; }
        public int? HResult { get; init; }
        public double? NextDelayMs { get; init; }
        public string? Reason { get; init; }
        public string? Outcome { get; init; }
    }
}
