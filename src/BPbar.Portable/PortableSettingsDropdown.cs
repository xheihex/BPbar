// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal sealed partial class PortableSettingsDropdown : IDisposable
{
    private const string ClassName = "BPbar.Portable.SettingsDropdown";
    private const uint DropShadow = 0x00020000, NeverActivate = 0x08000000, ShowPositioned = 0x0040;
    private const uint MouseActivate = 0x0021, MouseMove = 0x0200, MouseLeave = 0x02A3, CaptureChanged = 0x0215;
    private const uint LeftDown = 0x0201, LeftUp = 0x0202, LeftDoubleClick = 0x0203;
    private const uint RightDown = 0x0204, MiddleDown = 0x0207, ExtraDown = 0x020B;
    private const uint NonClientLeftDown = 0x00A1, NonClientRightDown = 0x00A4, CancelMode = 0x001F;
    private const uint SystemKeyDown = 0x0104;
    private const int Home = 0x24, End = 0x23, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28;
    private const int Tab = 9, Space = 32, F4 = 0x73;
    private const int RowHeight = 36, ContentInset = 5, ShadowSpace = 12;

    private readonly WindowProcedure procedure;
    private readonly RowWindowProcedure rowProcedure;
    private nint instance, window, field, font;
    private nint[] rowWindows = [];
    private nint trackedRow;
    private Rect bounds;
    private string[] options = [];
    private Action<int> commit;
    private int dpi;
    private int selected, candidate, hovered = -1, pressed = -1;
    private Point keyboardPointer;
    private bool keyboardFocus, trackingPointer;
    private SurfaceColors colors;

    internal PortableSettingsDropdown()
    {
        procedure = ProcessWindowMessage;
        rowProcedure = ProcessRowMessage;
    }

    internal bool IsOpenFor(nint control) => window != 0 && field == control;
    internal bool IsEventTarget(nint target) => window != 0 && (target == window || IsChild(window, target));

    internal void ApplyTheme(bool dark)
    {
        colors = new SurfaceColors(dark);
        if (window != 0) InvalidatePopup();
    }

    internal void Open(nint owner, nint control, string[] choices, int selectedIndex, int scale, bool dark,
        Action<int> onCommit, bool keyboard, string name = null)
    {
        Dismiss();
        if (!GetWindowRect(control, out Rect anchor) || anchor.Width <= 0 || choices.Length == 0) return;
        if (instance == 0) instance = RegisterClass(ClassName, procedure, DropShadow);

        dpi = scale;
        options = choices;
        selected = Math.Clamp(selectedIndex, 0, options.Length - 1);
        candidate = selected;
        keyboardFocus = keyboard;
        if (keyboard) GetCursorPos(out keyboardPointer);
        ApplyTheme(dark);
        field = control;
        commit = onCommit;

        int height = Pixels(ContentInset * 2 + RowHeight * options.Length);
        bounds = new Rect(0, 0, anchor.Width, height);
        Rect selectedRow = Row(selected, bounds);
        int x = anchor.Left;
        int y = anchor.Top + anchor.Height / 2 - (selectedRow.Top + selectedRow.Height / 2);
        var midpoint = new Point(anchor.Left + anchor.Width / 2, anchor.Top + anchor.Height / 2);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfo(MonitorFromPoint(midpoint, 2), ref info))
        {
            int shadow = Pixels(ShadowSpace);
            x = FitPopupAxis(x, info.Work.Left, info.Work.Right, anchor.Width, shadow);
            y = FitPopupAxis(y, info.Work.Top, info.Work.Bottom, height, shadow);
        }

        try
        {
            font = NativeDrawing.Font(Pixels(13), 400, "Microsoft YaHei UI");
            window = MakeWindow(NeverActivate | ToolWindow, ClassName, name ?? "设置选项", Popup | 0x02000000, owner, 0, instance);
            nint region = CreateRoundRectRgn(0, 0, bounds.Width, bounds.Height, Pixels(20), Pixels(20));
            if (region != 0 && SetWindowRgn(window, region, false) == 0) DeleteObject(region);
            SetFocus(field);
            if (!SetWindowPos(window, 0, x, y, bounds.Width, bounds.Height, NoActivate | ShowPositioned))
                throw LastError("无法显示 BPbar 设置选项");
            MakeAccessibleRows();
            InvalidateRect(field, 0, false);
        }
        catch
        {
            Dismiss();
            throw;
        }
    }

    private static int FitPopupAxis(int origin, int start, int end, int length, int shadow)
    {
        // Preserve alignment whenever the shadow already fits. Give the visible rows
        // priority over the shadow when the work area is only just large enough.
        int margin = Math.Min(shadow, Math.Max(0, (end - start - length) / 2));
        int minimum = start + margin;
        return Math.Clamp(origin, minimum, Math.Max(minimum, end - margin - length));
    }

    internal bool HandleMessage(ref Message message)
    {
        if (window == 0) return false;
        if (!IsEventTarget(message.Window) && message.Id is LeftDown or LeftDoubleClick or RightDown or MiddleDown or ExtraDown
            or NonClientLeftDown or NonClientRightDown)
        {
            Dismiss();
            return false;
        }
        if (message.Id is not (KeyDown or SystemKeyDown)) return false;
        if (message.Window != field && !IsEventTarget(message.Window))
        {
            Dismiss();
            return false;
        }

        int key = (int)message.WParam;
        if (message.Id == SystemKeyDown && key is Up or Down)
        {
            Dismiss();
            return true;
        }
        switch (key)
        {
            case Escape:
            case F4:
                Dismiss();
                return true;
            case Tab:
                Dismiss();
                return false;
            case Enter:
            case Space:
                Commit(candidate);
                return true;
            case Up:
            case Left:
                MoveKeyboardFocus(Math.Max(0, candidate - 1));
                return true;
            case Down:
            case Right:
                MoveKeyboardFocus(Math.Min(options.Length - 1, candidate + 1));
                return true;
            case Home:
                MoveKeyboardFocus(0);
                return true;
            case End:
                MoveKeyboardFocus(options.Length - 1);
                return true;
            default:
                return false;
        }
    }

    internal void Dismiss()
    {
        nint handle = window;
        nint anchor = field;
        window = field = 0;
        rowWindows = [];
        trackedRow = 0;
        hovered = pressed = -1;
        trackingPointer = false;
        options = [];
        commit = null;

        if (handle != 0) DestroyWindow(handle);
        if (font != 0) DeleteObject(font);
        font = 0;
        if (anchor != 0) InvalidateRect(anchor, 0, false);
    }

    public void Dispose()
    {
        Dismiss();
        if (instance != 0) UnregisterClass(ClassName, instance);
        instance = 0;
        GC.KeepAlive(rowProcedure);
    }

    private nint ProcessWindowMessage(nint handle, uint message, nuint wParam, nint lParam)
    {
        try
        {
            switch (message)
            {
                case MouseActivate:
                    return 3; // MA_NOACTIVATE
                case EraseBackground:
                    return 1;
                case Paint:
                    NativeDrawing.BufferedPaint(handle, PaintPopup);
                    return 0;
                case DrawItem:
                    var item = Marshal.PtrToStructure<DrawItemInfo>(lParam);
                    PaintRow(item.Dc, item.Area, (int)item.Id - 1);
                    return 1;
                case Command when High((nint)wParam) == 0 && Low((nint)wParam) is > 0:
                    int invoked = Low((nint)wParam) - 1;
                    if (invoked < options.Length && lParam == rowWindows[invoked]) Commit(invoked);
                    return 0;
                case MouseMove:
                    if (!trackingPointer)
                    {
                        var request = new PointerTracking { Size = (uint)Marshal.SizeOf<PointerTracking>(), Flags = 2, Window = handle };
                        trackingPointer = TrackMouseEvent(ref request);
                    }
                    MovePointer(UnpackPoint(lParam));
                    return 0;
                case MouseLeave:
                    trackingPointer = false;
                    SetHover(-1);
                    return 0;
                case LeftDown:
                    int hit = RowAt(UnpackPoint(lParam));
                    if (hit < 0) return 0;
                    SetCapture(handle);
                    pressed = hit;
                    candidate = hit;
                    keyboardFocus = false;
                    hovered = hit;
                    InvalidatePopup();
                    return 0;
                case LeftUp:
                    int released = RowAt(UnpackPoint(lParam));
                    int pressedRow = pressed;
                    pressed = -1;
                    if (GetCapture() == handle) ReleaseCapture();
                    if (pressedRow >= 0 && pressedRow == released) Commit(released);
                    else InvalidatePopup();
                    return 0;
                case CaptureChanged:
                    if (pressed >= 0)
                    {
                        pressed = -1;
                        InvalidatePopup();
                    }
                    return 0;
                case CancelMode:
                case Win32.Close:
                    Dismiss();
                    return 0;
            }
        }
        catch (Exception error)
        {
            Files.Log("settings dropdown: " + error);
            Dismiss();
            return 0;
        }
        return DefWindowProc(handle, message, wParam, lParam);
    }

    private Rect Row(int index, Rect area) => new(Pixels(ContentInset), Pixels(ContentInset + RowHeight * index),
        area.Right - Pixels(ContentInset), Pixels(ContentInset + RowHeight * (index + 1)));

    private void MakeAccessibleRows()
    {
        const uint OwnerDraw = 0x0B;
        rowWindows = new nint[options.Length];
        for (int index = 0; index < options.Length; index++)
        {
            string caption = options[index] + (index == selected ? "（当前项）" : "");
            nint row = MakeWindow(0, "Button", caption, MenuOrChild | Visible | OwnerDraw, window, index + 1, instance);
            rowWindows[index] = row;
            if (!SetRowSubclass(row, rowProcedure, (nuint)index + 1, 0)) throw LastError("无法初始化 BPbar 设置选项");
            Rect position = Row(index, bounds);
            MoveWindow(row, position.Left, position.Top, position.Width, position.Height, true);
        }
    }

    private nint ProcessRowMessage(nint row, uint message, nuint wParam, nint lParam, nuint id, nuint reference)
    {
        if (message == 0x0082)
        {
            RemoveRowSubclass(row, rowProcedure, id);
            return DefaultRowMessage(row, message, wParam, lParam);
        }
        if (window == 0) return DefaultRowMessage(row, message, wParam, lParam);
        if (message == MouseActivate) return 3;
        if (message == MouseLeave && trackedRow == row)
        {
            trackedRow = 0;
            SetHover(-1);
            return 0;
        }
        if (message is MouseMove or LeftDown or LeftUp)
        {
            if (message == MouseMove && trackedRow != row)
            {
                var request = new PointerTracking { Size = (uint)Marshal.SizeOf<PointerTracking>(), Flags = 2, Window = row };
                if (TrackMouseEvent(ref request)) trackedRow = row;
            }
            Rect area = Row((int)id - 1, bounds);
            Point point = UnpackPoint(lParam);
            nint translated = (ushort)(point.X + area.Left) | ((ushort)(point.Y + area.Top) << 16);
            if (message == MouseMove) MovePointer(UnpackPoint(translated));
            else ProcessWindowMessage(window, message, wParam, translated);
            return 0;
        }
        return DefaultRowMessage(row, message, wParam, lParam);
    }

    private void InvalidatePopup()
    {
        InvalidateRect(window, 0, false);
        foreach (nint row in rowWindows)
            if (row != 0) InvalidateRect(row, 0, false);
    }

    private int RowAt(Point point)
    {
        for (int i = 0; i < options.Length; i++)
            if (Row(i, bounds).Contains(point)) return i;
        return -1;
    }

    private int Pixels(int value) => (value * dpi + 48) / 96;

    private void MovePointer(Point point)
    {
        int row = RowAt(point);
        if (keyboardFocus && row >= 0)
        {
            if (GetCursorPos(out Point cursor) && cursor.X == keyboardPointer.X && cursor.Y == keyboardPointer.Y) return;
            keyboardFocus = false;
            InvalidatePopup();
        }
        SetHover(row);
    }

    private void SetHover(int row)
    {
        if (hovered == row) return;
        hovered = row;
        InvalidatePopup();
    }

    private void MoveKeyboardFocus(int row)
    {
        candidate = row;
        hovered = -1;
        keyboardFocus = true;
        GetCursorPos(out keyboardPointer);
        InvalidatePopup();
    }

    private void Commit(int row)
    {
        Action<int> accepted = commit;
        Dismiss();
        accepted?.Invoke(row);
    }

    private void PaintPopup(nint dc, Rect area)
    {
        int border = Pixels(1);
        int diameter = Pixels(20);
        NativeDrawing.Fill(dc, area, colors.Outline);
        NativeDrawing.Rounded(dc, new Rect(border, border, area.Right - border, area.Bottom - border),
            diameter - 2 * border, colors.ChoicePopup, colors.ChoicePopup);

        for (int index = 0; index < options.Length; index++)
        {
            Rect row = Row(index, area);
            PaintRow(dc, row, index);
        }
    }

    private void PaintRow(nint dc, Rect row, int index)
    {
        if (index < 0 || index >= options.Length) return;
        NativeDrawing.Fill(dc, row, colors.ChoicePopup);
        bool hasPointer = index == hovered;
        if (hasPointer || index == selected)
        {
            uint fill = hasPointer ? index == pressed ? colors.Pressed : colors.Hover : colors.ChoiceSelection;
            NativeDrawing.Rounded(dc, row, Pixels(12), fill, fill);
        }
        if (index == selected)
        {
            int width = Pixels(3), height = Pixels(16);
            int left = row.Left + (ContentInset + 1) * dpi / 96 - Pixels(ContentInset);
            int top = row.Top + (row.Height - height + 1) / 2;
            var marker = new Rect(left, top, left + width, top + height);
            NativeDrawing.Rounded(dc, marker, width, colors.ChoiceIndicator, colors.ChoiceIndicator);
            int cap = width / 2;
            NativeDrawing.Fill(dc, new Rect(left, top + cap, left + width, top + height - cap), colors.ChoiceIndicator);
        }
        var label = new Rect(row.Left + Pixels(16) - Pixels(ContentInset), row.Top, row.Right - Pixels(11), row.Bottom);
        NativeDrawing.Text(dc, font, options[index], label, hasPointer ? colors.HoverText : colors.Text);
        if (keyboardFocus && index == candidate)
        {
            int border = Pixels(1);
            var focus = new Rect(row.Left + border, row.Top + border, row.Right - border, row.Bottom - border);
            DrawFocusRect(dc, in focus);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint RowWindowProcedure(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint reference);
    [StructLayout(LayoutKind.Sequential)]
    private struct PointerTracking
    {
        public uint Size, Flags;
        public nint Window;
        public uint HoverTime;
    }

    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref PointerTracking tracking);
    [DllImport("user32.dll")] private static extern nint SetCapture(nint window);
    [DllImport("user32.dll")] private static extern nint GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("comctl32.dll", EntryPoint = "SetWindowSubclass", ExactSpelling = true)]
    private static extern bool SetRowSubclass(nint window, RowWindowProcedure callback, nuint id, nuint reference);
    [DllImport("comctl32.dll", EntryPoint = "RemoveWindowSubclass", ExactSpelling = true)]
    private static extern bool RemoveRowSubclass(nint window, RowWindowProcedure callback, nuint id);
    [DllImport("comctl32.dll", EntryPoint = "DefSubclassProc", ExactSpelling = true)]
    private static extern nint DefaultRowMessage(nint window, uint message, nuint wParam, nint lParam);
}
