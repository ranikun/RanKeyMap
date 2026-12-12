namespace KeyMapADB.Core;

/// <summary>
/// Friendly names for Windows virtual-key codes. We keep our own table instead of depending on
/// WinForms/WPF so the core library stays UI-independent and predictable.
/// </summary>
public static class KeyNames
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [0x08] = "Backspace",
        [0x09] = "Tab",
        [0x0D] = "Enter",
        [0x13] = "Pause",
        [0x14] = "Caps Lock",
        [0x1B] = "Esc",
        [0x20] = "Space",
        [0x21] = "Page Up",
        [0x22] = "Page Down",
        [0x23] = "End",
        [0x24] = "Home",
        [0x25] = "←",
        [0x26] = "↑",
        [0x27] = "→",
        [0x28] = "↓",
        [0x2C] = "Print Screen",
        [0x2D] = "Insert",
        [0x2E] = "Delete",
        [0x5D] = "Menu",
        [0x6A] = "Num *",
        [0x6B] = "Num +",
        [0x6D] = "Num -",
        [0x6E] = "Num .",
        [0x6F] = "Num /",
        [0x90] = "Num Lock",
        [0x91] = "Scroll Lock",
        [0xBA] = ";",
        [0xBB] = "=",
        [0xBC] = ",",
        [0xBD] = "-",
        [0xBE] = ".",
        [0xBF] = "/",
        [0xC0] = "`",
        [0xDB] = "[",
        [0xDC] = "\\",
        [0xDD] = "]",
        [0xDE] = "'"
    };

    static KeyNames()
    {
        for (var vk = 0x30; vk <= 0x39; vk++)
        {
            Names[vk] = ((char)vk).ToString();
        }

        for (var vk = 0x41; vk <= 0x5A; vk++)
        {
            Names[vk] = ((char)vk).ToString();
        }

        for (var vk = 0x60; vk <= 0x69; vk++)
        {
            Names[vk] = $"Num {vk - 0x60}";
        }

        for (var vk = 0x70; vk <= 0x87; vk++)
        {
            Names[vk] = $"F{vk - 0x6F}";
        }
    }

    /// <summary>Modifiers are intentionally not bindable: mappings are single-key triggers.</summary>
    public static bool IsModifier(int virtualKey) => virtualKey is
        0x10 or 0x11 or 0x12 or       // Shift, Ctrl, Alt
        0x5B or 0x5C or               // Left/right Windows
        0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    public static bool IsBindable(int virtualKey)
        => virtualKey > 0 && virtualKey < 0x100 && !IsModifier(virtualKey) && virtualKey != 0x1B;

    public static string Get(int virtualKey)
    {
        if (virtualKey <= 0)
        {
            return "未绑定";
        }

        return Names.TryGetValue(virtualKey, out var name) ? name : $"VK 0x{virtualKey:X2}";
    }
}
