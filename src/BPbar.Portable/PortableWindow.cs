// SPDX-License-Identifier: MIT
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BPbar.WinUI;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal sealed partial class PortableWindow : IDisposable
{
    private const string WindowClassName = "BPbar.Portable.Window";
    private const string PanelTitle = "BPbar", SettingsTitle = "BPbar · 设置";
    private const uint DispatchActions = App + 1;
    private const nuint PreviewTimer = 1, IntervalTimer = 2;

    private readonly Action refresh, openFolder, exit;
    private readonly Action<DeviceGroup> reconnect, remove;
    private readonly Func<Settings, string> applySettings;
    private readonly Func<bool> startupEnabled;
    private readonly Func<bool, string> applyStartup;
    private readonly ConcurrentQueue<Action> pending = new();
    private readonly WindowProcedure windowProcedure;
    private readonly nint instance;
    private readonly nint host, panel;
    private readonly NativeTray tray;
    private readonly IPanelInputMonitor transientInput;
    private readonly uint taskbarCreated;

    private nint settingsWindow, openingForeground;
    private bool preview, menuOpen, leftDown, rightDown, settingsSync, settingsInitiallyPlaced;
    private bool settingsWasActive, trackingInput, inputCheckQueued, outsidePanelPress, outsideMenuPress;
    private bool panelVisible, panelKeyboardFocus;
    private volatile bool closing;
    private bool disposed;
    private Exception windowError;
    private Point panelAnchor;
    private Settings settings = new();
    private IReadOnlyList<DeviceGroup> groups = Array.Empty<DeviceGroup>();
    private IReadOnlyList<DeviceGroup> cachedGroups = Array.Empty<DeviceGroup>();
    private Func<string, bool, ReconnectStatus> reconnectStatus = (_, _) => ReconnectStatus.Idle;
    private string panelStatus = "等待首次读取", panelError = "", settingsError = "";
    private bool canRefresh = true;
    private Palette palette = Palette.For("System");
    private SurfaceColors colors;

    internal PortableWindow(Action refresh, Action<DeviceGroup> reconnect, Action<DeviceGroup> remove,
        Func<Settings, string> applySettings, Func<bool> startupEnabled, Func<bool, string> applyStartup,
        Action openFolder, Action exit, IPanelInputMonitor inputMonitor = null)
    {
        this.refresh = refresh;
        this.reconnect = reconnect;
        this.remove = remove;
        this.applySettings = applySettings;
        this.startupEnabled = startupEnabled;
        this.applyStartup = applyStartup;
        this.openFolder = openFolder;
        this.exit = exit;
        transientInput = inputMonitor ?? new PanelInputMonitor();

        windowProcedure = ProcessMessage;
        instance = RegisterClass(WindowClassName, windowProcedure);
        try
        {
            host = MakeWindow(ToolWindow, WindowClassName, "BPbar Desktop Host", Popup, 0, 0, instance);
            panel = MakeWindow(ToolWindow | ControlParent, WindowClassName, PanelTitle, Popup | 0x02000000, host, 0, instance);
            ConfigurePanelPresentation();
            tray = new NativeTray(host);
            taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            MakePanelControls();
            RefreshTheme();
            QueuePanelWarmUp();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal event Action<bool> PanelVisibilityChanged;
    internal bool IsPanelVisible => panelVisible;

    internal void Run()
    {
        while (!closing)
        {
            int result = GetMessage(out Message message, 0, 0, 0);
            if (result < 0) throw LastError("无法读取 BPbar 窗口消息");
            if (result == 0) break;
            if (HandleKeyboard(ref message) || RouteDialogMessage(ref message)) continue;
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
        if (windowError != null) throw new InvalidOperationException("BPbar 界面遇到错误", windowError);
    }

    internal void Post(Action action)
    {
        if (closing) return;
        pending.Enqueue(action);
        PostMessage(host, DispatchActions, 0, 0);
    }

    internal void Update(Settings settings, IReadOnlyList<DeviceGroup> groups, IReadOnlyList<DeviceGroup> cachedGroups,
        string status, bool canRefresh, Func<string, bool, ReconnectStatus> reconnectStatus)
    {
        string oldTheme = this.settings.Theme;
        this.settings = settings;
        this.groups = groups;
        this.cachedGroups = cachedGroups;
        this.canRefresh = canRefresh;
        UpdateMenuRefresh();
        this.reconnectStatus = reconnectStatus;
        panelStatus = status;
        if (oldTheme != settings.Theme) RefreshTheme();
        RenderTray();
        if (PanelSessionActive) LayoutPanel();
    }

    internal void ShowError(string message)
    {
        panelError = message ?? "";
        if (PanelSessionActive) LayoutPanel();
    }

    internal void ShowPanel()
    {
        GetCursorPos(out Point cursor);
        ShowPanelAt(cursor, asPreview: false);
    }

    internal void ShowSettings()
    {
        if (settingsWindow == 0) MakeSettingsWindow();
        if (!IsWindowVisible(settingsWindow))
        {
            LoadSettingsControls();
            if (!settingsInitiallyPlaced) PlaceSettingsAtCursor();
        }
        settingsWasActive = false;
        ShowAppWindow(settingsWindow, IsIconic(settingsWindow) ? Restore : ShowNormal);
        SetForegroundWindow(settingsWindow);
        QueueInputCheck();
    }

    private static void ShowAppWindow(nint window, int command)
    {
        ShowWindow(window, command);
        // The first call can take the launching process's initial show state.
        if (!IsWindowVisible(window)) ShowWindow(window, command);
    }

    internal void Close()
    {
        closing = true;
        HideMenu(restoreOwner: false);
        HidePanel();
        PostQuitMessage(0);
    }

    private void RefreshTheme()
    {
        palette = Palette.For(settings.Theme);
        colors = new SurfaceColors(palette.Dark);
        MarkPanelFrameDirty();
        if (settingsWindow != 0) ApplySettingsTheme();
        InvalidateRect(panel, 0, false);
        if (menuOpen)
        {
            InvalidateRect(menuWindow, 0, false);
            foreach (nint control in menuControls) InvalidateRect(control, 0, false);
        }
    }

    private void RenderTray() => tray?.Render(groups, cachedGroups, settings, palette, panelStatus == "等待首次读取");

    private bool RouteDialogMessage(ref Message message)
    {
        if (settingsWindow != 0 && IsWindowVisible(settingsWindow) &&
            (message.Window == settingsWindow || IsChild(settingsWindow, message.Window)))
            return IsDialogMessage(settingsWindow, ref message);
        return panelVisible && (message.Window == panel || IsChild(panel, message.Window)) && IsDialogMessage(panel, ref message);
    }

    private bool HandleKeyboard(ref Message message)
    {
        UpdateTransientFocusCues(in message);
        if (HandleMenuKey(message) || HandleSettingsKey(ref message)) return true;
        if (message.Id != KeyDown) return false;
        if (message.WParam == Escape && PanelSessionActive && OwnsForeground(panel, message.Window))
        {
            HidePanel();
            return true;
        }
        return false;
    }

    private nint ProcessMessage(nint window, uint message, nuint wParam, nint lParam)
    {
        try
        {
            if (window == host && host != 0 && taskbarCreated != 0 && message == taskbarCreated)
            {
                tray.Reset();
                RenderTray();
                return 0;
            }
            switch (message)
            {
                case DispatchActions when window == host:
                    while (!closing && pending.TryDequeue(out Action action)) action();
                    return 0;
                case PanelPrepareFrame when window == host:
                    PreparePanelFrame((int)wParam);
                    return 0;
                case PanelRevealFrame when window == host:
                    RevealPanelFrame((int)wParam);
                    return 0;
                case NativeTray.Callback when window == host && tray != null:
                    OnTrayEvent(tray.Notification(wParam, lParam));
                    return 0;
                case Win32.Timer when window == host && wParam == PreviewTimer:
                    PollTransientInput();
                    return 0;
                case Win32.Timer when window == host && wParam == PanelWarmUpTimer:
                    WarmUpPanel();
                    return 0;
                case Win32.Timer when window == host && wParam == PanelRevealTimer:
                    RevealPanelOnTimer();
                    return 0;
                case Win32.Timer when window == settingsWindow && wParam == IntervalTimer:
                    CommitIntervalAfterTyping();
                    return 0;
                case Activate when window == settingsWindow || window == panel || window == menuWindow:
                    if (window == settingsWindow && Low((nint)wParam) == 0) CloseSettingsChoice();
                    QueueInputCheck();
                    break;
                case WindowPositionChanged when window == settingsWindow:
                    ReanchorSettingsPreview();
                    QueueInputCheck();
                    break;
                case ContextMenu when window == panel:
                    Point cursor = UnpackPoint(lParam);
                    if (cursor.X == -1 && cursor.Y == -1) GetCursorPos(out cursor);
                    ShowMenu(panel, cursor);
                    return 0;
                case Command when window == panel:
                    OnPanelCommand(Low((nint)wParam));
                    return 0;
                case Command when window == menuWindow:
                    if (High((nint)wParam) == 0) RunMenuCommand(Low((nint)wParam) - FirstMenuControl);
                    return 0;
                case Command when window == settingsWindow:
                    OnSettingsCommand(Low((nint)wParam), High((nint)wParam));
                    return 0;
                case 0x020A when window == panel:
                    ScrollPanelWheel((short)High((nint)wParam));
                    return 0;
                case 0x0115 when window == panel:
                    ScrollPanelBar(Low((nint)wParam), High((nint)wParam));
                    return 0;
                case 0x020A when window == settingsWindow:
                    ScrollSettingsWheel((short)High((nint)wParam));
                    return 0;
                case 0x0115 when window == settingsWindow:
                    ScrollSettingsBar(Low((nint)wParam), High((nint)wParam));
                    return 0;
                case Win32.Close when window == menuWindow:
                    HideMenu();
                    return 0;
                case Win32.Close when window == panel:
                    if (menuOwner == panel) HideMenu(restoreOwner: false);
                    HidePanel();
                    return 0;
                case Win32.Close when window == settingsWindow:
                    CloseSettingsChoice();
                    CommitInterval();
                    settingsWasActive = false;
                    ShowWindow(settingsWindow, Hide);
                    if (preview) HidePanel();
                    return 0;
                case Win32.Close when window == host:
                    exit();
                    return 0;
                case Paint when window == panel:
                    NativeDrawing.BufferedPaint(window, PaintPanel);
                    return 0;
                case Paint when window == settingsWindow:
                    NativeDrawing.BufferedPaint(window, PaintSettings);
                    return 0;
                case Paint when window == menuWindow:
                    NativeDrawing.BufferedPaint(window, PaintMenu);
                    return 0;
                case EraseBackground when window == panel || window == settingsWindow || window == menuWindow:
                    return 1;
                case DrawItem when window == panel || window == settingsWindow || window == menuWindow:
                    DrawItemInfo item = Marshal.PtrToStructure<DrawItemInfo>(lParam);
                    if (window == settingsWindow) PaintSettingsControl(item);
                    else if (window == menuWindow) PaintMenuControl(item);
                    else if (item.ControlType == 4) PaintPanelButton(item); // ODT_BUTTON
                    return 1;
                case ControlColorEdit or ControlColorStatic when window == settingsWindow && lParam == intervalInput:
                    return PaintIntervalEditor((nint)wParam);
                case 0x0201 when window == settingsWindow && FocusSettingsEditor(UnpackPoint(lParam)):
                    return 0;
                case DpiChanged when window == settingsWindow:
                    ResizeSettings(Marshal.PtrToStructure<Rect>(lParam));
                    return 0;
                case DpiChanged when window == panel || (window == menuWindow && menuOpen):
                    QueueDisplayLayout();
                    return 0;
                case DisplayChanged when window == host:
                    QueueDisplayLayout();
                    break;
                case ThemeChanged or SettingChange or 0x0015 when window == host: // WM_SYSCOLORCHANGE
                    RefreshTheme();
                    if (message == SettingChange && wParam == SetWorkArea) QueueDisplayLayout();
                    else if (PanelSessionActive) LayoutPanel();
                    RenderTray();
                    break;
            }
            return DefWindowProc(window, message, wParam, lParam);
        }
        catch (Exception error)
        {
            windowError = error;
            Close();
            return 0;
        }
    }

    private void OnTrayEvent(NativeTray.TrayNotification notification)
    {
        switch (notification.Message)
        {
            case 0x0202 or 0x0400 or 0x0401:
                HideMenu(restoreOwner: false);
                ShowPanelAt(notification.Anchor, asPreview: false);
                break;
            case ContextMenu or 0x0205:
                HidePanel();
                ShowMenu(host, notification.Anchor, notification.IconId);
                break;
        }
    }

    private nint MakeControl(nint parent, int id, string type, string label, uint style, uint extended = 0) =>
        MakeWindow(extended, type, label, style | MenuOrChild | Visible, parent, id, instance);

    private static (MonitorInfo Info, int Dpi) MonitorAt(Point point)
    {
        nint monitor = MonitorFromPoint(point, 2);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) throw LastError("无法读取显示器工作区");
        return (info, GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? (int)dpi : 96);
    }

    private static int Px(int dip, int dpi) => (dip * dpi + 48) / 96;

    private static unsafe string ControlText(nint control)
    {
        char* text = stackalloc char[512];
        return new string(text, 0, GetWindowText(control, text, 512));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        closing = true;
        HideMenu(restoreOwner: false);
        HidePanel();
        if (trackingInput) transientInput.Stop();
        tray?.Dispose();
        if (host != 0) KillTimer(host, PreviewTimer);
        DisposeMenu();
        DisposeSettingsFonts();
        if (settingsWindow != 0) DestroyWindow(settingsWindow);
        if (panel != 0) DestroyWindow(panel);
        if (host != 0) DestroyWindow(host);
        DisposePanelFonts();
        UnregisterClass(WindowClassName, instance);
        GC.KeepAlive(windowProcedure);
    }
}
