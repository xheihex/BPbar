// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using Screen = System.Windows.Forms.Screen;

namespace BPbar.WinUI;

internal sealed class BatteryWindow : Window
{
    private const int WidthDip = 416, TrayMarginDip = 12;
    private readonly TrayMenu contextMenu;
    private readonly BatteryView view;
    private readonly Grid surface;
    private readonly PanelDismissal dismissal;
    private Point? trayPoint;
    private (RectInt32 Bounds, int Radius)? placement;

    public BatteryWindow(BatteryView view, TrayMenu contextMenu, IPanelInputMonitor input = null)
    {
        this.contextMenu = contextMenu;
        this.view = view;
        Title = "BPbar";
        surface = new Grid { ContextFlyout = contextMenu.Flyout };
        surface.Children.Add(view);
        Content = surface;
        view.ContentHeightChanged += Fit;

        dismissal = new PanelDismissal(this, surface, contextMenu.Flyout, input ?? new PanelInputMonitor(), () => trayPoint = null);
        NativeWindow.ConfigureTransient(this, dismissal.Hide);
    }

    public bool CanRefresh { set => contextMenu.CanRefresh = value; }

    public void ShowAtTray(Point point) => dismissal.Show(() =>
    {
        trayPoint = point;
        placement = null;
        Fit();
    });

    public void Hide() => dismissal.Hide();

    public void Update(Snapshot snapshot, bool refreshing, Settings settings, Func<string, ReconnectStatus> reconnectStatus)
    {
        surface.RequestedTheme = UiTheme.For(settings.Theme);
        view.Update(snapshot, refreshing, settings, reconnectStatus);
        Fit();
    }

    public void ShowError(string message) => view.ShowError(message);

    private void Fit()
    {
        if (!trayPoint.HasValue) return;
        Point point = trayPoint.Value;
        Screen screen = Screen.FromPoint(point);
        Rectangle work = screen.WorkingArea;
        double scale = NativeWindow.ScaleAt(point);
        int margin = NativeWindow.Pixels(TrayMarginDip, scale);
        int width = Math.Min(NativeWindow.Pixels(WidthDip, scale), work.Width);
        int maxHeight = Math.Max(1, work.Height - 2 * margin);

        view.Measure(new Windows.Foundation.Size(width / scale, Double.PositiveInfinity));
        int height = Math.Clamp(NativeWindow.Pixels(view.DesiredSize.Height, scale), 1, maxHeight);
        Point location = TrayPlacement.Origin(screen.Bounds, work, width, height, margin);
        var bounds = new RectInt32(location.X, location.Y, width, height);
        var corner = (CornerRadius)Application.Current.Resources["CardRadius"];
        int radius = NativeWindow.Pixels(corner.TopLeft, scale);
        if (placement.HasValue && placement.Value.Equals((bounds, radius))) return;
        NativeWindow.PlacePanel(this, bounds, radius);
        placement = (bounds, radius);
    }
}
