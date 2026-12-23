// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace BPbar.MewUI;

internal readonly record struct PanelShortcut(uint Modifiers, uint Key)
{
    internal const uint Alt = 1, Control = 2, Shift = 4, Win = 8;
    internal const string FormatHint = "请用 F1–F24，或用 Ctrl、Alt、Win 搭配字母或数字，可加 Shift。";

    internal static bool TryParse(string text, out PanelShortcut shortcut)
    {
        shortcut = default;
        if (string.IsNullOrWhiteSpace(text)) return true;
        var parts = text.ToUpperInvariant().Split('+', StringSplitOptions.TrimEntries);
        uint modifiers = 0;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            uint flag = parts[i] switch
            {
                "CTRL" => Control, "ALT" => Alt, "SHIFT" => Shift, "WIN" => Win, _ => 0
            };
            if (flag == 0 || (modifiers & flag) != 0) return false;
            modifiers |= flag;
        }

        string key = parts[^1];
        if (key.StartsWith('F') && uint.TryParse(key.AsSpan(1), NumberStyles.None,
            CultureInfo.InvariantCulture, out uint number) && number is >= 1 and <= 24)
            shortcut = new(modifiers, 0x70 + number - 1);
        else if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]) && (modifiers & (Control | Alt | Win)) != 0)
            shortcut = new(modifiers, key[0]);
        else return false;
        return true;
    }

    public override string ToString() => Key == 0 ? "" :
        ((Modifiers & Control) != 0 ? "Ctrl+" : "") + ((Modifiers & Alt) != 0 ? "Alt+" : "") +
        ((Modifiers & Shift) != 0 ? "Shift+" : "") + ((Modifiers & Win) != 0 ? "Win+" : "") +
        (Key >= 0x70 ? $"F{Key - 0x70 + 1}" : ((char)Key).ToString());
}

// The warmed panel keeps its HWND while hidden. All operations run on its UI thread.
internal sealed class PanelHotkey(nint window) : IDisposable
{
    private const int FirstId = 0x4250, SecondId = FirstId + 1;
    private const uint NoRepeat = 0x4000;
    private int activeId;
    private PanelShortcut active;

    internal bool Matches(nint id, nint data) => activeId != 0 && id == activeId &&
        (uint)data == (active.Key << 16 | active.Modifiers);

    internal string Change(string value, Func<string> save)
    {
        if (!PanelShortcut.TryParse(value, out var next)) return PanelShortcut.FormatHint;
        if (next == active) return save();

        // Reserve a different ID so a conflict or a failed write never costs the old shortcut.
        int candidate = activeId == FirstId ? SecondId : FirstId;
        if (next.Key != 0 && !RegisterHotKey(window, candidate, next.Modifiers | NoRepeat, next.Key))
            return $"快捷键 {next} 已被占用或系统不允许，请换一个组合。";

        bool committed = false;
        try
        {
            string error = save();
            if (error != null) return error;
            if (activeId != 0) UnregisterHotKey(window, activeId);
            activeId = next.Key == 0 ? 0 : candidate;
            active = next;
            committed = true;
            return null;
        }
        finally
        {
            if (!committed && next.Key != 0) UnregisterHotKey(window, candidate);
        }
    }

    public void Dispose()
    {
        if (activeId != 0) UnregisterHotKey(window, activeId);
        activeId = 0;
        active = default;
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
}
