// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal static partial class PortableUiTests
{
    private static void RunSettingsChecks(Action<bool, string> check)
    {
        Settings current = new();
        int commits = 0, startupWrites = 0;
        bool failSave = false, failStartup = false, registered = false;
        PortableWindow view = null;
        using var run = view = new PortableWindow(() => { }, _ => { }, _ => { }, next =>
        {
            commits++;
            if (failSave) return "无法写入测试设置";
            current = next;
            view.Update(current, [], [], "等待首次读取", true, (_, _) => ReconnectStatus.Idle);
            return null;
        }, () => registered, enabled =>
        {
            startupWrites++;
            if (failStartup) return "无法写入测试启动项";
            registered = enabled;
            return null;
        }, () => { }, () => { });

        view.CheckSettingsControls(check, () => commits, () => startupWrites,
            save => failSave = save, startup => failStartup = startup);
    }
}

internal sealed partial class PortableWindow
{
    internal void CheckSettingsControls(Action<bool, string> check, Func<int> commits, Func<int> startupWrites,
        Action<bool> setSaveFailure, Action<bool> setStartupFailure)
    {
        MakeSettingsWindow();
        LoadSettingsControls();
        int dpi = Math.Max(96, (int)GetDpiForWindow(settingsWindow));
        Rect desktop = new(0, 0, Px(1100, dpi), Px(800, dpi));
        Rect normal = SettingsFrame(desktop, dpi);
        SetWindowPos(settingsWindow, 0, 0, 0, normal.Width, normal.Height, NoActivate | NoZOrder);
        LayoutSettings(dpi);
        check(commits() == 0 && startupWrites() == 0 && settingsError.Length == 0, "settings open without writing or reserving an error area");
        check(ControlText(themeChoice).Contains("跟随系统", StringComparison.Ordinal) && ControlText(intervalLabel) == SettingLabels[4],
            "closed selectors expose current values and the native interval editor has its preceding label");

        SetWindowText(intervalInput, "14");
        CommitInterval();
        int invalidHeight = SettingsFrame(desktop, dpi).Height;
        check(settings.PollSeconds == 60 && invalidHeight > normal.Height && settingsError.Contains("15–3600", StringComparison.Ordinal),
            "out-of-range text preserves the prior interval and expands the error");
        StepInterval(1);
        check(settings.PollSeconds == 61 && settingsError.Length == 0 && commits() == 1, "step uses the last valid interval and clears its range error");

        SetWindowText(intervalInput, "1");
        ScheduleIntervalEdit();
        SetWindowText(intervalInput, "120");
        intervalEditDeadline = Environment.TickCount64 + 200;
        CommitIntervalAfterTyping();
        check(commits() == 1 && settings.PollSeconds == 61, "queued timer does not commit before the last keystroke's deadline");
        intervalEditDeadline = Environment.TickCount64 - 1;
        CommitIntervalAfterTyping();
        CommitIntervalAfterTyping();
        check(commits() == 2 && settings.PollSeconds == 120, "debounce commits only the last value once");

        setSaveFailure(true);
        SetWindowText(intervalInput, "123");
        CommitInterval();
        check(commits() == 3 && settings.PollSeconds == 120 && ControlText(intervalInput) == "120" && settingsError == "无法写入测试设置",
            "failed persistence restores the last committed interval and displays the save error");
        setSaveFailure(false);
        SetWindowText(intervalInput, "3600");
        CommitInterval();
        StepInterval(1);
        check(commits() == 4 && settings.PollSeconds == 3600 && settingsError.Length == 0, "bound step skips a duplicate write");

        setStartupFailure(true);
        OnSettingsCommand(StartupId, 0);
        check(startupWrites() == 1 && !settingsStartupEnabled && settingsError == "无法写入测试启动项", "failed startup change restores its last state");
        setStartupFailure(false);
        OnSettingsCommand(StartupId, 0);
        check(startupWrites() == 2 && settingsStartupEnabled && settingsError.Length == 0, "successful startup change applies independently");

        var tab = new Message { Window = intervalInput, Id = KeyDown, WParam = 9 };
        HandleSettingsKey(ref tab);
        check(settingsKeyboardFocus, "settings key navigation enables a dotted focus cue");
        var click = new Message { Window = intervalInput, Id = 0x0201 };
        HandleSettingsKey(ref click);
        check(!settingsKeyboardFocus, "settings pointer interaction removes the keyboard focus cue");

        SetWindowPos(settingsWindow, 0, 0, 0, normal.Width, Px(225, dpi), NoActivate | NoZOrder);
        LayoutSettings(dpi);
        ScrollSettingsBar(7, 0);
        check(settingsMaxScroll > 0 && settingsScrollOffset == settingsMaxScroll && intervalField.Top >= 0,
            "settings shorter than content scrolls the numeric row into view");
        ScrollSettingsBar(6, 0);
        check(settingsScrollOffset == 0, "settings scrolls back to the first row");

        settingsDropdown.CheckHiddenNativeOptions(settingsWindow, themeChoice, dpi, check);
    }
}

