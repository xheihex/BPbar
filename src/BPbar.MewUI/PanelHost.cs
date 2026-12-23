// SPDX-License-Identifier: MIT
using System;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using BPbar.WinUI;

namespace BPbar.MewUI;

internal sealed class PanelHost : IDisposable
{
    private readonly BatteryView view;
    private readonly Window window;
    private readonly PanelInputMonitor input = new();
    private readonly Action render;
    private readonly Action<bool> reportVisibility;
    private DesktopNative.PixelPoint anchor;
    private nint baselineForeground;
    private Window previewOwner;
    private int session;
    private bool warming, outside, queued, disposed;
    internal bool Visible { get; private set; }
    internal bool Preparing { get; private set; }
    internal bool Preview => previewOwner != null;

    internal PanelHost(BatteryView view, ContextMenu menu, Action render, Action<bool> reportVisibility)
    {
        this.view = view;
        this.render = render;
        this.reportVisibility = reportVisibility;
        window = new Window
        {
            Title = "BPbar · 电量面板", Borderless = true, Topmost = true, ShowInTaskbar = false,
            ShowActivated = false, CanMaximize = false, CanMinimize = false,
            StartupLocation = WindowStartupLocation.Manual, WindowSize = WindowSize.Fixed(416, 180),
            Padding = Thickness.Zero, Content = view.Root, ContextMenu = menu
        };
        window.Loaded += () => DesktopNative.Conceal(window);
        window.FrameRendered += FrameReady;
        window.KeyDown += args =>
        {
            if (args.Handled || args.Key != Key.Escape) return;
            args.Handled = true;
            Hide();
        };
        window.Activated += () =>
        {
            // WM_ACTIVATE may be delivered when Windows kept the launching app in front.
            // Only change the baseline once this HWND really owns the foreground.
            if (!Visible || !input.IsOwnedBy(input.Foreground, window.Handle)) return;
            previewOwner = null;
            baselineForeground = window.Handle;
        };
        window.DpiChanged += (_, _) => QueuePosition();
        window.NativeMessage += args =>
        {
            const uint WM_DISPLAYCHANGE = 0x007E, WM_SETTINGCHANGE = 0x001A;
            const int SPI_SETWORKAREA = 0x002F;
            if (args is Win32NativeMessageEventArgs msg &&
                (msg.Msg == WM_DISPLAYCHANGE || (msg.Msg == WM_SETTINGCHANGE && msg.WParam == SPI_SETWORKAREA)))
                QueuePosition();
        };
        view.SizeChanged += Position;
    }

    private void QueuePosition()
    {
        Application.Current.Dispatcher.BeginInvoke(() => { if (!disposed && (Visible || Preparing)) Position(); });
    }

    private void Position()
    {
        if (window.Handle == 0 || disposed) return;
        DesktopNative.Position(window, anchor, view);
        if (Visible) DesktopNative.RoundCorners(window);
    }

    internal void Warm()
    {
        if (disposed || window.Handle != 0) return;
        anchor = DesktopNative.Cursor;
        warming = true;
        try
        {
            window.Show();
            Position();
            window.PerformLayout();
            window.Hide();
        }
        finally { warming = false; }
    }

    internal PanelHotkey BindHotkey()
    {
        Warm();
        var hotkey = new PanelHotkey(window.Handle);
        window.NativeMessage += args =>
        {
            const uint WM_HOTKEY = 0x0312;
            if (args is Win32NativeMessageEventArgs msg && msg.Msg == WM_HOTKEY && hotkey.Matches(msg.WParam, msg.LParam))
            {
                msg.Handled = true;
                ToggleFromHotkey();
            }
        };
        return hotkey;
    }

    internal void ToggleFromHotkey()
    {
        // Hide also invalidates a pending first frame, so a fast second press cancels the opening.
        if (Visible || Preparing) Hide();
        else Show(DesktopNative.TrayAnchor);
    }

    internal void Show(DesktopNative.PixelPoint point, Window owner = null)
    {
        if (disposed) return;
        anchor = point;
        previewOwner = owner;
        baselineForeground = input.Foreground;
        if (Visible)
        {
            Position();
            if (owner == null) window.Activate();
            return;
        }
        if (Preparing) input.Stop();
        session++;
        outside = queued = false;
        Preparing = true;
        input.Start(QueueCheck, target =>
        {
            if (input.IsOwnedBy(target, window.Handle) ||
                (previewOwner != null && input.IsOwnedBy(target, previewOwner.Handle))) return;
            outside = true;
            QueueCheck();
        });
        render();
        if (window.Handle != 0) DesktopNative.Conceal(window);
        window.Show();
        Position();
        window.PerformLayout();
        // Even when an earlier frame was rendered before repositioning, reveal only after
        // the new surface geometry and current view have been presented.
        pendingFrame = true;
        window.Invalidate();
    }

    private bool pendingFrame;
    private void FrameReady()
    {
        if (warming || !Preparing || !pendingFrame) return;
        pendingFrame = false;
        int expected = session;
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (disposed || !Preparing || expected != session) return;
            if (ShouldDismiss()) { Hide(); return; }
            DesktopNative.RoundCorners(window);
            DesktopNative.Cloak(window, false);
            Preparing = false;
            Visible = true;
            reportVisibility(true);
            if (previewOwner == null) window.Activate();
        });
    }

    private bool ShouldDismiss()
    {
        nint current = input.Foreground;
        if (outside) return true;
        if (input.IsOwnedBy(current, window.Handle)) return false;
        if (previewOwner != null)
            return previewOwner.WindowState == WindowState.Minimized || !input.IsOwnedBy(current, previewOwner.Handle);
        return current != 0 && current != baselineForeground;
    }

    private void QueueCheck()
    {
        if (queued || disposed) return;
        queued = true;
        int expected = session;
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            if (disposed || expected != session) return;
            queued = false;
            if ((Visible || Preparing) && ShouldDismiss()) Hide();
        });
    }

    internal void ReanchorPreview(Window owner)
    {
        if (owner != previewOwner || (!Visible && !Preparing)) return;
        anchor = DesktopNative.Center(owner);
        Position();
    }

    internal void Hide()
    {
        if (!Visible && !Preparing) return;
        session++;
        pendingFrame = queued = outside = Preparing = Visible = false;
        previewOwner = null;
        input.Stop();
        window.Hide();
        reportVisibility(false);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        view.SizeChanged -= Position;
        if (Application.IsRunning)
        {
            Hide();
            window.Close();
        }
        else input.Stop();
    }
}
