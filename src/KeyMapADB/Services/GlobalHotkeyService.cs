using System.Runtime.InteropServices;
using System.Windows.Input;

namespace KeyMapADB.Services;

/// <summary>
/// Global, order-independent keyboard shortcut matcher.
/// A low-level keyboard hook is used because RegisterHotKey cannot express
/// combinations of two ordinary keys (for example A+B).
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const uint VkShift = 0x10;
    private const uint VkControl = 0x11;
    private const uint VkMenu = 0x12;

    private readonly Action _toggle;
    private readonly Action _stop;
    private readonly LowLevelKeyboardProc _hookProc;
    private readonly HashSet<uint> _pressed = new();
    private IntPtr _hook;
    private HotkeySpec? _toggleSpec;
    private HotkeySpec? _stopSpec;
    private bool _triggered;
    private bool _suspended;
    private bool _disposed;

    public GlobalHotkeyService(Action toggle, Action stop)
    {
        _toggle = toggle;
        _stop = stop;
        _hookProc = HookCallback;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            throw new InvalidOperationException("无法安装全局快捷键键盘钩子。");
        }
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

        _toggleSpec = toggle;
        _stopSpec = stop;
        ResetPressedState();
        return errors.Count == 0 ? null : string.Join("；", errors);
    }

    public void SetSuspended(bool suspended)
    {
        _suspended = suspended;
        ResetPressedState();
    }

    private void ResetPressedState()
    {
        _pressed.Clear();
        _triggered = false;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_suspended)
        {
            var message = wParam.ToInt32();
            if (message is WM_KEYDOWN or WM_SYSKEYDOWN or WM_KEYUP or WM_SYSKEYUP)
            {
                var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                var key = Normalize(info.VkCode);
                if (message is WM_KEYDOWN or WM_SYSKEYDOWN)
                {
                    OnKeyDown(key);
                }
                else
                {
                    OnKeyUp(key);
                }
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private void OnKeyDown(uint key)
    {
        if (!_pressed.Add(key) || _triggered)
        {
            return;
        }

        var match = FindMatch();
        if (match is null)
        {
            return;
        }

        _triggered = true;
        if (match.Value == HotkeyAction.Toggle)
        {
            _toggle();
        }
        else
        {
            _stop();
        }
    }

    private void OnKeyUp(uint key)
    {
        _pressed.Remove(key);
        if (_triggered &&
            ((_toggleSpec?.Contains(key) ?? false) || (_stopSpec?.Contains(key) ?? false)))
        {
            _triggered = false;
        }
    }

    private HotkeyAction? FindMatch()
    {
        var toggle = _toggleSpec is not null && _toggleSpec.IsPressed(_pressed);
        var stop = _stopSpec is not null && _stopSpec.IsPressed(_pressed);

        if (toggle && stop)
        {
            // Prefer the more specific shortcut if configuration validation
            // ever lets two overlapping shortcuts through.
            return _stopSpec!.Keys.Count > _toggleSpec!.Keys.Count
                ? HotkeyAction.Stop
                : HotkeyAction.Toggle;
        }

        if (toggle)
        {
            return HotkeyAction.Toggle;
        }

        if (stop)
        {
            return HotkeyAction.Stop;
        }

        return null;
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
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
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

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
