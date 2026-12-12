using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;

namespace KeyMapADB.Core;

public enum RunnerState
{
    Stopped,
    Running,
    Paused
}

public sealed record TriggerResult(
    string MappingId,
    string MappingName,
    int VirtualKey,
    bool Success,
    int Count,
    TimeSpan Duration,
    string? Error);

public sealed class MappingRunner : IAsyncDisposable
{
    private readonly AdbService _adb;
    private readonly ILogSink _log;
    private readonly object _sync = new();
    private readonly ConcurrentDictionary<string, byte> _activeMappings = new();
    private readonly ConcurrentDictionary<string, long> _lastTriggerTicks = new();
    private Channel<TriggerRequest>? _channel;
    private CancellationTokenSource? _cts;
    private Task? _worker;
    private string? _serial;
    private int? _screenWidth;
    private int? _screenHeight;

    public MappingRunner(AdbService adb, ILogSink? log = null)
    {
        _adb = adb;
        _log = log ?? NullLogSink.Instance;
    }

    public RunnerState State { get; private set; } = RunnerState.Stopped;
    public string? Serial => _serial;
    public int? ScreenWidth => _screenWidth;
    public int? ScreenHeight => _screenHeight;
    public int QueuedCount => _channel?.Reader.Count ?? 0;
    public int MinTriggerIntervalMs { get; set; } = 80;

    public event EventHandler<RunnerState>? StateChanged;
    public event EventHandler<TriggerResult>? Completed;

