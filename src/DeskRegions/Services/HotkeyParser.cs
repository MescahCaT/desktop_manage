using System;
using System.Linq;
using System.Windows.Input;
using DeskRegions.Interop;

namespace DeskRegions.Services;

public static class HotkeyParser
{
    public static bool TryParse(string text, out uint modifiers, out uint virtualKey)
    {
        modifiers = 0; virtualKey = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts.Take(parts.Length - 1))
        {
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase)) modifiers |= NativeMethods.MOD_CONTROL;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase)) modifiers |= NativeMethods.MOD_ALT;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase)) modifiers |= NativeMethods.MOD_SHIFT;
            else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) || part.Equals("Windows", StringComparison.OrdinalIgnoreCase)) modifiers |= NativeMethods.MOD_WIN;
            else return false;
        }
        var keyText = parts.LastOrDefault();
        if (string.Equals(keyText, "Space", StringComparison.OrdinalIgnoreCase)) { virtualKey = 0x20; return modifiers != 0; }
        try
        {
            var key = (Key)new KeyConverter().ConvertFromString(keyText!)!;
            virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
            return modifiers != 0 && virtualKey != 0;
        }
        catch { return false; }
    }
}
