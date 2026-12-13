using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace KeyMapADB.Services;

/// <summary>
/// Registers two optional, order-independent modifier+key global shortcuts.
/// RegisterHotKey is used so they work while the window is hidden in the tray.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int ToggleId = 0x5241;
    private const int StopId = 0x5242;
    private const int WM_HOTKEY = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private readonly HwndSource _source;
    private readonly Action _toggle;
    private readonly Action _stop;
    private bool _toggleRegistered;
    private bool _stopRegistered;
    private bool _disposed;

    public GlobalHotkeyService(IntPtr hwnd, Action toggle, Action stop)
    {
        _source = HwndSource.FromHwnd(hwnd)
            ?? throw new InvalidOperationException("无法创建快捷键消息窗口。");
        _toggle = toggle;
        _stop = stop;
        _source.AddHook(WndProc);
    }

    /// <summary>Returns a user-facing error message, or null when all requested keys registered.</summary>
    public string? Apply(string toggleText, string stopText)
    {
        UnregisterAll();

        var errors = new List<string>();
        var toggle = toggleText?.Trim() ?? string.Empty;
        var stop = stopText?.Trim() ?? string.Empty;

        if (toggle.Length > 0 &&
            stop.Length > 0 &&
            string.Equals(toggle, stop, StringComparison.OrdinalIgnoreCase))
        {
            return "开始/暂停监听与停止监听不能使用同一个快捷键。";
        }

        if (toggle.Length > 0)
        {
            if (!TryParse(toggle, out var modifiers, out var virtualKey, out var error))
            {
                errors.Add($"开始/暂停监听：{error}");
            }
            else if (!RegisterHotKey(_source.Handle, ToggleId, modifiers | ModNoRepeat, virtualKey))
            {
                errors.Add($"开始/暂停监听 {toggle} 注册失败，可能已被其他程序占用。");
            }
            else
            {
                _toggleRegistered = true;
            }
        }

        if (stop.Length > 0)
        {
            if (!TryParse(stop, out var modifiers, out var virtualKey, out var error))
            {
                errors.Add($"停止监听：{error}");
            }
            else if (!RegisterHotKey(_source.Handle, StopId, modifiers | ModNoRepeat, virtualKey))
            {
                errors.Add($"停止监听 {stop} 注册失败，可能已被其他程序占用。");
            }
            else
            {
                _stopRegistered = true;
            }
        }

        return errors.Count == 0 ? null : string.Join("；", errors);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_HOTKEY)
        {
            return IntPtr.Zero;
        }

        var id = wParam.ToInt32();
        if (id == ToggleId)
        {
            handled = true;
            _toggle();
        }
        else if (id == StopId)
        {
            handled = true;
            _stop();
        }

        return IntPtr.Zero;
    }

    private static bool TryParse(string text, out uint modifiers, out uint virtualKey, out string error)
    {
        modifiers = 0;
        virtualKey = 0;
        error = string.Empty;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            error = "快捷键为空。";
            return false;
        }

        string? keyToken = null;
        foreach (var raw in parts)
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= ModControl;
                    break;
                case "alt":
                    modifiers |= ModAlt;
                    break;
                case "shift":
                    modifiers |= ModShift;
                    break;
                case "win":
                case "windows":
                case "meta":
                    modifiers |= ModWin;
                    break;
                default:
                    if (keyToken is not null)
                    {
                        error = "只支持一个非修饰键。";
                        return false;
                    }

                    keyToken = raw;
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(keyToken))
        {
            error = "缺少主按键。";
            return false;
        }

        if (modifiers == 0)
        {
            error = "请至少使用 Ctrl / Alt / Shift / Win 中的一个修饰键。";
            return false;
        }

        if (!TryParseKey(keyToken, out var key))
        {
            error = $"不支持的按键：{keyToken}。";
            return false;
        }

        virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0)
        {
            error = $"无法转换为 Windows 虚拟键：{keyToken}。";
            return false;
        }

        return true;
    }

    private static bool TryParseKey(string text, out Key key)
    {
        key = Key.None;
        var token = text.Trim();
        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z')
            {
                return Enum.TryParse(c.ToString(), out key);
            }

            if (c is >= '0' and <= '9')
            {
                return Enum.TryParse("D" + c, out key);
            }
        }

        if (token.StartsWith('F') &&
            int.TryParse(token[1..], out var fn) &&
            fn is >= 1 and <= 24)
        {
            return Enum.TryParse("F" + fn, out key);
        }

        return token.ToLowerInvariant() switch
        {
            "space" => Set(Key.Space, out key),
            "enter" or "return" => Set(Key.Return, out key),
            "tab" => Set(Key.Tab, out key),
            "esc" or "escape" => Set(Key.Escape, out key),
            "backspace" or "back" => Set(Key.Back, out key),
            "delete" or "del" => Set(Key.Delete, out key),
            "insert" or "ins" => Set(Key.Insert, out key),
            "home" => Set(Key.Home, out key),
            "end" => Set(Key.End, out key),
            "pageup" or "pgup" => Set(Key.PageUp, out key),
            "pagedown" or "pgdn" => Set(Key.PageDown, out key),
            "up" or "arrowup" => Set(Key.Up, out key),
            "down" or "arrowdown" => Set(Key.Down, out key),
            "left" or "arrowleft" => Set(Key.Left, out key),
            "right" or "arrowright" => Set(Key.Right, out key),
            "minus" or "-" => Set(Key.OemMinus, out key),
            "plus" or "=" => Set(Key.OemPlus, out key),
            "comma" or "," => Set(Key.OemComma, out key),
            "period" or "." => Set(Key.OemPeriod, out key),
            "slash" or "/" => Set(Key.OemQuestion, out key),
            "semicolon" or ";" => Set(Key.OemSemicolon, out key),
            "quote" or "'" => Set(Key.OemQuotes, out key),
            "backslash" or "\\" => Set(Key.OemBackslash, out key),
            _ => false
        };
    }

    private static bool Set(Key value, out Key key)
    {
        key = value;
        return true;
    }

    private void UnregisterAll()
    {
        if (_toggleRegistered)
        {
            UnregisterHotKey(_source.Handle, ToggleId);
            _toggleRegistered = false;
        }

        if (_stopRegistered)
        {
            UnregisterHotKey(_source.Handle, StopId);
            _stopRegistered = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();
        _source.RemoveHook(WndProc);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
