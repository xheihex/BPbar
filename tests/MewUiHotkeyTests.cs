// SPDX-License-Identifier: MIT
using System;
using System.Windows.Forms;
using BPbar.MewUI;

internal static class MewUiHotkeyTests
{
    internal static void Run(Action<bool, string> check)
    {
        check(PanelShortcut.TryParse("F9", out var f9) && f9 == new PanelShortcut(0, 0x78),
            "F9 uses its Windows virtual key with no modifiers");
        check(PanelShortcut.TryParse(" win + shift + Ctrl + Alt + 7 ", out var all)
            && all == new PanelShortcut(15, '7') && all.ToString() == "Ctrl+Alt+Shift+Win+7",
            "modifier names map to Windows flags regardless of order");
        foreach (string input in new[] { "A", "Shift+7", "Ctrl", "Alt+Alt+B", "Ctrl++A", "F25", "F0", "Ctrl+Esc" })
            check(!PanelShortcut.TryParse(input, out _), "reject ambiguous or unsafe shortcut " + input);

        // Use two hidden HWNDs and uncommon shortcuts. Never inject input or take the user's F9.
        using var first = new Form();
        using var second = new Form();
        using var panel = new PanelHotkey(first.Handle);
        using var other = new PanelHotkey(second.Handle);
        const string original = "Ctrl+Alt+Shift+F23", replacement = "Ctrl+Alt+Shift+F24";
        const int originalData = (0x86 << 16) | 7, replacementData = (0x87 << 16) | 7;
        int writes = 0;
        string Save() { writes++; return null; }
        check(other.Change(replacement, () => null) == null && panel.Change(replacement, Save) != null && writes == 0,
            "Windows registration conflict blocks the initial save");
        check(panel.Change(original, Save) == null && panel.Matches(0x4250, originalData) && writes == 1,
            "a different shortcut registers after startup conflict");
        check(panel.Change(replacement, Save) != null && writes == 1 && panel.Matches(0x4250, originalData),
            "conflict leaves the previous shortcut active");
        other.Change("", () => null);
        check(panel.Change(replacement, () => "write failed") == "write failed" && panel.Matches(0x4250, originalData)
            && other.Change(replacement, () => null) == null, "failed persistence releases only the candidate");
        other.Change("", () => null);
        check(panel.Change(replacement, Save) == null && !panel.Matches(0x4250, originalData)
            && !panel.Matches(0x4251, originalData) && panel.Matches(0x4251, replacementData)
            && other.Change(original, () => null) == null, "successful rebind releases the old key and rejects stale messages");
        check(panel.Change("", Save) == null && !panel.Matches(0x4251, replacementData)
            && other.Change(replacement, () => null) == null, "clearing immediately releases the registered shortcut");
        other.Dispose();
        check(panel.Change(replacement, Save) == null, "disposing the owner releases its shortcut");
    }
}
