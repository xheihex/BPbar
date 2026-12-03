// SPDX-License-Identifier: MIT
using System;
using System.IO;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal static partial class PortableUiTests
{
    [STAThread]
    public static int Main()
    {
        using var results = new StreamWriter(Path.Combine(Files.AppDir, "results.txt")) { AutoFlush = true };
        int checks = 0, failures = 0;
        Run(RunPanelPresentationChecks);
        Run(PortableWindow.CheckTransientInput);
        Run(RunPanelAccessibilityChecks);
        Run(RunSettingsChecks);
        Run(RunTrayChecks);
        results.WriteLine($"Portable UI assertions: {checks - failures}/{checks} passed.");
        return failures == 0 ? 0 : 1;

        void Run(Action<Action<bool, string>> suite)
        {
            try { suite(Check); }
            catch (Exception error) { Check(false, error.ToString()); }
        }

        void Check(bool passed, string label)
        {
            checks++;
            if (!passed) failures++;
            results.WriteLine($"{(passed ? "PASS" : "FAIL")}: {label}");
        }
    }
}

internal sealed partial class PortableWindow
{
    internal static void CheckTransientInput(Action<bool, string> check)
    {
        const int external = 711;
        Point anchor = new(100, 100);
        var input = new PresentationInput();
        using var window = new PortableWindow(() => { }, _ => { }, _ => { }, _ => null,
            () => false, _ => null, () => { }, () => { }, input);
        input.MoveForeground(external);

        window.ShowPanelAt(anchor, asPreview: false);
        Reveal();
        window.CheckForeground();
        check(window.panelVisible && input.Listening, "panel stays open when Windows retains the earlier foreground");
        var tab = new Message { Window = window.panelSettings, Id = KeyDown, WParam = 9 };
        window.HandleKeyboard(ref tab);
        check(window.panelKeyboardFocus, "panel key navigation enables its dotted focus cue");
        tab.Id = 0x0201;
        window.HandleKeyboard(ref tab);
        check(!window.panelKeyboardFocus, "panel pointer interaction hides its keyboard focus cue");
        Rect expectedLocation = window.panelPlacement;
        window.panelPlacement = default;
        SendMessage(window.host, DisplayChanged, 0, 0);
        SendMessage(window.host, DispatchActions, 0, 0);
        check(window.panelVisible && window.panelPlacement.Equals(expectedLocation),
            "display changes recalculate the visible panel's work-area placement");
        input.Press(window.panelSettings);
        window.CheckForeground();
        check(window.panelVisible, "a child control is inside the panel");
        input.Press(external);
        window.CheckForeground();
        check(!window.PanelSessionActive && !input.Listening, "outside press dismisses without any foreground change");

        window.ShowPanelAt(anchor, asPreview: false);
        Reveal();
        input.MoveForeground(window.panel);
        window.CheckForeground();
        window.ShowMenu(window.panel, anchor);
        var key = new Message { Window = window.menuWindow, Id = KeyDown, WParam = Escape };
        check(window.HandleKeyboard(ref key) && !window.menuOpen && window.panelVisible, "first Escape closes the panel menu only");
        key.Window = window.panel;
        check(window.HandleKeyboard(ref key) && !window.panelVisible && !input.Listening, "second Escape closes the panel and stops tracking");

        window.ShowPanelAt(anchor, asPreview: false);
        Reveal();
        input.MoveForeground(window.panel);
        window.CheckForeground();
        window.ShowMenu(window.panel, anchor);
        input.Press(external);
        window.CheckForeground();
        check(!window.menuOpen && !window.panelVisible && !input.Listening, "outside press dismisses both the panel and its menu");

        window.MakeSettingsWindow();
        ShowAppWindow(window.settingsWindow, ShowWithoutActivation);
        input.MoveForeground(window.settingsWindow);
        window.CheckForeground();
        Reveal();
        check(window.panelVisible && window.preview && input.Foreground == window.settingsWindow,
            "settings activation reveals a preview with settings retaining focus");
        nint owned = MakeWindow(ToolWindow, WindowClassName, "", Popup, window.settingsWindow, 0, window.instance);
        try
        {
            input.Press(owned);
            window.CheckForeground();
            check(window.panelVisible && window.preview, "owned settings popup is inside the preview session");
        }
        finally { DestroyWindow(owned); }
        input.Press(external);
        window.CheckForeground();
        window.CheckForeground();
        check(!window.PanelSessionActive && IsWindowVisible(window.settingsWindow),
            "outside press hides preview without reopening it while settings remains active");
        input.MoveForeground(external);
        window.CheckForeground();
        input.MoveForeground(window.settingsWindow);
        window.CheckForeground();
        Reveal();
        check(window.panelVisible && window.preview, "returning to settings restores preview");
        input.MoveForeground(window.panel);
        window.CheckForeground();
        check(window.panelVisible && !window.preview, "focus in the preview converts it into an ordinary panel");
        input.MoveForeground(external);
        window.CheckForeground();
        check(!window.PanelSessionActive && IsWindowVisible(window.settingsWindow), "leaving both windows hides the panel and preserves settings");

        var light = new SurfaceColors(dark: false, highContrast: true);
        var dark = new SurfaceColors(dark: true, highContrast: true);
        check(light.HighContrast && dark.HighContrast && light.Window == dark.Window && light.Text == dark.Text &&
            light.Card == light.ChoicePopup && light.Track == light.DisabledText,
            "Windows contrast colors override both explicit app themes and cover the settings popup");

        void Reveal()
        {
            SendMessage(window.host, PanelPrepareFrame, unchecked((nuint)window.panelRequest), 0);
            SendMessage(window.host, Timer, PanelRevealTimer, 0);
        }
    }
}
