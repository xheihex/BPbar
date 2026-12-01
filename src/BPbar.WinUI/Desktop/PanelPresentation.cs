// SPDX-License-Identifier: MIT
using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace BPbar.WinUI;

internal sealed class PanelPresentation
{
    private readonly Window window;
    private readonly FrameworkElement root;
    private readonly DispatcherQueue dispatcher;
    private DispatcherQueueTimer frameTimeout;
    private Action frameReady;
    private int request;
    private bool cloaked, hasRendered;

    public PanelPresentation(Window window, FrameworkElement root)
    {
        this.window = window;
        this.root = root;
        dispatcher = window.DispatcherQueue;
        NativeWindow.DisableTransitions(window);
        window.Closed += OnClosed;
    }

    public bool IsVisible => window.AppWindow.IsVisible && !cloaked;

    public void WarmUp(Action position)
    {
        if (hasRendered || window.AppWindow.IsVisible) return;
        position();
        ComposeWhileCloaked(Hide);
    }

    public void PrepareToShow(Action position, Action ready)
    {
        CancelWait();
        position();
        if (IsVisible || !ComposeWhileCloaked(ready)) ready();
    }

    public bool Reveal(bool activateWindow = true)
    {
        RemoveCloak();
        if (cloaked) return false;
        if (activateWindow) NativeWindow.Activate(window);
        else if (!window.AppWindow.IsVisible) window.AppWindow.Show(activateWindow: false);
        return true;
    }

    public void Hide()
    {
        CancelWait();
        if (window.AppWindow.IsVisible) window.AppWindow.Hide();
        RemoveCloak();
    }

    private bool ComposeWhileCloaked(Action ready)
    {
        if (!cloaked && !NativeWindow.TrySetCloaked(window, true)) return false;
        cloaked = true;
        try
        {
            frameReady = ready;
            CompositionTarget.Rendered += OnRendered;
            frameTimeout = dispatcher.CreateTimer();
            frameTimeout.IsRepeating = false;
            // Some compositor states can suppress the frame notification.
            frameTimeout.Interval = TimeSpan.FromMilliseconds(250);
            frameTimeout.Tick += OnFrameTimeout;
            frameTimeout.Start();
            if (!window.AppWindow.IsVisible) window.AppWindow.Show(activateWindow: false);
        }
        catch
        {
            Hide();
            throw;
        }
        return true;
    }

    private void OnRendered(object sender, RenderedEventArgs args)
    {
        if (!root.IsLoaded || root.XamlRoot is not { } xamlRoot || !window.AppWindow.IsVisible) return;
        var client = window.AppWindow.ClientSize;
        double scale = xamlRoot.RasterizationScale;
        if (client.Width <= 0 || client.Height <= 0 ||
            Math.Abs(root.ActualWidth * scale - client.Width) > 1 ||
            Math.Abs(root.ActualHeight * scale - client.Height) > 1) return;

        int current = request;
        hasRendered = true;
        CompositionTarget.Rendered -= OnRendered;
        // Leave the rendering callback before changing the window's desktop visibility.
        dispatcher.TryEnqueue(() => FinishWait(current));
    }

    private void OnFrameTimeout(DispatcherQueueTimer timer, object args)
    {
        if (timer == frameTimeout) FinishWait(request);
    }

    private void FinishWait(int current)
    {
        if (current != request || frameReady == null) return;
        Action ready = frameReady;
        CancelWait();
        ready();
    }

    private void CancelWait()
    {
        request++;
        if (frameReady == null) return;
        frameReady = null;
        if (frameTimeout != null)
        {
            frameTimeout.Stop();
            frameTimeout.Tick -= OnFrameTimeout;
            frameTimeout = null;
        }
        CompositionTarget.Rendered -= OnRendered;
    }

    private void RemoveCloak()
    {
        if (!cloaked) return;
        if (NativeWindow.TrySetCloaked(window, false)) cloaked = false;
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        window.Closed -= OnClosed;
        CancelWait();
    }
}