internal sealed partial class PortableSettingsDropdown
{
    internal void CheckHiddenNativeOptions(nint owner, nint control, int scale, Action<bool, string> check)
    {
        check(FitPopupAxis(100, 0, 800, 240, 15) == 100 &&
            FitPopupAxis(-50, 0, 800, 240, 15) == 15 &&
            FitPopupAxis(710, 0, 800, 240, 15) == 545 &&
            FitPopupAxis(25, 0, 250, 240, 15) == 5,
            "dropdown positioning preserves field alignment or makes room for its system shadow");
        var choices = new[] { "跟随系统", "浅色（白色）", "深色（黑色）" };
        int committed = -1;
        SetUpHiddenPopup();
        check(rowWindows.Length == 3 && NativeName(rowWindows[1]).Contains("当前项", StringComparison.Ordinal) &&
            HasNativeAccessibleObject(rowWindows[2]), "dropdown exposes named native option controls and identifies the current option");
        Rect last = Row(2, bounds);
        check(RowAt(new Point(last.Right - 1, last.Top + last.Height / 2)) == 2, "dropdown rows accept the rightmost interior pixel");
        var down = new Message { Window = control, Id = KeyDown, WParam = Down };
        var cancel = new Message { Window = control, Id = KeyDown, WParam = Escape };
        HandleMessage(ref down);
        check(candidate == 2 && selected == 1 && committed == -1 && keyboardFocus, "dropdown arrow moves candidate and keyboard focus without applying");
        HandleMessage(ref cancel);
        check(committed == -1 && !IsOpenFor(control), "dropdown Escape cancels and preserves its value");

        SetUpHiddenPopup();
        HandleMessage(ref down);
        var enter = new Message { Window = control, Id = KeyDown, WParam = Enter };
        HandleMessage(ref enter);
        check(committed == 2 && !IsOpenFor(control), "dropdown Enter applies the candidate and closes the popup");

        SetUpHiddenPopup();
        SendMessage(window, Command, 1, rowWindows[0]);
        check(committed == 0 && !IsOpenFor(control), "native option invocation applies the full row and closes the popup");

        void SetUpHiddenPopup()
        {
            if (instance == 0) instance = RegisterClass(ClassName, procedure, DropShadow);
            dpi = scale;
            options = choices;
            selected = candidate = 1;
            field = control;
            commit = index => committed = index;
            bounds = new Rect(0, 0, Pixels(192), Pixels(ContentInset * 2 + RowHeight * options.Length));
            ApplyTheme(false);
            window = MakeWindow(NeverActivate | ToolWindow, ClassName, "主题选项", Popup, owner, 0, instance);
            MakeAccessibleRows();
        }
    }

    private static unsafe string NativeName(nint control)
    {
        char* value = stackalloc char[128];
        return new string(value, 0, GetWindowText(control, value, 128));
    }

    private static bool HasNativeAccessibleObject(nint control)
    {
        var accessible = new Guid("618736e0-3c3d-11cf-810c-00aa00389b71");
        int result = AccessibleObjectFromWindow(control, unchecked((uint)-4), in accessible, out nint pointer);
        if (pointer != 0) Marshal.Release(pointer);
        return result >= 0 && pointer != 0;
    }

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(nint window, uint objectId, in Guid iid, out nint result);
}