    public void Start(string serial, int? screenWidth, int? screenHeight)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        lock (_sync)
        {
            if (State == RunnerState.Running)
            {
                throw new InvalidOperationException("监听已在运行。");
            }

            if (State == RunnerState.Paused && string.Equals(_serial, serial, StringComparison.Ordinal))
            {
                _screenWidth = screenWidth;
                _screenHeight = screenHeight;
                State = RunnerState.Running;
                StateChanged?.Invoke(this, State);
                return;
            }

            _serial = serial;
            _screenWidth = screenWidth;
            _screenHeight = screenHeight;
            _activeMappings.Clear();
            _lastTriggerTicks.Clear();

            _channel = Channel.CreateBounded<TriggerRequest>(new BoundedChannelOptions(64)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            });
            _cts = new CancellationTokenSource();
            State = RunnerState.Running;
        }

        _worker = Task.Run(() => WorkerLoopAsync(_channel.Reader, _cts.Token));
        StateChanged?.Invoke(this, State);
        _log.Log(LogLevel.Success, $"监听已启动，目标设备 {serial}。");
    }

    public void Pause()
    {
        lock (_sync)
        {
            if (State != RunnerState.Running)
            {
                return;
            }

            State = RunnerState.Paused;
        }

        StateChanged?.Invoke(this, State);
        _log.Log(LogLevel.Info, "监听已暂停，不再触发新的点击。");
    }

    public void Resume()
    {
        lock (_sync)
        {
            if (State != RunnerState.Paused)
            {
                return;
            }

            State = RunnerState.Running;
        }

        StateChanged?.Invoke(this, State);
        _log.Log(LogLevel.Info, "监听已继续。");
    }

    public async Task StopAsync()
    {
        Task? worker;
        CancellationTokenSource? cts;
        Channel<TriggerRequest>? channel;
        lock (_sync)
        {
            if (State == RunnerState.Stopped)
            {
                return;
            }

            State = RunnerState.Stopped;
            worker = _worker;
            cts = _cts;
            channel = _channel;
            _worker = null;
            _cts = null;
            _channel = null;
        }

        try
        {
            cts?.Cancel();
            channel?.Writer.TryComplete();
            if (worker is not null)
            {
                await Task.WhenAny(worker, Task.Delay(TimeSpan.FromSeconds(6))).ConfigureAwait(false);
            }
        }
        finally
        {
            cts?.Dispose();
            _activeMappings.Clear();
            _lastTriggerTicks.Clear();
            StateChanged?.Invoke(this, RunnerState.Stopped);
            _log.Log(LogLevel.Info, "监听已停止。");
        }
    }

    public bool TryEnqueue(MappingItem mapping)
    {
        if (State != RunnerState.Running || !mapping.Enabled || mapping.VirtualKey <= 0)
        {
            return false;
        }

        var channel = _channel;
        if (channel is null)
        {
            return false;
        }

        var now = Stopwatch.GetTimestamp();
        if (MinTriggerIntervalMs > 0 &&
            _lastTriggerTicks.TryGetValue(mapping.Id, out var last))
        {
            var elapsedMs = (now - last) * 1000d / Stopwatch.Frequency;
            if (elapsedMs < MinTriggerIntervalMs)
            {
                _log.Log(LogLevel.Debug, $"忽略过快的重复触发：{mapping.Name}（{elapsedMs:0} ms）");
                return false;
            }
        }

        if (!_activeMappings.TryAdd(mapping.Id, 0))
        {
            _log.Log(LogLevel.Debug, $"映射仍在执行，忽略本次触发：{mapping.Name}");
            return false;
        }

        _lastTriggerTicks[mapping.Id] = now;
        var request = new TriggerRequest(
            mapping.Id,
            string.IsNullOrWhiteSpace(mapping.Name) ? "未命名映射" : mapping.Name,
            mapping.VirtualKey,
            mapping.X,
            mapping.Y,
            mapping.Count,
            mapping.IntervalMs,
            _serial ?? string.Empty,
            _screenWidth,
            _screenHeight);

        if (!channel.Writer.TryWrite(request))
        {
            _activeMappings.TryRemove(mapping.Id, out _);
            _log.Log(LogLevel.Warning, $"触发队列已满，已丢弃：{mapping.Name}");
            return false;
        }

        return true;
    }

    private async Task WorkerLoopAsync(ChannelReader<TriggerRequest> reader, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var request in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                await ExecuteAsync(request, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            _log.Log(LogLevel.Error, $"触发工作线程异常：{ex.Message}");
        }
    }

    private async Task ExecuteAsync(TriggerRequest request, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        _log.Log(LogLevel.Info,
            $"触发 {request.MappingName}（{KeyNames.Get(request.VirtualKey)}）→ ({request.X}, {request.Y}) ×{request.Count}" +
            (request.Count > 1 ? $"，间隔 {request.IntervalMs} ms" : string.Empty));

        try
        {
            await _adb.TapAsync(
                request.Serial,
                request.X,
                request.Y,
                request.Count,
                request.IntervalMs,
                request.ScreenWidth,
                request.ScreenHeight,
                cancellationToken).ConfigureAwait(false);

            stopwatch.Stop();
            _log.Log(LogLevel.Success,
                $"{request.MappingName} 完成，用时 {stopwatch.ElapsedMilliseconds} ms。");
            Completed?.Invoke(this, new TriggerResult(
                request.MappingId, request.MappingName, request.VirtualKey, true,
                request.Count, stopwatch.Elapsed, null));
        }
        catch (OperationCanceledException)
        {
            _log.Log(LogLevel.Debug, $"{request.MappingName} 已取消。");
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            _log.Log(LogLevel.Error, $"{request.MappingName} 执行失败：{ex.Message}");
            Completed?.Invoke(this, new TriggerResult(
                request.MappingId, request.MappingName, request.VirtualKey, false,
                request.Count, stopwatch.Elapsed, ex.Message));
        }
        finally
        {
            _activeMappings.TryRemove(request.MappingId, out _);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    private sealed record TriggerRequest(
        string MappingId,
        string MappingName,
        int VirtualKey,
        int X,
        int Y,
        int Count,
        int IntervalMs,
        string Serial,
        int? ScreenWidth,
        int? ScreenHeight);
}