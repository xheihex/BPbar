// SPDX-License-Identifier: MIT
using System;
using Rectangle = System.Drawing.Rectangle;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Microsoft.Win32;

namespace BPbar.MewUI;

internal static class DesktopNative
{
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct PixelPoint(int X, int Y);
    [StructLayout(LayoutKind.Sequential)]
    private struct Bounds
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle Rectangle => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Bounds Display, Work; public uint Flags; }

    internal static PixelPoint Cursor => GetCursorPos(out var point) ? point : default;
    // A keyboard request has no icon click coordinates. Use the notification area's
    // taskbar to select the monitor, leaving all edge and DPI calculations to Position.
    internal static PixelPoint TrayAnchor => GetWindowRect(FindWindowW("Shell_TrayWnd", null), out var bar)
        ? new((bar.Left + bar.Right) / 2, (bar.Top + bar.Bottom) / 2) : Cursor;
    internal static PixelPoint Center(Window window) => GetWindowRect(window.Handle, out var frame)
        ? new((frame.Left + frame.Right) / 2, (frame.Top + frame.Bottom) / 2) : Cursor;

    internal static void Position(Window window, PixelPoint anchor, BatteryView view)
    {
        var monitor = MonitorFromPoint(anchor, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(monitor, ref info)) return;
        double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96d : window.DpiScale;
        var bounds = PanelBounds(info.Display.Rectangle, info.Work.Rectangle, scale, view.PreferredHeightPixels(scale));
        var wanted = WindowSize.Fixed(bounds.Width / scale, bounds.Height / scale);
        window.MoveToScreenPixels(bounds.X, bounds.Y);
        // Moving between monitors can apply WM_DPICHANGED's suggested rectangle
        // even when the declarative DIP size is unchanged.
        if (!wanted.Equals(window.WindowSize) ||
            LayoutRounding.RoundToPixelInt(window.ClientSize.Width, window.DpiScale) != bounds.Width ||
            LayoutRounding.RoundToPixelInt(window.ClientSize.Height, window.DpiScale) != bounds.Height)
            window.WindowSize = wanted;
    }

    internal static Rectangle PanelBounds(Rectangle display, Rectangle work, double scale, int preferredHeightPixels)
    {
        int width = Math.Clamp(LayoutRounding.RoundToPixelInt(416, scale), 1, Math.Max(1, work.Width));
        int height = Math.Clamp(preferredHeightPixels, 1, TrayPlacement.MaxPanelHeight(display.Height, work.Height));
        var origin = TrayPlacement.Origin(display, work, width, height, LayoutRounding.RoundToPixelInt(12, scale));
        return new Rectangle(origin, new System.Drawing.Size(width, height));
    }

    internal static void RoundCorners(Window window)
    {
        if (!GetWindowRect(window.Handle, out var frame)) return;
        int diameter = Math.Max(1, (int)Math.Round(20 * window.DpiScale));
        var region = CreateRoundRectRgn(0, 0, frame.Right - frame.Left + 1, frame.Bottom - frame.Top + 1, diameter, diameter);
        if (region != 0 && SetWindowRgn(window.Handle, region, true) == 0) DeleteObject(region);
    }

    internal static bool Cloak(Window window, bool active)
    {
        int cloak = active ? 1 : 0;
        return DwmSetWindowAttribute(window.Handle, 13, ref cloak, sizeof(int)) >= 0;
    }

    internal static void Conceal(Window window)
    {
        if (Cloak(window, true)) return;
        // A zero-area region also prevents user-visible prewarming when DWM cloaking is unavailable.
        var region = CreateRectRgn(0, 0, 0, 0);
        if (region != 0 && SetWindowRgn(window.Handle, region, false) != 0) return;
        if (region != 0) DeleteObject(region);
        throw new InvalidOperationException("无法隐藏正在准备的电量面板。");
    }
    internal static bool IsVisible(Window window) => window != null && IsWindowVisible(window.Handle);
    internal static bool HasForeground(Window window)
    {
        if (window == null || window.Handle == 0) return false;
        var foreground = GetForegroundWindow();
        return foreground == window.Handle || (foreground != 0 && GetAncestor(foreground, 3) == window.Handle);
    }
    internal static void ShowError(string message) => MessageBoxW(0, message, "BPbar", 0x10);

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static string LoginCommand => "\"" + Environment.ProcessPath + "\" --background";
    internal static bool LoginEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return string.Equals(key?.GetValue("BPbar") as string, LoginCommand, StringComparison.OrdinalIgnoreCase);
    }
    internal static string SetLogin(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue("BPbar", LoginCommand);
            else if (LoginEnabled()) key.DeleteValue("BPbar", false);
            return null;
        }
        catch (Exception e) { return "无法更新登录后启动：" + e.Message; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint FindWindowW(string className, string title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out Bounds bounds);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out PixelPoint point);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint kind);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(PixelPoint point, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int length);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int x, int y, int right, int bottom);
    [DllImport("gdi32.dll")] private static extern nint CreateRoundRectRgn(int x, int y, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int MessageBoxW(nint owner, string text, string title, uint type);
}
