using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace KeyMapADB.Core;

public sealed record GlobalKeyEventArgs(int VirtualKey, uint ScanCode, bool IsInjected, bool IsRepeat)
{
    public string KeyName => KeyNames.Get(VirtualKey);
}

public enum KeyCaptureStatus
{
    Success,
    Cancelled,
    TimedOut,
    NotRunning
}

public sealed record KeyCaptureResult(KeyCaptureStatus Status, int VirtualKey = 0, string? KeyName = null);

/// <summary>
/// Process-wide low-level keyboard hook. The hook callback only classifies the event and
/// dispatches work to the thread pool; it never blocks the Windows input pipeline.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class KeyboardHookService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_QUIT = 0x0012;
    private const uint LLKHF_INJECTED = 0x00000010;
    private const uint LLKHF_LOWER_IL_INJECTED = 0x00000020;

    private static readonly LowLevelKeyboardProc HookProcDelegate = HookCallback;
    private static readonly object StaticSync = new();
    private static KeyboardHookService? _activeInstance;

    private readonly object _lifecycleLock = new();
    private readonly object _captureLock = new();
    private readonly object _stateLock = new();
    private readonly OrderedKeyboardEventDispatcher? _inputDispatcher;
    private readonly HashSet<int> _keysDown = new();
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;
    private int _lastInstallError;
    private TaskCompletionSource<KeyCaptureResult>? _captureSource;

    public KeyboardHookService(OrderedKeyboardEventDispatcher? inputDispatcher = null)
    {
        _inputDispatcher = inputDispatcher;
    }

    /// <summary>Return true to swallow the key. Called synchronously on the hook thread.</summary>
    public Func<int, bool, bool>? ShouldSuppress { get; set; }

    /// <summary>
    /// Optional hotkey matcher. When listening, this hook is newer than the
    /// standalone hotkey hook, so it forwards keys here and swallows matches
    /// before they reach the foreground app or the mapping pipeline.
    /// Arguments: virtual key, is key down; return true to swallow.
    /// </summary>
    public Func<int, bool, bool>? HotkeyHandler { get; set; }

    public event EventHandler<GlobalKeyEventArgs>? KeyDown;
    public event EventHandler<GlobalKeyEventArgs>? KeyUp;

    public bool IsRunning
    {
        get
        {
            lock (_lifecycleLock)
            {
                return _hook != IntPtr.Zero;
            }
        }
    }

    public bool IsCapturing
    {
        get
        {
            lock (_captureLock)
            {
                return _captureSource is not null;
            }
        }
    }

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_hook != IntPtr.Zero)
            {
                return;
            }

            lock (StaticSync)
            {
                _activeInstance = this;
            }

            _lastInstallError = 0;
            using var ready = new ManualResetEventSlim(false);
            _thread = new Thread(() => HookThread(ready))
            {
                IsBackground = true,
                Name = "ADBKeyMap.KeyboardHook"
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();

            if (!ready.Wait(TimeSpan.FromSeconds(5)))
            {
                if (_threadId != 0)
                {
                    PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                }

                _thread?.Join(TimeSpan.FromSeconds(1));
                _thread = null;
                _threadId = 0;
                _hook = IntPtr.Zero;
                throw new TimeoutException("安装键盘钩子超时。");
            }

            if (_hook == IntPtr.Zero)
            {
                if (_threadId != 0)
                {
                    PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                }

                _thread?.Join(TimeSpan.FromSeconds(1));
                _thread = null;
                _threadId = 0;
                throw new Win32Exception(_lastInstallError, "无法安装全局键盘钩子。");
            }
        }
    }

    public void Stop()
    {
        lock (_lifecycleLock)
        {
            if (_thread is null)
            {
                return;
            }

            if (_threadId != 0)
            {
                PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }

            if (!_thread.Join(TimeSpan.FromSeconds(3)))
            {
                // The thread is a background thread; do not deadlock application shutdown.
            }

            _thread = null;
            _threadId = 0;
            _hook = IntPtr.Zero;
            lock (StaticSync)
            {
                if (ReferenceEquals(_activeInstance, this))
                {
                    _activeInstance = null;
                }
            }
        }

        lock (_stateLock)
        {
            _keysDown.Clear();
        }

        CancelCapture(KeyCaptureStatus.Cancelled);
    }

    public async Task<KeyCaptureResult> CaptureNextKeyAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (!IsRunning)
        {
            return new KeyCaptureResult(KeyCaptureStatus.NotRunning);
        }

        var source = new TaskCompletionSource<KeyCaptureResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_captureLock)
        {
            if (_captureSource is not null)
            {
                return new KeyCaptureResult(KeyCaptureStatus.Cancelled);
            }

            _captureSource = source;
        }

        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        delayCts.CancelAfter(timeout);
        using var registration = delayCts.Token.Register(() =>
        {
            if (source.TrySetResult(new KeyCaptureResult(KeyCaptureStatus.TimedOut)))
            {
                ClearCapture(source);
            }
        });

        return await source.Task.ConfigureAwait(false);
    }

    private void HookThread(ManualResetEventSlim ready)
    {
        try
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, HookProcDelegate, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero)
            {
                _lastInstallError = Marshal.GetLastWin32Error();
            }

            ready.Set();

            while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
        }
        finally
        {
            if (_hook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }

            ready.Set();
        }
    }

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
        {
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        var instance = _activeInstance;
        if (instance is null)
        {
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        try
        {
            var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var message = wParam.ToInt32();
            var isDown = message is WM_KEYDOWN or WM_SYSKEYDOWN;
            var isUp = message is WM_KEYUP or WM_SYSKEYUP;
            if (!isDown && !isUp)
            {
                return CallNextHookEx(instance._hook, nCode, wParam, lParam);
            }

            var vk = unchecked((int)data.vkCode);
            var injected = (data.flags & (LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED)) != 0;

            if (isDown)
            {
                bool repeat;
                lock (instance._stateLock)
                {
                    repeat = !instance._keysDown.Add(vk);
                }

                if (instance.TryCompleteCapture(vk))
                {
                    return new IntPtr(1);
                }

                if (instance.HotkeyHandler?.Invoke(vk, true) == true)
                {
                    return new IntPtr(1);
                }

                // Auto-repeat never triggers a second action; the key must be released first.
                if (repeat)
                {
                    return instance.ShouldSuppress?.Invoke(vk, injected) == true
                        ? new IntPtr(1)
                        : CallNextHookEx(instance._hook, nCode, wParam, lParam);
                }

                var suppress = instance.ShouldSuppress?.Invoke(vk, injected) == true;
                if (instance._inputDispatcher is not null)
                {
                    instance._inputDispatcher.TryPublish(
                        KeyboardInputSource.Hook,
                        vk,
                        data.scanCode,
                        injected,
                        false,
                        true);
                }
                else
                {
                    var args = new GlobalKeyEventArgs(vk, data.scanCode, injected, false);
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try
                        {
                            instance.KeyDown?.Invoke(instance, args);
                        }
                        catch
                        {
                            // Never let a subscriber break the hook callback.
                        }
                    });
                }

                return suppress ? new IntPtr(1) : CallNextHookEx(instance._hook, nCode, wParam, lParam);
            }

            lock (instance._stateLock)
            {
                instance._keysDown.Remove(vk);
            }

            instance.HotkeyHandler?.Invoke(vk, false);

            if (instance._inputDispatcher is not null)
            {
                instance._inputDispatcher.TryPublish(
                    KeyboardInputSource.Hook,
                    vk,
                    data.scanCode,
                    injected,
                    false,
                    false);
            }
            else
            {
                var upArgs = new GlobalKeyEventArgs(vk, data.scanCode, injected, false);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        instance.KeyUp?.Invoke(instance, upArgs);
                    }
                    catch
                    {
                        // Ignore subscriber failures.
                    }
                });
            }
        }
        catch
        {
            // A low-level hook must always return promptly; fall through to the next hook.
        }

        return CallNextHookEx(instance._hook, nCode, wParam, lParam);
    }

    /// <summary>Returns true when the key was consumed by key-capture mode.</summary>
    private bool TryCompleteCapture(int virtualKey)
    {
        TaskCompletionSource<KeyCaptureResult>? source;
        lock (_captureLock)
        {
            source = _captureSource;
        }

        if (source is null)
        {
            return false;
        }

        // Modifiers and non-bindable keys keep capture mode waiting.
        if (KeyNames.IsModifier(virtualKey))
        {
            return true;
        }

        if (virtualKey == 0x1B)
        {
            if (source.TrySetResult(new KeyCaptureResult(KeyCaptureStatus.Cancelled)))
            {
                ClearCapture(source);
            }

            return true;
        }

        if (!KeyNames.IsBindable(virtualKey))
        {
            return true;
        }

        if (source.TrySetResult(new KeyCaptureResult(KeyCaptureStatus.Success, virtualKey, KeyNames.Get(virtualKey))))
        {
            ClearCapture(source);
        }

        return true;
    }

    private void CancelCapture(KeyCaptureStatus status)
    {
        TaskCompletionSource<KeyCaptureResult>? source;
        lock (_captureLock)
        {
            source = _captureSource;
        }

        if (source is not null && source.TrySetResult(new KeyCaptureResult(status)))
        {
            ClearCapture(source);
        }
    }

    private void ClearCapture(TaskCompletionSource<KeyCaptureResult> source)
    {
        lock (_captureLock)
        {
            if (ReferenceEquals(_captureSource, source))
            {
                _captureSource = null;
            }
        }
    }

    public void Dispose()
    {
        Stop();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint idThread, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
