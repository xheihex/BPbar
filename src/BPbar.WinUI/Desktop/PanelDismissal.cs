// SPDX-License-Identifier: MIT
using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using VirtualKey = Windows.System.VirtualKey;

namespace BPbar.WinUI;

internal enum PanelDisplayState { Hidden, Preparing, Visible }

internal sealed class PanelDismissal
{
    private readonly Window window;
    private readonly UIElement root;
    private readonly FlyoutBase menu;
    private readonly DispatcherQueue dispatcher;
    private readonly Action clearAnchor;
    private readonly IntPtr handle;
    private readonly IPanelInputMonitor monitor;
    private readonly PanelPresentation presentation;
    private IntPtr foregroundAtOpen, previewOwner;
    private int session;
    private bool showing, checkQueued, pressedOutside;

    public PanelDisplayState DisplayState { get; private set; }
    public event Action<PanelDisplayState> DisplayStateChanged;

    public PanelDismissal(Window window, UIElement root, FlyoutBase menu, IPanelInputMonitor monitor,
        PanelPresentation presentation, Action clearAnchor)
    {
        this.window = window;
        this.root = root;
        this.menu = menu;
        this.clearAnchor = clearAnchor;
        dispatcher = window.DispatcherQueue;
        handle = NativeWindow.Handle(window);
        this.monitor = monitor;
        this.presentation = presentation;

        root.PreviewKeyDown += OnKeyDown;
        menu.Closed += OnMenuClosed;
        window.Activated += OnWindowActivated;
        window.Closed += OnWindowClosed;
    }

    public void Show(Action position) => Show(position, IntPtr.Zero);

    public void PreviewWith(Window owner, Action position)
    {
        IntPtr ownerHandle = NativeWindow.Handle(owner);
        bool attached = true;
        owner.Activated += OnActivated;
        owner.Closed += OnOwnerClosed;
        window.Closed += OnPanelClosed;

        void OnActivated(object sender, WindowActivatedEventArgs args)
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated)
            {
                QueueCheck();
                return;
            }

            dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (attached && previewOwner != ownerHandle && monitor.IsOwnedBy(monitor.Foreground, ownerHandle))
                    Show(position, ownerHandle);
            });
        }

        void OnOwnerClosed(object sender, WindowEventArgs args)
        {
            Detach();
            if (previewOwner == ownerHandle) Hide();
        }

        void OnPanelClosed(object sender, WindowEventArgs args) => Detach();

        void Detach()
        {
            attached = false;
            owner.Activated -= OnActivated;
            owner.Closed -= OnOwnerClosed;
            window.Closed -= OnPanelClosed;
        }
    }

    private void Show(Action position, IntPtr owner)
    {
        StopSession();
        if (menu.IsOpen) menu.Hide();

        // Treat the existing foreground window as the starting point if activation is denied.
        foregroundAtOpen = monitor.Foreground;
        previewOwner = owner;
        showing = true;
        try
        {
            if (DisplayState == PanelDisplayState.Hidden) SetDisplayState(PanelDisplayState.Preparing);
            monitor.Start(QueueCheck, OnPointerPressed);
            int current = session;
            presentation.PrepareToShow(position, () => Reveal(current));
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
        presentation.Hide();
        SetDisplayState(PanelDisplayState.Hidden);
    }

    private void Reveal(int current)
    {
        if (!showing || current != session) return;
        if (pressedOutside || ForegroundMovedAway())
        {
            Hide();
            return;
        }

        try
        {
            if (presentation.Reveal(activateWindow: previewOwner == IntPtr.Zero))
            {
                if (presentation.IsVisible) SetDisplayState(PanelDisplayState.Visible);
                QueueCheck();
            }
            else Hide();
        }
        catch
        {
            Hide();
            throw;
        }
    }

    private void OnPointerPressed(IntPtr target)
    {
        if (!showing || (presentation.IsVisible && monitor.IsOwnedBy(target, handle)) ||
            (previewOwner != IntPtr.Zero && monitor.IsOwnedBy(target, previewOwner))) return;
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
        IntPtr foreground = monitor.Foreground;
        if (monitor.IsOwnedBy(foreground, handle))
        {
            foregroundAtOpen = previewOwner = IntPtr.Zero;
            return false;
        }

        if (previewOwner != IntPtr.Zero) return !monitor.IsOwnedBy(foreground, previewOwner);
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
        SetDisplayState(PanelDisplayState.Hidden);
        clearAnchor();
        root.PreviewKeyDown -= OnKeyDown;
        menu.Closed -= OnMenuClosed;
        window.Activated -= OnWindowActivated;
        window.Closed -= OnWindowClosed;
    }

    private void SetDisplayState(PanelDisplayState state)
    {
        if (DisplayState == state) return;
        DisplayState = state;
        DisplayStateChanged?.Invoke(state);
    }

    private void StopSession()
    {
        showing = checkQueued = pressedOutside = false;
        previewOwner = IntPtr.Zero;
        session++;
        monitor.Stop();
    }
}
