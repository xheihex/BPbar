// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal sealed partial class PortableWindow
{
    private const uint SettingsStyle = Caption | SystemMenu | 0x00020000 | 0x02000000;
    private const uint SettingsExtended = ControlParent | 0x00040000;
    private const int StartupId = 301, ThemeId = 302, DisconnectedId = 303, TrayId = 304;
    private const int IntervalId = 305, IntervalLessId = 306, IntervalMoreId = 307, IntervalClearId = 308;
    private const int IntervalLabelId = 309;
    private const int SettingsOuterWidth = 520, SettingsInset = 20, SettingRow = 52, SettingHeight = 36;
    private const int SettingsCardHeight = 5 * SettingRow + 2;
    private const int IntervalEditDelay = 250;
    private const uint SetFont = 0x0030;
    private static readonly string[] SettingLabels = ["登录后启动", "外观主题", "断联设备", "托盘图标", "刷新间隔（秒）"];
    private static readonly string[] ThemeChoices = ["跟随系统", "浅色（白色）", "深色（黑色）"];
    private static readonly string[] DisconnectedChoices = ["保留并变灰", "隐藏"];
    private static readonly string[] TrayChoices = ["每台设备一个图标", "一个图标显示最低电量"];
    private static readonly string[] ThemeValues = ["System", "Light", "Dark"];

    private readonly PortableSettingsDropdown settingsDropdown = new();
    private SettingsControlProcedure settingsControlProcedure;
    private nint startupCheck, themeChoice, disconnectedChoice, trayChoice, intervalInput, intervalLess, intervalMore, intervalClear;
    private nint intervalLabel, settingsScrollbar;
    private nint settingsFont, settingsNumberFont, intervalBrush, hotSettingsControl;
    private Rect intervalField;
    private int settingsDpi = 96, settingsScrollOffset, settingsScrollWidth, settingsContentHeight, settingsMaxScroll;
    private long intervalEditDeadline;
    private bool settingsStartupEnabled, invalidInterval, settingsKeyboardFocus;
    private string settingsApplyError;

    private void MakeSettingsWindow()
    {
        settingsWindow = MakeWindow(SettingsExtended, WindowClassName, SettingsTitle, SettingsStyle, 0, 0, instance);
        settingsControlProcedure = ObserveSettingsControl;
        startupCheck = MakeSettingsButton(StartupId, "登录 Windows 后在后台启动");
        themeChoice = MakeSettingsButton(ThemeId, SettingLabels[1]);
        disconnectedChoice = MakeSettingsButton(DisconnectedId, SettingLabels[2]);
        trayChoice = MakeSettingsButton(TrayId, SettingLabels[3]);
        intervalLabel = MakeControl(settingsWindow, IntervalLabelId, "Static", SettingLabels[4], 0x000D);
        intervalInput = MakeControl(settingsWindow, IntervalId, "Edit", "", TabStop | 0x2000);
        // The EDIT's text is inset by its HWND. Win32's default font margins are unnecessary.
        SendMessage(intervalInput, 0x00D3, 3, 0);
        intervalLess = MakeSettingsButton(IntervalLessId, "减少刷新秒数");
        intervalMore = MakeSettingsButton(IntervalMoreId, "增加刷新秒数");
        intervalClear = MakeSettingsButton(IntervalClearId, "清除刷新秒数", tabStop: false);
        settingsScrollbar = MakeControl(settingsWindow, 0, "ScrollBar", "", 1);
        ShowWindow(intervalClear, Hide);
        ShowWindow(settingsScrollbar, Hide);
        ApplySettingsTheme();
    }

    private nint MakeSettingsButton(int id, string name, bool tabStop = true)
    {
        nint control = MakeControl(settingsWindow, id, "Button", name, OwnerDrawButton | (tabStop ? TabStop : 0));
        SetSettingsControlSubclass(control, settingsControlProcedure, 1, 0);
        return control;
    }

    private void LoadSettingsControls()
    {
        settingsSync = true;
        try
        {
            settingsStartupEnabled = startupEnabled();
            settingsApplyError = null;
            invalidInterval = false;
            settingsKeyboardFocus = false;
            settingsScrollOffset = 0;
            UpdateStartupName();
            UpdateSettingsChoiceNames();
            WriteInterval(settings.PollSeconds);
            InvalidateSettingsButtons();
            ShowSettingsError(null);
            if (settingsInitiallyPlaced) LayoutSettings(settingsDpi);
        }
        finally { settingsSync = false; }
    }

    private void ApplySettingsTheme()
    {
        int dark = palette.Dark ? 1 : 0;
        if (DwmSetWindowAttribute(settingsWindow, 20, ref dark, sizeof(int)) < 0)
            DwmSetWindowAttribute(settingsWindow, 19, ref dark, sizeof(int));

        if (intervalBrush != 0) DeleteObject(intervalBrush);
        intervalBrush = CreateSolidBrush(colors.Field);
        settingsDropdown.ApplyTheme(palette.Dark);
        InvalidateRect(intervalInput, 0, true);
        InvalidateSettingsButtons();
        InvalidateRect(settingsWindow, 0, false);
    }

    private void InvalidateSettingsButtons()
    {
        InvalidateRect(startupCheck, 0, false);
        InvalidateRect(themeChoice, 0, false);
        InvalidateRect(disconnectedChoice, 0, false);
        InvalidateRect(trayChoice, 0, false);
        InvalidateRect(intervalLess, 0, false);
        InvalidateRect(intervalMore, 0, false);
        InvalidateRect(intervalClear, 0, false);
        InvalidateRect(intervalLabel, 0, false);
    }

    private void PlaceSettingsAtCursor()
    {
        GetCursorPos(out Point cursor);
        (MonitorInfo info, int dpi) = MonitorAt(cursor);
        Rect frame = SettingsFrame(info.Work, dpi);
        SetWindowPos(settingsWindow, 0, info.Work.Left + (info.Work.Width - frame.Width) / 2,
            info.Work.Top + (info.Work.Height - frame.Height) / 2, frame.Width, frame.Height, NoZOrder | NoActivate);
        LayoutSettings(dpi);
        settingsInitiallyPlaced = true;
    }

    private Rect SettingsFrame(Rect work, int dpi)
    {
        Rect borders = default;
        AdjustWindowRectExForDpi(ref borders, SettingsStyle, false, SettingsExtended, (uint)dpi);
        int width = Math.Min(Px(SettingsOuterWidth, dpi), work.Width);
        int normalHeight = Px(2 * SettingsInset + SettingsCardHeight, dpi);
        int errorHeight = settingsError.Length == 0 ? 0 : ErrorHeight(Math.Max(1, width - borders.Width), dpi);
        return new Rect(0, 0, width, Math.Min(normalHeight + errorHeight + borders.Height, work.Height));
    }

    private int ErrorHeight(int clientWidth, int dpi)
    {
        int textWidth = Math.Max(1, clientWidth - Px(2 * (SettingsInset + 12), dpi));
        nint dc = GetDC(settingsWindow);
        nint displayFont = NativeDrawing.Font(Px(13, dpi), 400, "Microsoft YaHei UI");
        nint previous = SelectObject(dc, displayFont);
        try
        {
            var text = new Rect(0, 0, textWidth, 0);
            DrawText(dc, settingsError, settingsError.Length, ref text, NoPrefix | 0x0010 | 0x0400);
            return Px(12 + 18, dpi) + Math.Max(Px(18, dpi), text.Height);
        }
        finally
        {
            SelectObject(dc, previous);
            DeleteObject(displayFont);
            ReleaseDC(settingsWindow, dc);
        }
    }

    private void ResizeSettings(Rect location)
    {
        CloseSettingsChoice();
        var center = new Point(location.Left + location.Width / 2, location.Top + location.Height / 2);
        (MonitorInfo info, int dpi) = MonitorAt(center);
        Rect frame = SettingsFrame(info.Work, dpi);
        int x = Math.Clamp(location.Left, info.Work.Left, info.Work.Right - frame.Width);
        int y = Math.Clamp(location.Top, info.Work.Top, info.Work.Bottom - frame.Height);
        SetWindowPos(settingsWindow, 0, x, y, frame.Width, frame.Height, NoZOrder | NoActivate);
        LayoutSettings(dpi);
    }

    private void LayoutSettings(int dpi)
    {
        if (settingsFont == 0 || settingsDpi != dpi)
        {
            nint previous = settingsFont, previousNumber = settingsNumberFont;
            settingsDpi = dpi;
            settingsFont = NativeDrawing.Font(Px(13, dpi), 400, "Microsoft YaHei UI");
            settingsNumberFont = NativeDrawing.Font(Px(13, dpi), 400, "Segoe UI");
            SendMessage(intervalInput, SetFont, (nuint)settingsNumberFont, 1);
            SendMessage(intervalInput, 0x00D3, 3, 0);
            if (previous != 0) DeleteObject(previous);
            if (previousNumber != 0) DeleteObject(previousNumber);
        }
        if (!GetClientRect(settingsWindow, out Rect bounds)) return;
        int baseHeight = Px(2 * SettingsInset + SettingsCardHeight, dpi);
        settingsContentHeight = baseHeight + (settingsError.Length == 0 ? 0 : ErrorHeight(bounds.Width, dpi));
        settingsScrollWidth = settingsContentHeight > bounds.Height ? Px(14, dpi) : 0;
        if (settingsScrollWidth > 0 && settingsError.Length != 0)
            settingsContentHeight = baseHeight + ErrorHeight(bounds.Width - settingsScrollWidth, dpi);
        settingsMaxScroll = Math.Max(0, settingsContentHeight - bounds.Height);
        settingsScrollOffset = Math.Clamp(settingsScrollOffset, 0, settingsMaxScroll);
        PositionSettingsControls(bounds);

        if (settingsScrollWidth > 0)
        {
            MoveWindow(settingsScrollbar, bounds.Right - settingsScrollWidth, bounds.Top, settingsScrollWidth, bounds.Height, true);
            var bar = new ScrollInfo
            {
                Size = (uint)Marshal.SizeOf<ScrollInfo>(), Mask = 7, Maximum = settingsContentHeight - 1,
                Page = (uint)bounds.Height, Position = settingsScrollOffset
            };
            SetScrollInfo(settingsScrollbar, 2, ref bar, true);
        }
        ShowWindow(settingsScrollbar, settingsScrollWidth > 0 ? ShowWithoutActivation : Hide);
    }

    private void PositionSettingsControls(Rect bounds)
    {
        int dpi = settingsDpi;
        var (left, right, fields, choiceWidth) = SettingsColumns(bounds);
        int top = Px(SettingsInset + 1 + (SettingRow - SettingHeight) / 2, dpi) - settingsScrollOffset;
        int step = Px(SettingRow, dpi), height = Px(SettingHeight, dpi), gap = Px(4, dpi), button = Px(32, dpi);
        int switchWidth = Px(56, dpi);
        MoveWindow(startupCheck, right - switchWidth, top, switchWidth, height, true);
        MoveWindow(themeChoice, right - choiceWidth, top + step, choiceWidth, height, true);
        MoveWindow(disconnectedChoice, right - choiceWidth, top + 2 * step, choiceWidth, height, true);
        MoveWindow(trayChoice, right - choiceWidth, top + 3 * step, choiceWidth, height, true);

        int lastTop = top + 4 * step, more = right - button, less = more - gap - button;
        int labelTop = Px(SettingsInset + 1 + 4 * SettingRow, dpi) - settingsScrollOffset + Px(1, dpi);
        MoveWindow(intervalLabel, left, labelTop, Math.Max(1, fields - Px(8, dpi) - left), step - Px(1, dpi), true);
        intervalField = new Rect(fields, lastTop, less - gap, lastTop + height);
        int textHeight = Px(19, dpi);
        MoveWindow(intervalInput, intervalField.Left + Px(11, dpi), lastTop + (height - textHeight) / 2,
            Math.Max(1, intervalField.Width - Px(18, dpi)), textHeight, true);
        MoveWindow(intervalClear, intervalField.Right - Px(30, dpi), lastTop + Px(3, dpi), Px(27, dpi), Px(30, dpi), true);
        MoveWindow(intervalLess, less, lastTop, button, height, true);
        MoveWindow(intervalMore, more, lastTop, button, height, true);
        RefreshIntervalClear(GetFocus() == intervalInput);
        InvalidateRect(settingsWindow, 0, false);
    }

    private (int Left, int Right, int Fields, int ChoiceWidth) SettingsColumns(Rect bounds)
    {
        int margin = Px(SettingsInset + 1 + 15, settingsDpi);
        int right = bounds.Right - settingsScrollWidth - margin;
        int fields = Math.Min(margin + Px(132 + 12, settingsDpi), right - Px(104, settingsDpi));
        int choiceWidth = Math.Min(Px(192, settingsDpi), right - fields);
        return (margin, right, fields, choiceWidth);
    }

    private void ScrollSettingsWheel(short delta) => ScrollSettings(settingsScrollOffset - delta * Px(48, settingsDpi) / 120);

    private void ScrollSettingsBar(int command, int position)
    {
        if (!GetClientRect(settingsWindow, out Rect bounds)) return;
        ScrollSettings(command switch
        {
            0 => settingsScrollOffset - Px(20, settingsDpi),
            1 => settingsScrollOffset + Px(20, settingsDpi),
            2 => settingsScrollOffset - bounds.Height,
            3 => settingsScrollOffset + bounds.Height,
            4 or 5 => position,
            6 => 0,
            7 => settingsMaxScroll,
            _ => settingsScrollOffset
        });
    }

    private void ScrollSettings(int position)
    {
        int next = Math.Clamp(position, 0, settingsMaxScroll);
        if (next == settingsScrollOffset || !GetClientRect(settingsWindow, out Rect bounds)) return;
        CloseSettingsChoice();
        settingsScrollOffset = next;
        PositionSettingsControls(bounds);
        var bar = new ScrollInfo { Size = (uint)Marshal.SizeOf<ScrollInfo>(), Mask = 4, Position = next };
        SetScrollInfo(settingsScrollbar, 2, ref bar, true);
    }

    private void RevealSettingsControl(nint control)
    {
        if (settingsMaxScroll == 0 || !GetClientRect(settingsWindow, out Rect surface) ||
            !GetWindowRect(control, out Rect focused)) return;
        Point origin = default;
        if (!SettingsClientToScreen(settingsWindow, ref origin)) return;
        int top = focused.Top - origin.Y, bottom = focused.Bottom - origin.Y;
        int margin = Px(8, settingsDpi);
        if (top < margin) ScrollSettings(settingsScrollOffset + top - margin);
        else if (bottom > surface.Bottom - margin) ScrollSettings(settingsScrollOffset + bottom - surface.Bottom + margin);
    }

    private void PaintSettings(nint dc, Rect bounds)
    {
        int dpi = settingsDpi;
        NativeDrawing.Fill(dc, bounds, colors.Window);
        int inset = Px(SettingsInset, dpi);
        int cardRight = bounds.Right - settingsScrollWidth - inset;
        int cardBottom = Px(SettingsInset + SettingsCardHeight, dpi) - settingsScrollOffset;
        NativeDrawing.Rounded(dc, new Rect(inset, inset - settingsScrollOffset, cardRight, cardBottom), Px(20, dpi), colors.Card, colors.Outline);

        var (left, right, fields, _) = SettingsColumns(bounds);
        for (int i = 0; i < SettingLabels.Length; i++)
        {
            int top = Px(SettingsInset + 1 + SettingRow * i, dpi) - settingsScrollOffset;
            if (i != 0) NativeDrawing.Fill(dc, new Rect(left, top, right, top + Math.Max(1, Px(1, dpi))), colors.Outline);
            NativeDrawing.Text(dc, settingsFont, SettingLabels[i], new Rect(left, top, fields - Px(8, dpi), top + Px(SettingRow, dpi)), colors.Text);
        }
        NativeDrawing.Rounded(dc, intervalField, Px(12, dpi), colors.Field, colors.Outline);
        if (settingsKeyboardFocus && GetFocus() == intervalInput) PaintSettingsFocus(dc, intervalField);
        if (settingsError.Length == 0) return;

        var error = new Rect(inset, cardBottom + Px(12, dpi), cardRight, settingsContentHeight - inset - settingsScrollOffset);
        NativeDrawing.Rounded(dc, error, Px(12, dpi), colors.Card, colors.Error);
        var text = new Rect(error.Left + Px(12, dpi), error.Top + Px(9, dpi), error.Right - Px(12, dpi), error.Bottom - Px(9, dpi));
        NativeDrawing.Text(dc, settingsFont, settingsError, text, colors.Error, 0x0010);
    }

    private nint PaintIntervalEditor(nint dc)
    {
        SetBkColor(dc, colors.Field);
        SetTextColor(dc, colors.Text);
        return intervalBrush;
    }

    private bool FocusSettingsEditor(Point clientPoint)
    {
        if (!intervalField.Contains(clientPoint)) return false;
        SetFocus(intervalInput);
        return true;
    }

    private void PaintSettingsControl(DrawItemInfo item)
    {
        Rect bounds = item.Area;
        int dpi = settingsDpi;
        bool pressed = (item.State & 1) != 0;
        bool hovered = hotSettingsControl == item.Window;
        bool disabled = (item.State & 4) != 0;

        NativeDrawing.Fill(item.Dc, bounds, item.Id == IntervalClearId ? colors.Field : colors.Card);
        if (item.Id == IntervalLabelId)
        {
            NativeDrawing.Text(item.Dc, settingsFont, SettingLabels[4], bounds, colors.Text);
            return;
        }
        if (item.Id == StartupId)
        {
            int x = bounds.Left + Px(4, dpi), y = bounds.Top + (bounds.Height - Px(20, dpi)) / 2;
            var track = new Rect(x, y, x + Px(40, dpi), y + Px(20, dpi));
            uint background = settingsStartupEnabled ? colors.Accent :
                NativeDrawing.ColorRef(palette.Dark ? (hovered ? 0x343941 : 0x1E2229) : (hovered ? 0xECECEC : 0xF7F7F7));
            uint outline = settingsStartupEnabled ? background : NativeDrawing.ColorRef(palette.Dark ? 0x939499 : 0x929393);
            if (colors.HighContrast)
            {
                background = settingsStartupEnabled || hovered ? colors.Hover : colors.Field;
                outline = colors.Outline;
            }
            NativeDrawing.Rounded(item.Dc, track, Px(20, dpi), background, outline);
            int size = Px(12, dpi), inset = Px(4, dpi), dotX = settingsStartupEnabled ? track.Right - inset - size : track.Left + inset;
            int dotY = track.Top + (track.Height - size) / 2;
            uint dot = NativeDrawing.ColorRef(settingsStartupEnabled ? 0xFFFFFF : palette.Dark ? 0xCFD0D2 : 0x626365);
            if (colors.HighContrast) dot = settingsStartupEnabled || hovered ? colors.HoverText : colors.Text;
            NativeDrawing.Rounded(item.Dc, new Rect(dotX, dotY, dotX + size, dotY + size), size, dot, dot);
            bounds = new Rect(track.Left - Px(3, dpi), track.Top - Px(3, dpi), track.Right + Px(3, dpi), track.Bottom + Px(3, dpi));
        }
        else if (item.Id is ThemeId or DisconnectedId or TrayId)
        {
            (string[] options, int selected) = CurrentChoice((int)item.Id);
            bool open = settingsDropdown.IsOpenFor(item.Window);
            uint background = pressed || open ? colors.Pressed : hovered ? colors.Hover : colors.ChoiceField;
            NativeDrawing.Rounded(item.Dc, bounds, Px(12, dpi), background, colors.Outline);
            Rect value = new(bounds.Left + Px(16, dpi), bounds.Top, bounds.Right - Px(32, dpi), bounds.Bottom);
            bool hot = pressed || open || hovered;
            NativeDrawing.Text(item.Dc, settingsFont, options[selected], value, hot ? colors.HoverText : colors.Text);
            PaintChoiceChevron(item.Dc, bounds.Right - Px(16, dpi), bounds.Top + bounds.Height / 2, dpi,
                hot ? colors.HoverText : colors.Secondary);
        }
        else if (item.Id == IntervalClearId)
        {
            if (hovered || pressed)
            {
                uint background = pressed ? colors.Pressed : colors.Hover;
                NativeDrawing.Rounded(item.Dc, bounds, Px(8, dpi), background, background);
            }
            NativeDrawing.Text(item.Dc, settingsFont, "×", bounds, pressed || hovered ? colors.HoverText : colors.Secondary,
                AlignMiddle | AlignCenter | SingleLine);
        }
        else
        {
            uint background = pressed ? colors.Pressed : hovered && !disabled ? colors.Hover : colors.Button;
            NativeDrawing.Rounded(item.Dc, bounds, Px(12, dpi), background, colors.Outline);
            NativeDrawing.Text(item.Dc, settingsFont, item.Id == IntervalLessId ? "−" : "+", bounds,
                disabled ? colors.DisabledText : pressed || hovered ? colors.HoverText : colors.Text,
                AlignMiddle | AlignCenter | SingleLine);
        }

        if (settingsKeyboardFocus && GetFocus() == item.Window && !settingsDropdown.IsOpenFor(item.Window))
            PaintSettingsFocus(item.Dc, bounds);
    }

    private void PaintSettingsFocus(nint dc, Rect bounds)
    {
        int inset = Px(3, settingsDpi);
        var focus = new Rect(bounds.Left + inset, bounds.Top + inset, bounds.Right - inset, bounds.Bottom - inset);
        DrawFocusRect(dc, in focus);
    }

    private static void PaintChoiceChevron(nint dc, int x, int y, int dpi, uint color)
    {
        int half = Math.Max(4, Px(4, dpi)), rise = Math.Max(2, Px(2, dpi));
        nint pen = CreatePen(0, Math.Max(1, Px(1, dpi)), color);
        nint previous = SelectObject(dc, pen);
        try
        {
            MoveSettingsPen(dc, x - half, y - rise, 0);
            DrawSettingsLine(dc, x, y + rise);
            DrawSettingsLine(dc, x + half + 1, y - rise - 1);
        }
        finally
        {
            SelectObject(dc, previous);
            DeleteObject(pen);
        }
    }

    private void OnSettingsCommand(int id, int notification)
    {
        if (settingsSync || settingsWindow == 0) return;
        if (id == IntervalId)
        {
            if (notification == 0x0300 || notification == 0x0100) RefreshIntervalClear(GetFocus() == intervalInput);
            if (notification == 0x0300) ScheduleIntervalEdit();
            if (notification == 0x0100 && settingsKeyboardFocus) RevealSettingsControl(intervalInput);
            if (notification is 0x0100 or 0x0200) InvalidateRect(settingsWindow, 0, false);
            if (notification == 0x0200)
            {
                RefreshIntervalClear(false);
                CommitInterval();
            }
            return;
        }
        if (notification != 0) return;
        switch (id)
        {
            case StartupId:
                bool next = !settingsStartupEnabled;
                settingsApplyError = applyStartup(next);
                if (settingsApplyError == null) settingsStartupEnabled = next;
                UpdateStartupName();
                InvalidateRect(startupCheck, 0, false);
                UpdateSettingsError();
                break;
            case ThemeId:
            case DisconnectedId:
            case TrayId:
                OpenSettingsChoice(id, keyboard: false);
                break;
            case IntervalLessId:
            case IntervalMoreId:
                StepInterval(id == IntervalLessId ? -1 : 1);
                break;
            case IntervalClearId:
                SetFocus(intervalInput);
                SetWindowText(intervalInput, "");
                RefreshIntervalClear(false);
                break;
        }
    }

    private bool HandleSettingsKey(ref Message message)
    {
        bool inSettings = settingsWindow != 0 &&
            (message.Window == settingsWindow || IsChild(settingsWindow, message.Window) || settingsDropdown.IsEventTarget(message.Window));
        if (inSettings && message.Id is 0x0201 or 0x0203 or 0x0204 or 0x0207 or 0x020B)
            SetSettingsKeyboardFocus(false);
        if (inSettings && message.Id is KeyDown or 0x0104 &&
            message.WParam is 9 or Enter or 0x25 or 0x26 or 0x27 or 0x28 or 0x73)
            SetSettingsKeyboardFocus(true);
        if (settingsDropdown.HandleMessage(ref message)) return true;
        if (message.Id is not (KeyDown or 0x0104) || !inSettings) return false;

        int choice = message.Window == themeChoice ? ThemeId :
            message.Window == disconnectedChoice ? DisconnectedId : message.Window == trayChoice ? TrayId : 0;
        bool openChoice = message.Id == KeyDown ? message.WParam is Enter or 0x20 or 0x26 or 0x28 or 0x73 : message.WParam == 0x28;
        if (choice != 0 && openChoice)
        {
            SetSettingsKeyboardFocus(true);
            OpenSettingsChoice(choice, keyboard: true);
            return true;
        }
        if (message.Id != KeyDown) return false;

        if (message.WParam == Escape)
        {
            PostMessage(settingsWindow, Win32.Close, 0, 0);
            return true;
        }
        if (message.Window == intervalInput)
        {
            if (message.WParam == Enter) CommitInterval();
            else if (message.WParam is 0x26 or 0x28) StepInterval(message.WParam == 0x26 ? 1 : -1);
            else if (message.WParam == 0x41 && GetAsyncKeyState(0x11) < 0) SendMessage(intervalInput, 0x00B1, 0, -1);
            else return false;
            return true;
        }
        if (message.WParam == Enter && (message.Window == startupCheck || message.Window == intervalLess || message.Window == intervalMore))
        {
            OnSettingsCommand(message.Window == startupCheck ? StartupId : message.Window == intervalLess ? IntervalLessId : IntervalMoreId, 0);
            return true;
        }
        return false;
    }

    private void SetSettingsKeyboardFocus(bool keyboard)
    {
        if (settingsKeyboardFocus == keyboard) return;
        settingsKeyboardFocus = keyboard;
        InvalidateSettingsButtons();
        InvalidateRect(settingsWindow, 0, false);
    }

    private (string[] Options, int Selected) CurrentChoice(int id) => id switch
    {
        ThemeId => (ThemeChoices, Math.Max(0, Array.IndexOf(ThemeValues, settings.Theme))),
        DisconnectedId => (DisconnectedChoices, settings.HideDisconnected ? 1 : 0),
        _ => (TrayChoices, settings.SeparateIcons ? 0 : 1)
    };

    private void OpenSettingsChoice(int id, bool keyboard)
    {
        nint field = id == ThemeId ? themeChoice : id == DisconnectedId ? disconnectedChoice : trayChoice;
        (string[] options, int selected) = CurrentChoice(id);
        settingsDropdown.Open(settingsWindow, field, options, selected, settingsDpi, palette.Dark, selection =>
        {
            Settings next = settings.Copy();
            switch (id)
            {
                case ThemeId: next.Theme = ThemeValues[selection]; break;
                case DisconnectedId: next.HideDisconnected = selection == 1; break;
                case TrayId: next.SeparateIcons = selection == 0; break;
            }
            CommitSettings(next);
        }, keyboard, SettingLabels[id - StartupId] + "选项");
    }

    private void CloseSettingsChoice() => settingsDropdown.Dismiss();

    private void UpdateStartupName() => SetWindowText(startupCheck,
        "登录 Windows 后在后台启动" + (settingsStartupEnabled ? "（已开启）" : "（已关闭）"));

    private void UpdateSettingsChoiceNames()
    {
        SetValueName(themeChoice, ThemeId);
        SetValueName(disconnectedChoice, DisconnectedId);
        SetValueName(trayChoice, TrayId);

        void SetValueName(nint control, int id)
        {
            (string[] choices, int selected) = CurrentChoice(id);
            SetWindowText(control, SettingLabels[id - StartupId] + "：" + choices[selected]);
        }
    }

    private void RefreshIntervalClear(bool focused)
    {
        bool visible = focused && ControlText(intervalInput).Length != 0;
        ShowWindow(intervalClear, visible ? ShowWithoutActivation : Hide);
        SendMessage(intervalInput, 0x00D3, 3, (nint)((visible ? Px(23, settingsDpi) : 0) << 16));
    }

    private bool TryReadInterval(out int value) =>
        int.TryParse(ControlText(intervalInput), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) &&
        value >= Settings.MinPollSeconds && value <= Settings.MaxPollSeconds;

    private void StepInterval(int delta)
    {
        if (!TryReadInterval(out int value)) value = settings.PollSeconds;
        WriteInterval(Math.Clamp(value + delta, Settings.MinPollSeconds, Settings.MaxPollSeconds));
        CommitInterval();
    }

    private void WriteInterval(int seconds)
    {
        SetWindowText(intervalInput, seconds.ToString(CultureInfo.InvariantCulture));
        RefreshIntervalClear(GetFocus() == intervalInput);
    }

    private void ScheduleIntervalEdit()
    {
        intervalEditDeadline = Environment.TickCount64 + IntervalEditDelay;
        SetTimer(settingsWindow, IntervalTimer, IntervalEditDelay, 0);
    }

    private void CommitIntervalAfterTyping()
    {
        if (intervalEditDeadline == 0) return;
        long remaining = intervalEditDeadline - Environment.TickCount64;
        if (remaining > 0)
        {
            SetTimer(settingsWindow, IntervalTimer, (uint)remaining, 0);
            return;
        }
        CommitInterval();
    }

    private void CommitInterval()
    {
        intervalEditDeadline = 0;
        KillTimer(settingsWindow, IntervalTimer);
        if (settingsSync || intervalInput == 0) return;
        invalidInterval = !TryReadInterval(out int value);
        if (invalidInterval || value == settings.PollSeconds)
        {
            UpdateSettingsError();
            return;
        }
        Settings next = settings.Copy();
        next.PollSeconds = value;
        CommitSettings(next);
    }

    private void CommitSettings(Settings next)
    {
        if (settings.HasSamePreferences(next)) return;
        bool intervalChange = next.PollSeconds != settings.PollSeconds;
        settingsSync = true;
        try
        {
            settingsApplyError = applySettings(next);
            if (intervalChange && settingsApplyError != null) WriteInterval(settings.PollSeconds);
            UpdateSettingsChoiceNames();
            InvalidateSettingsButtons();
        }
        finally { settingsSync = false; }
        UpdateSettingsError();
    }

    private void UpdateSettingsError() => ShowSettingsError(settingsApplyError ?? (invalidInterval
        ? $"请输入 {Settings.MinPollSeconds}–{Settings.MaxPollSeconds} 之间的刷新秒数" : null));

    private void ShowSettingsError(string message)
    {
        if (settingsError == (message ?? "")) return;
        settingsError = message ?? "";
        if (settingsInitiallyPlaced && GetWindowRect(settingsWindow, out Rect bounds)) ResizeSettings(bounds);
        else InvalidateRect(settingsWindow, 0, false);
        if (settingsError.Length != 0) ScrollSettings(settingsMaxScroll);
    }

    private void DisposeSettingsFonts()
    {
        settingsDropdown.Dispose();
        if (settingsFont != 0) DeleteObject(settingsFont);
        if (settingsNumberFont != 0) DeleteObject(settingsNumberFont);
        if (intervalBrush != 0) DeleteObject(intervalBrush);
        GC.KeepAlive(settingsControlProcedure);
    }

    private nint ObserveSettingsControl(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint reference)
    {
        // A clear click keeps the caret in the editor so the field never commits between press and release.
        if (window == intervalClear && message == 0x0201) return 0;
        if (window == intervalClear && message == 0x0202)
        {
            OnSettingsCommand(IntervalClearId, 0);
            return 0;
        }
        if (message == 0x0200 && hotSettingsControl != window)
        {
            if (hotSettingsControl != 0) InvalidateRect(hotSettingsControl, 0, false);
            hotSettingsControl = window;
            var mouse = new SettingsMouseTrack { Size = (uint)Marshal.SizeOf<SettingsMouseTrack>(), Flags = 2, Window = window };
            TrackSettingsMouse(ref mouse);
            InvalidateRect(window, 0, false);
        }
        if (message == 0x02A3 && hotSettingsControl == window)
        {
            hotSettingsControl = 0;
            InvalidateRect(window, 0, false);
        }
        if (message == 0x0007 && settingsKeyboardFocus) RevealSettingsControl(window);
        if (message == 0x0082)
        {
            if (hotSettingsControl == window) hotSettingsControl = 0;
            RemoveSettingsControlSubclass(window, settingsControlProcedure, id);
        }
        return DefaultSettingsControl(window, message, wParam, lParam);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint SettingsControlProcedure(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint reference);

    [StructLayout(LayoutKind.Sequential)]
    private struct SettingsMouseTrack
    {
        public uint Size, Flags;
        public nint Window;
        public uint HoverTime;
    }

    [DllImport("comctl32.dll", EntryPoint = "SetWindowSubclass", ExactSpelling = true)]
    private static extern bool SetSettingsControlSubclass(nint window, SettingsControlProcedure procedure, nuint id, nuint reference);
    [DllImport("comctl32.dll", EntryPoint = "RemoveWindowSubclass", ExactSpelling = true)]
    private static extern bool RemoveSettingsControlSubclass(nint window, SettingsControlProcedure procedure, nuint id);
    [DllImport("comctl32.dll", EntryPoint = "DefSubclassProc", ExactSpelling = true)]
    private static extern nint DefaultSettingsControl(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "TrackMouseEvent", ExactSpelling = true)]
    private static extern bool TrackSettingsMouse(ref SettingsMouseTrack mouse);
    [DllImport("user32.dll", EntryPoint = "ClientToScreen", ExactSpelling = true)]
    private static extern bool SettingsClientToScreen(nint window, ref Point point);
    [DllImport("gdi32.dll", EntryPoint = "MoveToEx", ExactSpelling = true)]
    private static extern bool MoveSettingsPen(nint dc, int x, int y, nint previous);
    [DllImport("gdi32.dll", EntryPoint = "LineTo", ExactSpelling = true)]
    private static extern bool DrawSettingsLine(nint dc, int x, int y);
}
