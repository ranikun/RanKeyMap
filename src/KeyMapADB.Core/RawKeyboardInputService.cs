using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace KeyMapADB.Core;

/// <summary>
/// Background keyboard listener based on Raw Input (RIDEV_INPUTSINK).
/// Unlike WH_KEYBOARD_LL this still receives keys while another application is
/// foreground, which is useful for games that block low-level hooks.
/// Raw Input cannot suppress the key; the hook remains the suppressing backend.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class RawKeyboardInputService : IDisposable
{
    private const int WM_INPUT = 0x00FF;
    private const int WM_QUIT = 0x0012;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIDEV_REMOVE = 0x00000001;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const ushort HID_USAGE_PAGE_GENERIC = 0x01;
    private const ushort HID_USAGE_GENERIC_KEYBOARD = 0x06;
    private const uint RIM_TYPEKEYBOARD = 1;
    private const ushort RI_KEY_BREAK = 0x01;

    private static readonly IntPtr HwndMessage = new(-3);
    private static readonly WndProcDelegate WndProc = WindowProc;
    private static readonly object StaticSync = new();
    private static RawKeyboardInputService? _activeInstance;

    private readonly object _lifecycleLock = new();
    private readonly object _stateLock = new();
    private readonly OrderedKeyboardEventDispatcher? _inputDispatcher;
    private readonly HashSet<int> _keysDown = new();
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _window;
    private string? _className;
    private Exception? _startException;
    private bool _registered;

    public RawKeyboardInputService(OrderedKeyboardEventDispatcher? inputDispatcher = null)
    {
        _inputDispatcher = inputDispatcher;
    }

    public event EventHandler<GlobalKeyEventArgs>? KeyDown;
    public event EventHandler<GlobalKeyEventArgs>? KeyUp;

    public bool IsRunning
    {
        get
        {
            lock (_lifecycleLock)
            {
                return _registered && _window != IntPtr.Zero;
            }
        }
    }

    public void Start()
    {
        lock (_lifecycleLock)
        {
            if (_window != IntPtr.Zero)
            {
                return;
            }

            lock (StaticSync)
            {
                _activeInstance = this;
            }

            _startException = null;
            using var ready = new ManualResetEventSlim(false);
            _thread = new Thread(() => MessageLoop(ready))
            {
                IsBackground = true,
                Name = "ADBKeyMap.RawInput"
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
                throw new TimeoutException("启动 Raw Input 键盘监听超时。");
            }

            if (_window == IntPtr.Zero || !_registered)
            {
                if (_threadId != 0)
                {
                    PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
                }

                _thread?.Join(TimeSpan.FromSeconds(1));
                _thread = null;
                _threadId = 0;
                _window = IntPtr.Zero;
                _registered = false;
                throw _startException ?? new InvalidOperationException("无法创建 Raw Input 监听窗口。");
            }
        }
    }

    public void Stop()
    {
        lock (_lifecycleLock)
        {
            if (_window == IntPtr.Zero && _thread is null)
            {
                return;
            }

            if (_threadId != 0)
            {
                PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }

            _thread?.Join(TimeSpan.FromSeconds(2));
            _thread = null;
            _threadId = 0;
            _window = IntPtr.Zero;
            _registered = false;
            lock (_stateLock)
            {
                _keysDown.Clear();
            }
        }
    }

    public void Dispose()
    {
        Stop();
        lock (StaticSync)
        {
            if (ReferenceEquals(_activeInstance, this))
            {
                _activeInstance = null;
            }
        }
    }

    private void MessageLoop(ManualResetEventSlim ready)
    {
        try
        {
            _threadId = GetCurrentThreadId();
            var instance = GetModuleHandle(null);
            var windowClass = new WindowClassEx
            {
                Size = (uint)Marshal.SizeOf<WindowClassEx>(),
                WindowProc = Marshal.GetFunctionPointerForDelegate(WndProc),
                Instance = instance,
                ClassName = "ADBKeyMapRawInput_" + Environment.ProcessId
            };
            _className = windowClass.ClassName;
            if (RegisterClassEx(ref windowClass) == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "注册 Raw Input 窗口类失败。");
            }

            _window = CreateWindowEx(
                0,
                windowClass.ClassName,
                string.Empty,
                0,
                0, 0, 0, 0,
                HwndMessage,
                IntPtr.Zero,
                instance,
                IntPtr.Zero);
            if (_window == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "创建 Raw Input 消息窗口失败。");
            }

            var devices = new[]
            {
                new RawInputDevice
                {
                    UsagePage = HID_USAGE_PAGE_GENERIC,
                    Usage = HID_USAGE_GENERIC_KEYBOARD,
                    Flags = RIDEV_INPUTSINK,
                    Target = _window
                }
            };
            if (RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RawInputDevice>()))
            {
                _registered = true;
            }
            else
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "注册 Raw Input 键盘失败。");
            }

            ready.Set();
            while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
        }
        catch (Exception ex)
        {
            _startException = ex;
            ready.Set();
        }
        finally
        {
            if (_window != IntPtr.Zero)
            {
                try
                {
                    var remove = new[]
                    {
                        new RawInputDevice
                        {
                            UsagePage = HID_USAGE_PAGE_GENERIC,
                            Usage = HID_USAGE_GENERIC_KEYBOARD,
                            Flags = RIDEV_REMOVE,
                            Target = IntPtr.Zero
                        }
                    };
                    RegisterRawInputDevices(remove, (uint)remove.Length, (uint)Marshal.SizeOf<RawInputDevice>());
                }
                catch
                {
                    // Best effort cleanup.
                }

                DestroyWindow(_window);
                _window = IntPtr.Zero;
            }

            if (!string.IsNullOrWhiteSpace(_className))
            {
                try
                {
                    UnregisterClass(_className, GetModuleHandle(null));
                }
                catch
                {
                    // Best effort cleanup.
                }

                _className = null;
            }

            lock (StaticSync)
            {
                if (ReferenceEquals(_activeInstance, this))
                {
                    _activeInstance = null;
                }
            }
        }
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == WM_INPUT)
        {
            try
            {
                _activeInstance?.ProcessRawInput(lParam);
            }
            catch
            {
                // A malformed raw packet must not kill the message loop.
            }

            return IntPtr.Zero;
        }

        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    private void ProcessRawInput(IntPtr rawInputHandle)
    {
        var headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        uint size = 0;
        if (GetRawInputData(rawInputHandle, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size == 0)
        {
            return;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(rawInputHandle, RID_INPUT, buffer, ref size, headerSize) != size)
            {
                return;
            }

            var raw = Marshal.PtrToStructure<RawInput>(buffer);
            if (raw.Header.Type != RIM_TYPEKEYBOARD)
            {
                return;
            }

            var virtualKey = raw.Keyboard.VirtualKey;
            if (virtualKey == 0 || virtualKey == 0xFFFF)
            {
                return;
            }

            var isDown = (raw.Keyboard.Flags & RI_KEY_BREAK) == 0;
            var isRepeat = false;
            lock (_stateLock)
            {
                if (isDown)
                {
                    isRepeat = !_keysDown.Add(virtualKey);
                }
                else
                {
                    _keysDown.Remove(virtualKey);
                }
            }

            if (_inputDispatcher is not null)
            {
                _inputDispatcher.TryPublish(
                    KeyboardInputSource.RawInput,
                    virtualKey,
                    raw.Keyboard.MakeCode,
                    false,
                    isRepeat,
                    isDown);
            }
            else
            {
                var args = new GlobalKeyEventArgs(virtualKey, raw.Keyboard.MakeCode, false, isRepeat);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    if (isDown)
                    {
                        KeyDown?.Invoke(this, args);
                    }
                    else
                    {
                        KeyUp?.Invoke(this, args);
                    }
                });
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClassEx
    {
        public uint Size;
        public uint Style;
        public IntPtr WindowProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public IntPtr Device;
        public IntPtr WParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawKeyboard
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VirtualKey;
        public uint Message;
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInput
    {
        public RawInputHeader Header;
        public RawKeyboard Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int PointX;
        public int PointY;
        public uint Private;
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WindowClassEx windowClass);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string className, IntPtr instance);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        RawInputDevice[] devices,
        uint count,
        uint size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(
        IntPtr rawInput,
        uint command,
        IntPtr data,
        ref uint size,
        uint headerSize);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out NativeMessage message, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref NativeMessage message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref NativeMessage message);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint threadId, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}
