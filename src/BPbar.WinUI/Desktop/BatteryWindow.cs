// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using Screen = System.Windows.Forms.Screen;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;

namespace BPbar.WinUI;

internal sealed class BatteryWindow : Window
{
    private const int WidthDip = 416, TrayMarginDip = 12;
    private readonly TrayMenu contextMenu;
    private Point? trayPoint;
    private (RectInt32 Bounds, int Radius)? placement;
    private SettingsWindow settingsWindow;
    private bool showingSettingsPreview;

    public BatteryWindow(BatteryView view, TrayMenu contextMenu)
    {
        this.contextMenu = contextMenu;
        View = view;
        Title = "BPbar";
        NativeWindow.ConfigureTransient(this, Hide);
        Content = View;
        View.ContextFlyout = contextMenu.Flyout;
        View.ContentHeightChanged += Fit;
        View.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape) return;
            e.Handled = true;
            if (contextMenu.Flyout.IsOpen) contextMenu.Flyout.Hide();
            else Hide();
        };

        Activated += (_, args) =>
        {
            if (args.WindowActivationState == WindowActivationState.Deactivated) QueueVisibilityCheck();
        };
        contextMenu.Flyout.Closed += (_, _) => QueueVisibilityCheck();
    }

    public BatteryView View { get; }
    public bool CanRefresh { set => contextMenu.CanRefresh = value; }

    public void ShowAtTray(Point point)
    {
        showingSettingsPreview = false;
        PlaceAtTray(point);
        NativeWindow.Activate(this);
    }

    public void PreviewWith(SettingsWindow window)
    {
        settingsWindow = window;
        window.Activated += (_, _) => QueueVisibilityCheck();
        window.Closed += (_, _) =>
        {
            settingsWindow = null;
            if (showingSettingsPreview) Hide();
        };
    }

    public void Hide()
    {
        showingSettingsPreview = false;
        trayPoint = null;
        if (contextMenu.Flyout.IsOpen) contextMenu.Flyout.Hide();
        if (AppWindow.IsVisible) AppWindow.Hide();
    }

    private void PlaceAtTray(Point point)
    {
        if (contextMenu.Flyout.IsOpen) contextMenu.Flyout.Hide();
        trayPoint = point;
        placement = null;
        Fit();
    }

    public void Fit()
    {
        if (!trayPoint.HasValue) return;
        Point point = trayPoint.Value;
        Screen screen = Screen.FromPoint(point);
        Rectangle work = screen.WorkingArea;
        double scale = NativeWindow.ScaleAt(point);
        int margin = NativeWindow.Pixels(TrayMarginDip, scale);
        int width = Math.Min(NativeWindow.Pixels(WidthDip, scale), work.Width);
        int maxHeight = Math.Max(1, work.Height - 2 * margin);

        View.Measure(new Windows.Foundation.Size(width / scale, Double.PositiveInfinity));
        int height = Math.Clamp(NativeWindow.Pixels(View.DesiredSize.Height, scale), 1, maxHeight);
        Point location = TrayPlacement.Origin(screen.Bounds, work, width, height, margin);
        var bounds = new RectInt32(location.X, location.Y, width, height);
        var corner = (CornerRadius)Application.Current.Resources["CardRadius"];
        int radius = NativeWindow.Pixels(corner.TopLeft, scale);
        if (placement.HasValue && placement.Value.Equals((bounds, radius))) return;
        NativeWindow.PlacePanel(this, bounds, radius);
        placement = (bounds, radius);
    }

    private void QueueVisibilityCheck() => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, UpdateVisibility);

    private void UpdateVisibility()
    {
        // Both windows can report activation changes during the same focus transfer.
        IntPtr foreground = NativeWindow.Foreground;
        if (settingsWindow != null && NativeWindow.IsWindowOrOwned(settingsWindow, foreground))
        {
            if (showingSettingsPreview && AppWindow.IsVisible) return;
            showingSettingsPreview = true;
            PlaceAtTray(settingsWindow.CenterPoint);
            if (!AppWindow.IsVisible) AppWindow.Show(activateWindow: false);
            return;
        }

        if (!trayPoint.HasValue || contextMenu.Flyout.IsOpen ||
            (foreground == IntPtr.Zero && !showingSettingsPreview)) return;

        showingSettingsPreview = false;
        if (!NativeWindow.IsWindowOrOwned(this, foreground)) Hide();
    }
}
