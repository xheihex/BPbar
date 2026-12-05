// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;

namespace BPbar.WinUI;

internal interface IPanelInputMonitor
{
    IntPtr Foreground { get; }
    bool IsOwnedBy(IntPtr target, IntPtr owner);
    void Start(Action foregroundChanged, Action<IntPtr> pointerPressed);
    void Stop();
}

internal sealed class PanelInputMonitor : IPanelInputMonitor
{
    private const uint SystemForeground = 0x0003, OutOfContext = 0, Root = 2, Owner = 4;
    private const int LowLevelMouse = 14;
    private const int LeftDown = 0x0201, RightDown = 0x0204, MiddleDown = 0x0207, ExtraButtonDown = 0x020B;

    private readonly WinEventCallback foregroundCallback;
    private readonly MouseHookCallback mouseCallback;
    private IntPtr foregroundHook, mouseHook;
    private Action foregroundChanged;
    private Action<IntPtr> pointerPressed;

    public PanelInputMonitor()
    {
        foregroundCallback = OnForegroundChanged;
        mouseCallback = OnMouseEvent;
    }

    public IntPtr Foreground => GetForegroundWindow();

    public bool IsOwnedBy(IntPtr target, IntPtr owner)
    {
        // The panel itself has a hidden taskbar owner. Its menu belongs to the
        // panel even though a root-owner lookup goes one window further.
        for (var window = GetAncestor(target, Root); window != IntPtr.Zero; window = GetWindow(window, Owner))
            if (window == owner) return true;
        return false;
    }

    public void Start(Action foregroundChanged, Action<IntPtr> pointerPressed)
    {
        this.foregroundChanged = foregroundChanged;
        this.pointerPressed = pointerPressed;
        foregroundHook = SetWinEventHook(SystemForeground, SystemForeground, IntPtr.Zero,
            foregroundCallback, 0, 0, OutOfContext);
        if (foregroundHook == IntPtr.Zero) Files.Log("panel: could not subscribe to foreground changes");

        // A click on a window that doesn't activate still counts as an outside click.
        mouseHook = SetWindowsHookEx(LowLevelMouse, mouseCallback, GetModuleHandle(null), 0);
        if (mouseHook == IntPtr.Zero) Files.Log("panel: could not subscribe to outside mouse presses");
    }

    public void Stop()
    {
        if (foregroundHook != IntPtr.Zero)
        {
            IntPtr hook = foregroundHook;
            foregroundHook = IntPtr.Zero;
            UnhookWinEvent(hook);
        }
        if (mouseHook != IntPtr.Zero)
        {
            IntPtr hook = mouseHook;
            mouseHook = IntPtr.Zero;
            UnhookWindowsHookEx(hook);
        }
    }

    private void OnForegroundChanged(IntPtr hook, uint eventId, IntPtr hwnd, int objectId, int childId, uint thread, uint time)
    {
        if (hook == foregroundHook) foregroundChanged();
    }

    private IntPtr OnMouseEvent(int code, IntPtr message, IntPtr data)
    {
        if (code == 0 && mouseHook != IntPtr.Zero &&
            message.ToInt32() is LeftDown or RightDown or MiddleDown or ExtraButtonDown)
        {
            // The leading member of MSLLHOOKSTRUCT is a screen-space POINT.
            var point = Marshal.PtrToStructure<ScreenPoint>(data);
            pointerPressed(WindowFromPoint(point));
        }
        return CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint { public int X, Y; }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void WinEventCallback(IntPtr hook, uint eventId, IntPtr hwnd, int objectId, int childId, uint thread, uint time);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr MouseHookCallback(int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint minEvent, uint maxEvent, IntPtr module, WinEventCallback callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    private static extern IntPtr SetWindowsHookEx(int type, MouseHookCallback callback, IntPtr module, uint thread);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string moduleName);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(ScreenPoint point);
}
