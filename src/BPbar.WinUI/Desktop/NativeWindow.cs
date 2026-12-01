// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace BPbar.WinUI;

internal static class NativeWindow
{
    private const int NcRenderingPolicy = 2, UseImmersiveDarkMode = 20, WindowCornerPreference = 33, BorderColor = 34;
    private const int NcRenderingDisabled = 1, DoNotRound = 1, NoBorderColor = -2;
    private const uint NoZOrder = 0x0004, NoActivate = 0x0010, RootOwner = 3;

    public static void ConfigureTransient(Window window, Action hide)
    {
        var presenter = (OverlappedPresenter)window.AppWindow.Presenter;
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsAlwaysOnTop = true;
        window.AppWindow.IsShownInSwitchers = false;
        window.AppWindow.Closing += (_, args) =>
        {
            args.Cancel = true;
            hide();
        };
        SetDwmAttribute(window, NcRenderingPolicy, NcRenderingDisabled);
        SetDwmAttribute(window, WindowCornerPreference, DoNotRound);
        SetDwmAttribute(window, BorderColor, NoBorderColor);
    }

    public static double ScaleAt(Point position)
    {
        IntPtr monitor = MonitorFromPoint(position, 2);
        return GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96d : 1;
    }

    public static int Pixels(double dip, double scale) => (int)Math.Ceiling(dip * scale);

    public static void PlacePanel(Window window, RectInt32 clientBounds, int radius)
    {
        IntPtr hwnd = Handle(window);
        var info = new WindowInfo { Size = (uint)Marshal.SizeOf<WindowInfo>() };
        if (!GetWindowInfo(hwnd, ref info))
        {
            window.AppWindow.MoveAndResize(clientBounds);
            return;
        }

        RectInt32 bounds = WindowBoundsForClient(info, clientBounds);
        MoveWithoutActivation(hwnd, bounds);
        if (!GetWindowInfo(hwnd, ref info)) return;

        // The non-client insets can change when the panel moves to a monitor with different DPI.
        RectInt32 adjusted = WindowBoundsForClient(info, clientBounds);
        if (!adjusted.Equals(bounds))
        {
            MoveWithoutActivation(hwnd, adjusted);
            if (!GetWindowInfo(hwnd, ref info)) return;
        }

        ApplyRegion(hwnd, CreateRoundRectRgn(
            info.Client.Left - info.Window.Left, info.Client.Top - info.Window.Top,
            info.Client.Right - info.Window.Left, info.Client.Bottom - info.Window.Top,
            2 * radius, 2 * radius));
    }

    public static void ClipMenuAnchor(Window window) =>
        ApplyRegion(Handle(window), CreateRectRgn(0, 0, 0, 0));

    public static void Activate(Window window)
    {
        window.Activate();
        SetForegroundWindow(Handle(window));
    }

    public static IntPtr Foreground => GetForegroundWindow();

    public static bool IsWindowOrOwned(Window window, IntPtr foreground)
    {
        if (foreground == IntPtr.Zero) return false;
        IntPtr hwnd = Handle(window);
        return foreground == hwnd || GetAncestor(foreground, RootOwner) == hwnd;
    }

    public static void SetCaptionTheme(Window window, bool dark) =>
        SetDwmAttribute(window, UseImmersiveDarkMode, dark ? 1 : 0);

    private static RectInt32 WindowBoundsForClient(WindowInfo info, RectInt32 client) => new(
        client.X - (info.Client.Left - info.Window.Left),
        client.Y - (info.Client.Top - info.Window.Top),
        client.Width + (info.Window.Right - info.Window.Left) - (info.Client.Right - info.Client.Left),
        client.Height + (info.Window.Bottom - info.Window.Top) - (info.Client.Bottom - info.Client.Top));

    private static void MoveWithoutActivation(IntPtr hwnd, RectInt32 bounds) =>
        SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, NoZOrder | NoActivate);

    private static void ApplyRegion(IntPtr hwnd, IntPtr region)
    {
        if (region != IntPtr.Zero && SetWindowRgn(hwnd, region, true) == 0)
            DeleteObject(region);
    }

    private static IntPtr Handle(Window window) => WinRT.Interop.WindowNative.GetWindowHandle(window);

    private static void SetDwmAttribute(Window window, int attribute, int value) =>
        DwmSetWindowAttribute(Handle(window), attribute, ref value, sizeof(int));

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowInfo
    {
        public uint Size;
        public NativeRect Window, Client;
        public uint Style, ExtendedStyle, Status, HorizontalBorder, VerticalBorder;
        public ushort WindowType, CreatorVersion;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point point, uint flags);
    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]
    private static extern bool GetWindowInfo(IntPtr hwnd, ref WindowInfo info);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);
}
