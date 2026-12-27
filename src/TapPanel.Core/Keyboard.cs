using System.Runtime.InteropServices;

namespace TapPanel.Core;

/// <summary>按键名解析与虚拟键码映射（同时供发送与热键注册使用）。</summary>
public static class Keyboard
{
    private static readonly Dictionary<string, byte> NameToVk = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tab"] = 0x09, ["esc"] = 0x1B, ["escape"] = 0x1B, ["enter"] = 0x0D, ["return"] = 0x0D,
        ["space"] = 0x20, ["backspace"] = 0x08, ["back"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E,
        ["insert"] = 0x2D, ["ins"] = 0x2D, ["home"] = 0x24, ["end"] = 0x23,
        ["pageup"] = 0x21, ["pgup"] = 0x21, ["pagedown"] = 0x22, ["pgdn"] = 0x22,
        ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27,
        ["printscreen"] = 0x2C, ["prtsc"] = 0x2C, ["pause"] = 0x13, ["capslock"] = 0x14,
        ["-"] = 0xBD, ["="] = 0xBB, [","] = 0xBC, ["."] = 0xBE, ["/"] = 0xBF, [";"] = 0xBA,
        ["'"] = 0xDE, ["["] = 0xDB, ["]"] = 0xDD, ["\\"] = 0xDC, ["`"] = 0xC0,
    };

    private static readonly HashSet<byte> ExtendedKeys = new()
    {
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x2C, 0x2E, 0x5B, 0x5C, 0x5D,
    };

    /// <summary>把按键名（如 "R"、"Left"、"F5"、"."）转换成虚拟键码，失败返回 0。</summary>
    public static byte ToVk(string name)
    {
        name = name.Trim();
        if (name.Length == 1)
        {
            var c = char.ToUpperInvariant(name[0]);
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) return (byte)c;
        }
        if (name.Length >= 2 && (name[0] == 'F' || name[0] == 'f') && int.TryParse(name[1..], out var n) && n >= 1 && n <= 24)
            return (byte)(0x70 + n - 1);
        return NameToVk.TryGetValue(name, out var vk) ? vk : (byte)0;
    }

    /// <summary>解析组合键字符串，如 "Ctrl+Shift+T"。</summary>
    public static bool TryParseCombo(string combo, out List<byte> modifiers, out byte key, out bool useCtrlAltDelHack)
    {
        modifiers = new List<byte>();
        key = 0;
        useCtrlAltDelHack = false;
        if (string.IsNullOrWhiteSpace(combo)) return false;

        var parts = combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return false;
        // 处理 "Ctrl++" 这种以加号结尾的情况
        if (combo.TrimEnd().EndsWith("++"))
        {
            parts = parts[..^1].Append("+").ToArray();
        }
        key = ToVk(parts[^1]);
        if (key == 0) return false;

        foreach (var m in parts[..^1])
        {
            switch (m.ToLowerInvariant())
            {
                case "ctrl": case "control": modifiers.Add(0x11); break;
                case "alt": modifiers.Add(0x12); break;
                case "shift": modifiers.Add(0x10); break;
                case "win": case "lwin": case "meta": modifiers.Add(0x5B); break;
                default: return false;
            }
        }
        return true;
    }

    internal static bool IsExtended(byte vk) => ExtendedKeys.Contains(vk);

    /// <summary>把 Alt+Tab / Alt+Esc 之类的系统保留组合特殊处理（可选）。</summary>
    internal static bool IsAltTabLike(List<byte> mods, byte key) => mods.Contains((byte)0x12) && (key == 0x09 || key == 0x1B);
}

/// <summary>向当前前台窗口发送按键或 Unicode 文本。</summary>
public static class InputSender
{
    /// <summary>发送组合键，如 "Ctrl+Shift+T"、"Alt+Left"、"F11"。</summary>
    public static bool SendCombo(string combo)
    {
        if (!Keyboard.TryParseCombo(combo, out var mods, out var key, out _)) return false;

        var inputs = new List<Native.INPUT>();
        foreach (var m in mods) inputs.Add(KeyInput(m, down: true));
        inputs.Add(KeyInput(key, down: true));
        inputs.Add(KeyInput(key, down: false));
        for (int i = mods.Count - 1; i >= 0; i--) inputs.Add(KeyInput(mods[i], down: false));

        return Send(inputs);
    }

    /// <summary>以 Unicode 方式输入文本（不受输入法影响，适合插入时间戳等）。</summary>
    public static bool SendText(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var inputs = new List<Native.INPUT>(text.Length * 2);
        foreach (var ch in text)
        {
            if (ch == '\r') continue; // \r\n 只发送 \n 防止出现双回车
            inputs.Add(UnicodeInput(ch, up: false));
            inputs.Add(UnicodeInput(ch, up: true));
        }
        return Send(inputs);
    }

    private static bool Send(List<Native.INPUT> inputs)
    {
        if (inputs.Count == 0) return true;
        var arr = inputs.ToArray();
        var sent = Native.SendInput((uint)arr.Length, arr, Marshal.SizeOf<Native.INPUT>());
        return sent == arr.Length;
    }

    private static Native.INPUT KeyInput(byte vk, bool down)
    {
        // 同时填写虚拟键码与扫描码，兼容普通窗口（浏览器/Office/终端）与传统 Win32 消息循环
        var scan = (ushort)Native.MapVirtualKey(vk, 0);
        uint flags = 0;
        if (Keyboard.IsExtended(vk)) flags |= Native.KEYEVENTF_EXTENDEDKEY;
        if (!down) flags |= Native.KEYEVENTF_KEYUP;
        return new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            ki = new Native.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, time = 0, dwExtraInfo = IntPtr.Zero },
        };
    }

    private static Native.INPUT UnicodeInput(char ch, bool up)
    {
        uint flags = Native.KEYEVENTF_UNICODE;
        if (up) flags |= Native.KEYEVENTF_KEYUP;
        return new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            ki = new Native.KEYBDINPUT { wVk = 0, wScan = ch, dwFlags = flags, time = 0, dwExtraInfo = IntPtr.Zero },
        };
    }
}
