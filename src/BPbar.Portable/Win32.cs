// SPDX-License-Identifier: MIT
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace BPbar.Portable;

internal static class Win32
{
    internal const uint Activate = 0x0006, Close = 0x0010, SettingChange = 0x001A, EraseBackground = 0x0014;
    internal const uint Paint = 0x000F, ContextMenu = 0x007B, KeyDown = 0x0100, Command = 0x0111, Timer = 0x0113;
    internal const uint ControlColorEdit = 0x0133, ControlColorListBox = 0x0134, ControlColorStatic = 0x0138;
    internal const uint ThemeChanged = 0x031A, DpiChanged = 0x02E0, DrawItem = 0x002B;
    internal const uint DisplayChanged = 0x007E, WindowPositionChanged = 0x0047, SetWorkArea = 0x002F;
    internal const uint App = 0x8000, MenuOrChild = 0x40000000, Visible = 0x10000000, TabStop = 0x00010000;
    internal const uint Popup = 0x80000000, Caption = 0x00C00000, SystemMenu = 0x00080000;
    internal const uint ToolWindow = 0x80, ControlParent = 0x10000, ClientEdge = 0x200;
    internal const uint NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10;
    internal const uint AlignCenter = 1, AlignRight = 2, AlignMiddle = 4, SingleLine = 0x20, NoPrefix = 0x800, EndEllipsis = 0x8000;
    internal const int Hide = 0, ShowNormal = 1, ShowWithoutActivation = 4, Restore = 9;
    internal const int Escape = 27, Enter = 13;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    internal delegate nint WindowProcedure(nint hwnd, uint message, nuint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    internal struct WindowClass
    {
        public uint Size, Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, Menu, Name, SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point
    {
        public int X, Y;
        public Point(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left, Top, Right, Bottom;
        public Rect(int left, int top, int right, int bottom) { Left = left; Top = top; Right = right; Bottom = bottom; }
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
        public readonly bool Contains(Point p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Message
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public Point Point;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct PaintInfo
    {
        public nint Dc;
        public int Erase;
        public Rect Area;
        public int Restore, Incremental;
        public fixed byte Reserved[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DrawItemInfo
    {
        public uint ControlType, Id, Item, Action, State;
        public nint Window, Dc;
        public Rect Area;
        public nuint Data;
    }

    internal static Exception LastError(string operation) => new Win32Exception(Marshal.GetLastPInvokeError(), operation);
    internal static int Low(nint value) => (ushort)(long)value;
    internal static int High(nint value) => (ushort)((long)value >> 16);
    internal static Point UnpackPoint(nint value) => new((short)Low(value), (short)High(value));

    internal static nint MakeWindow(uint extended, string type, string title, uint style, nint parent, int id, nint instance)
    {
        nint window = CreateWindowEx(extended, type, title, style, 0, 0, 0, 0, parent, id, instance, 0);
        if (window == 0) throw LastError("无法创建 BPbar 窗口");
        return window;
    }

    internal static nint RegisterClass(string name, WindowProcedure procedure, uint style = 0)
    {
        nint instance = GetModuleHandle(null);
        nint className = Marshal.StringToHGlobalUni(name);
        try
        {
            var registration = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(),
                Style = style,
                Instance = instance,
                Name = className,
                Cursor = LoadCursor(0, 32512),
                Procedure = Marshal.GetFunctionPointerForDelegate(procedure)
            };
            if (RegisterClassEx(ref registration) == 0) throw LastError("无法注册 BPbar 窗口类");
            return instance;
        }
        finally { Marshal.FreeHGlobal(className); }
    }

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode, ExactSpelling = true)] internal static extern nint GetModuleHandle(string name);
    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", ExactSpelling = true, SetLastError = true)] private static extern ushort RegisterClassEx(ref WindowClass value);
    [DllImport("user32.dll", EntryPoint = "UnregisterClassW", CharSet = CharSet.Unicode, ExactSpelling = true)] internal static extern bool UnregisterClass(string name, nint instance);
    [DllImport("user32.dll", EntryPoint = "LoadCursorW", ExactSpelling = true)] internal static extern nint LoadCursor(nint instance, nint name);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)] private static extern nint CreateWindowEx(uint extended, string type, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint parameters);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW", ExactSpelling = true)] internal static extern nint DefWindowProc(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] internal static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "GetMessageW", ExactSpelling = true, SetLastError = true)] internal static extern int GetMessage(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll")] internal static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW", ExactSpelling = true)] internal static extern nint DispatchMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "IsDialogMessageW", ExactSpelling = true)] internal static extern bool IsDialogMessage(nint window, ref Message message);
    [DllImport("user32.dll", EntryPoint = "PostMessageW", ExactSpelling = true, SetLastError = true)] internal static extern bool PostMessage(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] internal static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)] internal static extern nint SendMessage(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode, ExactSpelling = true)] internal static extern nint SendMessage(nint window, uint message, nuint wParam, string lParam);
    [DllImport("user32.dll", EntryPoint = "SetWindowTextW", CharSet = CharSet.Unicode, ExactSpelling = true)] internal static extern bool SetWindowText(nint window, string text);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", ExactSpelling = true)] internal static extern unsafe int GetWindowText(nint window, char* text, int length);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode, ExactSpelling = true)] internal static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] internal static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] internal static extern bool IsChild(nint parent, nint child);
    [DllImport("user32.dll")] internal static extern bool UpdateWindow(nint window);
    [DllImport("user32.dll")] internal static extern bool EnableWindow(nint window, bool enabled);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern nint SetFocus(nint window);
    [DllImport("user32.dll")] internal static extern nint GetFocus();
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] internal static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll")] internal static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern nint MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", ExactSpelling = true)] internal static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] internal static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] internal static extern bool GetClientRect(nint window, out Rect bounds);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(nint window, out Rect bounds);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] internal static extern bool MoveWindow(nint window, int x, int y, int w, int h, bool repaint);
    [DllImport("user32.dll")] internal static extern bool AdjustWindowRectExForDpi(ref Rect rect, uint style, bool menu, uint extended, uint dpi);
    [DllImport("user32.dll")] internal static extern int SetWindowRgn(nint window, nint region, bool redraw);
    [DllImport("dwmapi.dll")] internal static extern int DwmSetWindowAttribute(nint window, uint attribute, ref int value, uint size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] internal static extern int SetWindowTheme(nint window, string subApp, string subId);
    [DllImport("user32.dll")] internal static extern nuint SetTimer(nint window, nuint id, uint interval, nint callback);
    [DllImport("user32.dll")] internal static extern bool KillTimer(nint window, nuint id);
    [DllImport("user32.dll")] internal static extern bool InvalidateRect(nint window, nint rect, bool erase);
    [DllImport("user32.dll")] internal static extern nint BeginPaint(nint window, out PaintInfo paint);
    [DllImport("user32.dll")] internal static extern bool EndPaint(nint window, in PaintInfo paint);
    [DllImport("user32.dll")] internal static extern nint GetDC(nint window);
    [DllImport("user32.dll")] internal static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] internal static extern int FillRect(nint dc, in Rect rect, nint brush);
    [DllImport("user32.dll", EntryPoint = "DrawTextW", CharSet = CharSet.Unicode, ExactSpelling = true)] internal static extern int DrawText(nint dc, string text, int length, ref Rect rect, uint format);
    [DllImport("user32.dll")] internal static extern bool DrawFocusRect(nint dc, in Rect rect);
    [DllImport("gdi32.dll")] internal static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")] internal static extern nint CreatePen(int style, int width, uint color);
    [DllImport("gdi32.dll")] internal static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] internal static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] internal static extern uint SetBkColor(nint dc, uint color);
    [DllImport("gdi32.dll")] internal static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32.dll")] internal static extern bool RoundRect(nint dc, int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] internal static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll", EntryPoint = "CreateFontW", CharSet = CharSet.Unicode, ExactSpelling = true)] internal static extern nint CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeout, uint charset, uint outPrecision, uint clipPrecision, uint quality, uint pitchFamily, string name);
    [DllImport("gdi32.dll")] internal static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] internal static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] internal static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] internal static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint op);
}
