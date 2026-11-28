// SPDX-License-Identifier: MIT
using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using VirtualKey = Windows.System.VirtualKey;

namespace BPbar.WinUI;

internal sealed class PanelDismissal
{
    private readonly Window window;
    private readonly UIElement root;
    private readonly FlyoutBase menu;
    private readonly DispatcherQueue dispatcher;
    private readonly Action clearAnchor;
    private readonly IntPtr handle;
    private readonly PanelInputMonitor monitor;
    private IntPtr foregroundAtOpen;
    private int session;
    private bool showing, checkQueued, pressedOutside;

    public PanelDismissal(Window window, UIElement root, FlyoutBase menu, Action clearAnchor)
    {
        this.window = window;
        this.root = root;
        this.menu = menu;
        this.clearAnchor = clearAnchor;
        dispatcher = window.DispatcherQueue;
        handle = NativeWindow.Handle(window);
        monitor = new PanelInputMonitor(OnForegroundChanged, OnPointerPressed);

        root.PreviewKeyDown += OnKeyDown;
        menu.Closed += OnMenuClosed;
        window.Activated += OnWindowActivated;
        window.Closed += OnWindowClosed;
    }

    public void Show(Action position)
    {
        StopSession();
        if (menu.IsOpen) menu.Hide();

        // Treat the existing foreground window as the starting point if activation is denied.
        foregroundAtOpen = PanelInputMonitor.Foreground;
        showing = true;
        try
        {
            position();
            monitor.Start();
            NativeWindow.Activate(window);
            OnForegroundChanged(PanelInputMonitor.Foreground);
        }
        catch
        {
            Hide();
            throw;
        }
    }

    public void Hide()
    {
        StopSession();
        clearAnchor();
        if (menu.IsOpen) menu.Hide();
        if (window.AppWindow.IsVisible) window.AppWindow.Hide();
    }

    private void OnForegroundChanged(IntPtr foreground)
    {
        if (!showing) return;
        if (PanelInputMonitor.IsOwnedBy(foreground, handle)) foregroundAtOpen = IntPtr.Zero;
        QueueCheck();
    }

    private void OnPointerPressed(IntPtr target)
    {
        if (!showing || PanelInputMonitor.IsOwnedBy(target, handle)) return;
        pressedOutside = true;
        QueueCheck();
    }

    private void QueueCheck()
    {
        if (!showing || checkQueued) return;
        int current = session;
        checkQueued = dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            // Sample after activation and popup focus restoration. An outside press is independent
            // of activation, even if the current foreground window did not change.
            if (!showing || current != session) return;
            checkQueued = false;
            if (pressedOutside || ForegroundMovedAway()) Hide();
        });
    }

    private bool ForegroundMovedAway()
    {
        IntPtr foreground = PanelInputMonitor.Foreground;
        if (PanelInputMonitor.IsOwnedBy(foreground, handle))
        {
            foregroundAtOpen = IntPtr.Zero;
            return false;
        }

        return foreground != IntPtr.Zero && foreground != foregroundAtOpen;
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs args) => QueueCheck();
    private void OnMenuClosed(object sender, object args) => QueueCheck();

    private void OnKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (!showing || args.Key != VirtualKey.Escape) return;
        args.Handled = true;
        if (menu.IsOpen) menu.Hide();
        else Hide();
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        StopSession();
        clearAnchor();
        root.PreviewKeyDown -= OnKeyDown;
        menu.Closed -= OnMenuClosed;
        window.Activated -= OnWindowActivated;
        window.Closed -= OnWindowClosed;
    }

    private void StopSession()
    {
        showing = checkQueued = pressedOutside = false;
        session++;
        monitor.Stop();
    }
}
