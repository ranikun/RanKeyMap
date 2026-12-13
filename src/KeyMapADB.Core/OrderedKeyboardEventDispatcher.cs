using System.Threading.Channels;

namespace KeyMapADB.Core;

public enum KeyboardInputSource
{
    Hook,
    RawInput
}

public sealed record OrderedKeyEventArgs(
    KeyboardInputSource Source,
    int VirtualKey,
    uint ScanCode,
    bool IsInjected,
    bool IsRepeat,
    bool IsDown);

/// <summary>
/// Serializes key events from the low-level hook and Raw Input through one
/// bounded channel and one consumer. Producers use TryWrite only and never
/// wait for the consumer, so a full queue cannot stall the hook callback.
/// </summary>
public sealed class OrderedKeyboardEventDispatcher : IDisposable
{
    public const int DefaultCapacity = 2048;

    private readonly Channel<OrderedKeyEventArgs> _channel;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _consumer;
    private long _dropped;
    private long _reportedDropped;
    private int _disposed;

    public OrderedKeyboardEventDispatcher(int capacity = DefaultCapacity)
    {
        if (capacity < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity));
        }

        _channel = Channel.CreateBounded<OrderedKeyEventArgs>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });
        _consumer = Task.Run(ConsumeAsync);
    }

    public event Action<OrderedKeyEventArgs>? KeyDown;
    public event Action<OrderedKeyEventArgs>? KeyUp;

    /// <summary>Raised when events were dropped because the bounded queue was full.</summary>
    public event Action<long>? EventsDropped;

    public long DroppedCount => Interlocked.Read(ref _dropped);

    /// <summary>
    /// Non-blocking producer entry point. Returns false when the queue is full;
    /// the event is then intentionally dropped and counted.
    /// </summary>
    public bool TryPublish(
        KeyboardInputSource source,
        int virtualKey,
        uint scanCode,
        bool isInjected,
        bool isRepeat,
        bool isDown)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return false;
        }

        var args = new OrderedKeyEventArgs(
            source,
            virtualKey,
            scanCode,
            isInjected,
            isRepeat,
            isDown);

        if (_channel.Writer.TryWrite(args))
        {
            return true;
        }

        var total = Interlocked.Increment(ref _dropped);
        var reported = Volatile.Read(ref _reportedDropped);
        if (total == 1 || total - reported >= 100)
        {
            Interlocked.Exchange(ref _reportedDropped, total);
            try
            {
                EventsDropped?.Invoke(total);
            }
            catch
            {
                // Logging must never break the hook producer.
            }
        }

        return false;
    }

    private async Task ConsumeAsync()
    {
        try
        {
            await foreach (var args in _channel.Reader
                               .ReadAllAsync(_cts.Token)
                               .ConfigureAwait(false))
            {
                try
                {
                    if (args.IsDown)
                    {
                        KeyDown?.Invoke(args);
                    }
                    else
                    {
                        KeyUp?.Invoke(args);
                    }
                }
                catch
                {
                    // A subscriber failure must not stop ordered dispatch.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _channel.Writer.TryComplete();
        _cts.Cancel();
        _consumer.ContinueWith(_ => _cts.Dispose(), TaskScheduler.Default);
    }
}
