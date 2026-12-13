using KeyMapADB.Core;
using Xunit;

namespace KeyMapADB.Core.Tests;

public class OrderedKeyboardEventDispatcherTests
{
    [Fact]
    public void PreservesEventOrderThroughSingleConsumer()
    {
        using var dispatcher = new OrderedKeyboardEventDispatcher(256);
        using var done = new ManualResetEventSlim(false);
        var received = new List<int>();

        dispatcher.KeyDown += args =>
        {
            lock (received)
            {
                received.Add(args.VirtualKey);
                if (received.Count == 100)
                {
                    done.Set();
                }
            }
        };

        for (var i = 0; i < 100; i++)
        {
            Assert.True(dispatcher.TryPublish(
                i % 2 == 0 ? KeyboardInputSource.Hook : KeyboardInputSource.RawInput,
                1000 + i,
                0,
                false,
                false,
                true));
        }

        Assert.True(done.Wait(TimeSpan.FromSeconds(3)));
        lock (received)
        {
            Assert.Equal(Enumerable.Range(1000, 100), received);
        }
    }
}
