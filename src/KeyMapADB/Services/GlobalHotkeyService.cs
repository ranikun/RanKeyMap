using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace KeyMapADB.Services;

/// <summary>
/// Global shortcut matcher. Single-key and modifier combinations use
/// RegisterHotKey (reliable while the mapping hook is active); combinations
/// containing multiple ordinary keys use a low-level hook.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_HOTKEY = 0x0312;
    private const int ToggleId = 0x5241;
    private const int StopId = 0x5242;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_QUIT = 0x0012;
    private const uint VkShift = 0x10;
    private const uint VkControl = 0x11;
    private const uint VkMenu = 0x12;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;

    private readonly Action _toggle;
    private readonly Action _stop;
    private readonly LowLevelKeyboardProc _hookProc;
    private readonly HwndSource _hotkeySource;
    private readonly HashSet<uint> _pressed = new();
    private readonly object _stateLock = new();

    private HotkeySpec? _toggleSpec;
    private HotkeySpec? _stopSpec;
    private bool _triggered;
    private bool _suspended;
    private bool _toggleRegistered;
    private bool _stopRegistered;
    private bool _disposed;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;

    public GlobalHotkeyService(Action toggle, Action stop)
    {
        _toggle = toggle;
        _stop = stop;
        _hookProc = HookCallback;

        var parameters = new HwndSourceParameters("RanKeyMap.HotkeyMessages")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
            WindowStyle = 0
        };
        _hotkeySource = new HwndSource(parameters);
        _hotkeySource.AddHook(HotkeyMessageHook);

        if (!StartHookThread())
        {
            _hotkeySource.RemoveHook(HotkeyMessageHook);
            _hotkeySource.Dispose();
            throw new InvalidOperationException("无法安装全局快捷键键盘钩子。");
        }
    }

    private bool StartHookThread()
    {
        using var ready = new ManualResetEventSlim(false);
        _thread = new Thread(() => HookThread(ready))
        {
            IsBackground = true,
            Name = "RanKeyMap.HotkeyHook"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();

        if (ready.Wait(TimeSpan.FromSeconds(5)) && _hook != IntPtr.Zero)
        {
            return true;
        }

        StopHookThread();
        return false;
    }

    private void StopHookThread()
    {
        if (_threadId != 0)
        {
            PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }

        _thread?.Join(TimeSpan.FromSeconds(3));
        _thread = null;
        _threadId = 0;
        _hook = IntPtr.Zero;
    }

    /// <summary>
    /// Reinstall after the mapping keyboard hook has started. Windows calls the
    /// most recently installed low-level hook first; this keeps multi-key
    /// shortcuts above the mapping hook and lets them suppress their keys.
    /// </summary>
    public void ReinstallOwnHook()
    {
        if (_disposed)
        {
            return;
        }

        StopHookThread();
        lock (_stateLock)
        {
            _pressed.Clear();
            _triggered = false;
        }

        StartHookThread();
    }

    /// <summary>
    /// Applies two shortcut strings. Returns a user-facing error, or null.
    /// While the settings recorder is active the shortcuts are parsed but not
    /// evaluated until <see cref="SetSuspended"/> is turned off.
    /// </summary>
    public string? Apply(string toggleText, string stopText)
    {
        var errors = new List<string>();
        HotkeySpec? toggle = null;
        HotkeySpec? stop = null;

        var toggleValue = toggleText?.Trim() ?? string.Empty;
        var stopValue = stopText?.Trim() ?? string.Empty;

        if (toggleValue.Length > 0)
        {
            if (TryParse(toggleValue, out var parsed, out var error))
            {
                toggle = parsed;
            }
            else
            {
                errors.Add($"开始/暂停监听：{error}");
            }
        }

        if (stopValue.Length > 0)
        {
            if (TryParse(stopValue, out var parsed, out var error))
            {
                stop = parsed;
            }
            else
            {
                errors.Add($"停止监听：{error}");
            }
        }

        if (toggle is not null && stop is not null && toggle.Overlaps(stop))
        {
            errors.Add("开始/暂停监听与停止监听不能使用相同或互相包含的快捷键。");
            toggle = null;
            stop = null;
        }

        lock (_stateLock)
        {
            _toggleSpec = toggle;
            _stopSpec = stop;
            _pressed.Clear();
            _triggered = false;
        }

        UnregisterSimpleHotkeys();
        if (!_suspended)
        {
            RegisterSimpleHotkeys(errors);
        }

        return errors.Count == 0 ? null : string.Join("；", errors);
    }

    public void SetSuspended(bool suspended)
    {
        lock (_stateLock)
        {
            _suspended = suspended;
            _pressed.Clear();
            _triggered = false;
        }

        if (suspended)
        {
            UnregisterSimpleHotkeys();
        }
        else
        {
            RegisterSimpleHotkeys(null);
        }
    }

    /// <summary>
    /// While the mapping keyboard hook is running it is the first hook in the
    /// Windows chain and forwards keys through <see cref="HandleKey"/>. The
    /// standalone hook is then disabled to avoid a second conflicting hook.
    /// </summary>
    private IntPtr HotkeyMessageHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY)
        {
            return IntPtr.Zero;
        }

        handled = true;
        var id = wParam.ToInt32();
        if (id == ToggleId)
        {
            _toggle();
        }
        else if (id == StopId)
        {
            _stop();
        }

        return IntPtr.Zero;
    }

    private void RegisterSimpleHotkeys(List<string>? errors)
    {
        var toggle = _toggleSpec;
        if (toggle is { IsSingleKey: true })
        {
            if (RegisterHotKey(
                    _hotkeySource.Handle,
                    ToggleId,
                    toggle.Modifiers | ModNoRepeat,
                    toggle.MainKey))
            {
                _toggleRegistered = true;
            }
            else
            {
                errors?.Add("开始/暂停监听快捷键注册失败，可能已被其他程序占用。");
            }
        }

        var stop = _stopSpec;
        if (stop is { IsSingleKey: true })
        {
            if (RegisterHotKey(
                    _hotkeySource.Handle,
                    StopId,
                    stop.Modifiers | ModNoRepeat,
                    stop.MainKey))
            {
                _stopRegistered = true;
            }
            else
            {
                errors?.Add("停止监听快捷键注册失败，可能已被其他程序占用。");
            }
        }
    }

    private void UnregisterSimpleHotkeys()
    {
        if (_toggleRegistered)
        {
            UnregisterHotKey(_hotkeySource.Handle, ToggleId);
            _toggleRegistered = false;
        }

        if (_stopRegistered)
        {
            UnregisterHotKey(_hotkeySource.Handle, StopId);
            _stopRegistered = false;
        }
    }

    private void HookThread(ManualResetEventSlim ready)
    {
        try
        {
            _threadId = GetCurrentThreadId();
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, GetModuleHandle(null), 0);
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

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
        {
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        var message = wParam.ToInt32();
        if (message is not (WM_KEYDOWN or WM_SYSKEYDOWN or WM_KEYUP or WM_SYSKEYUP))
        {
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
        bool handleOwnHook;
        lock (_stateLock)
        {
            handleOwnHook = !_suspended;
        }

        if (!handleOwnHook)
        {
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        var suppress = HandleKey((int)info.VkCode, message is WM_KEYDOWN or WM_SYSKEYDOWN);
        return suppress
            ? new IntPtr(1)
            : CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>
    /// Called by the mapping keyboard hook while listening. Keeping the matcher
    /// state in one place makes hotkeys work regardless of which low-level hook
    /// is currently first in the Windows hook chain.
    /// </summary>
    public bool HandleKey(int virtualKey, bool isDown)
    {
        var key = Normalize((uint)virtualKey);
        HotkeyAction? action = null;
        var suppress = false;

        lock (_stateLock)
        {
            if (!_suspended)
            {
                if (isDown)
                {
                    if (_pressed.Add(key) && !_triggered)
                    {
                        action = FindMatch();
                        if (action is not null)
                        {
                            _triggered = true;
                        }
                    }
                }
                else
                {
                    _pressed.Remove(key);
                    if (_triggered &&
                        ((_toggleSpec?.Contains(key) ?? false) || (_stopSpec?.Contains(key) ?? false)))
                    {
                        _triggered = false;
                    }
                }

                suppress = isDown && IsHotkeyKey(key);
            }
        }

        if (action == HotkeyAction.Toggle)
        {
            _toggle();
        }
        else if (action == HotkeyAction.Stop)
        {
            _stop();
        }

        return suppress;
    }

    private HotkeyAction? FindMatch()
    {
        var toggle = _toggleSpec is { IsSingleKey: false } && _toggleSpec.IsPressed(_pressed);
        var stop = _stopSpec is { IsSingleKey: false } && _stopSpec.IsPressed(_pressed);

        if (toggle && stop)
        {
            return _stopSpec!.Keys.Count > _toggleSpec!.Keys.Count
                ? HotkeyAction.Stop
                : HotkeyAction.Toggle;
        }

        return toggle
            ? HotkeyAction.Toggle
            : stop
                ? HotkeyAction.Stop
                : null;
    }

    private bool IsHotkeyKey(uint key)
    {
        if (key is VkShift or VkControl or VkMenu)
        {
            return false;
        }

        return (_toggleSpec is { IsSingleKey: false } && _toggleSpec.Contains(key)) ||
               (_stopSpec is { IsSingleKey: false } && _stopSpec.Contains(key));
    }

    private static uint Normalize(uint key)
    {
        return key switch
        {
            0xA0 or 0xA1 => VkShift,
            0xA2 or 0xA3 => VkControl,
            0xA4 or 0xA5 => VkMenu,
            _ => key
        };
    }

    private static bool TryParse(string text, out HotkeySpec? spec, out string error)
    {
        spec = null;
        error = string.Empty;

        var keys = new HashSet<uint>();
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            error = "快捷键为空。";
            return false;
        }

        foreach (var raw in parts)
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    keys.Add(VkControl);
                    break;
                case "alt":
                    keys.Add(VkMenu);
                    break;
                case "shift":
                    keys.Add(VkShift);
                    break;
                case "win":
                case "windows":
                case "meta":
                    error = "快捷键不能包含 Win 键。";
                    return false;
                default:
                    if (!TryParseKey(raw, out var key))
                    {
                        error = $"不支持的按键：{raw}。";
                        return false;
                    }

                    keys.Add(key);
                    break;
            }
        }

        if (keys.Count == 0)
        {
            error = "快捷键为空。";
            return false;
        }

        if (!keys.Any(key => key is not (VkShift or VkControl or VkMenu)))
        {
            error = "请至少包含一个普通按键。";
            return false;
        }

        spec = new HotkeySpec(keys);
        return true;
    }

    private static bool TryParseKey(string text, out uint virtualKey)
    {
        virtualKey = 0;
        var token = text.Trim();
        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z' && Enum.TryParse<Key>(c.ToString(), out var letter))
            {
                virtualKey = (uint)KeyInterop.VirtualKeyFromKey(letter);
                return true;
            }

            if (c is >= '0' and <= '9' && Enum.TryParse<Key>("D" + c, out var digit))
            {
                virtualKey = (uint)KeyInterop.VirtualKeyFromKey(digit);
                return true;
            }
        }

        if (token.StartsWith('F') &&
            int.TryParse(token[1..], out var fn) &&
            fn is >= 1 and <= 24 &&
            Enum.TryParse<Key>("F" + fn, out var function))
        {
            virtualKey = (uint)KeyInterop.VirtualKeyFromKey(function);
            return true;
        }

        var named = token.ToLowerInvariant() switch
        {
            "space" => Key.Space,
            "enter" or "return" => Key.Return,
            "tab" => Key.Tab,
            "esc" or "escape" => Key.Escape,
            "backspace" or "back" => Key.Back,
            "delete" or "del" => Key.Delete,
            "insert" or "ins" => Key.Insert,
            "home" => Key.Home,
            "end" => Key.End,
            "pageup" or "pgup" => Key.PageUp,
            "pagedown" or "pgdn" => Key.PageDown,
            "up" or "arrowup" => Key.Up,
            "down" or "arrowdown" => Key.Down,
            "left" or "arrowleft" => Key.Left,
            "right" or "arrowright" => Key.Right,
            "minus" or "-" => Key.OemMinus,
            "plus" or "=" => Key.OemPlus,
            "comma" or "," => Key.OemComma,
            "period" or "." => Key.OemPeriod,
            "slash" or "/" => Key.OemQuestion,
            "semicolon" or ";" => Key.OemSemicolon,
            "quote" or "'" => Key.OemQuotes,
            "backslash" or "\\" => Key.OemBackslash,
            _ => Key.None
        };

        if (named == Key.None)
        {
            return false;
        }

        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(named);
        return virtualKey != 0;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterSimpleHotkeys();
        StopHookThread();
        _hotkeySource.RemoveHook(HotkeyMessageHook);
        _hotkeySource.Dispose();
    }

    private enum HotkeyAction
    {
        Toggle,
        Stop
    }

    private sealed class HotkeySpec
    {
        public HotkeySpec(HashSet<uint> keys)
        {
            Keys = keys;
        }

        public HashSet<uint> Keys { get; }

        public bool IsSingleKey =>
            Keys.Count(key => key is not (VkShift or VkControl or VkMenu)) == 1;

        public uint MainKey =>
            Keys.First(key => key is not (VkShift or VkControl or VkMenu));

        public uint Modifiers
        {
            get
            {
                var modifiers = 0u;
                if (Keys.Contains(VkControl))
                {
                    modifiers |= ModControl;
                }

                if (Keys.Contains(VkMenu))
                {
                    modifiers |= ModAlt;
                }

                if (Keys.Contains(VkShift))
                {
                    modifiers |= ModShift;
                }

                return modifiers;
            }
        }

        public bool Contains(uint key) => Keys.Contains(key);

        public bool IsPressed(HashSet<uint> pressed) => Keys.All(pressed.Contains);

        public bool Overlaps(HotkeySpec other) =>
            Keys.IsSubsetOf(other.Keys) || other.Keys.IsSubsetOf(Keys);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref Msg lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}


