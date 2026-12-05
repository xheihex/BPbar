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
    private readonly PanelPresentation presentation;
    private readonly PanelDismissal dismissal;
    private Point? trayPoint;
    private (RectInt32 Bounds, int Radius, PointInt32 Position, SizeInt32 Size)? placement;

    public BatteryWindow(BatteryView view, TrayMenu contextMenu, IPanelInputMonitor input = null)
    {
        this.contextMenu = contextMenu;
        this.view = view;
        Title = "BPbar";
        surface = new Grid { ContextFlyout = contextMenu.Flyout };
        surface.Children.Add(view);
        Content = surface;
        view.ContentHeightChanged += Fit;

        NativeWindow.ConfigureTransient(this, Hide);
        presentation = new PanelPresentation(this, surface);
        dismissal = new PanelDismissal(this, surface, contextMenu.Flyout, input ?? new PanelInputMonitor(),
            presentation, () => trayPoint = null);
    }

    public bool CanRefresh { set => contextMenu.CanRefresh = value; }

    public PanelDisplayState DisplayState => dismissal.DisplayState;

    public event Action<PanelDisplayState> DisplayStateChanged
    {
        add => dismissal.DisplayStateChanged += value;
        remove => dismissal.DisplayStateChanged -= value;
    }

    public void WarmUp(Point point) => presentation.WarmUp(() => FitAt(point));

    public void ShowAtTray(Point point) => dismissal.Show(() => PositionAt(point));

    public void PreviewWith(SettingsWindow window) => dismissal.PreviewWith(window, () => PositionAt(window.CenterPoint));

    public void Hide() => dismissal.Hide();

    public void Update(Snapshot snapshot, bool refreshing, Settings settings, Func<string, ReconnectStatus> reconnectStatus)
    {
        surface.RequestedTheme = UiTheme.For(settings.Theme);
        view.Update(snapshot, refreshing, settings, reconnectStatus);
        Fit();
    }

    public void ShowError(string message) => view.ShowError(message);

    private void PositionAt(Point point)
    {
        trayPoint = point;
        Fit();
    }

    private void Fit()
    {
        if (trayPoint is { } point) FitAt(point);
    }

    private void FitAt(Point point)
    {
        Screen screen = Screen.FromPoint(point);
        Rectangle work = screen.WorkingArea;
        double scale = NativeWindow.ScaleAt(point);
        int margin = NativeWindow.Pixels(TrayMarginDip, scale);
        int width = Math.Min(NativeWindow.Pixels(WidthDip, scale), work.Width);
        int maxHeight = TrayPlacement.MaxPanelHeight(screen.Bounds.Height, work.Height - 2 * margin);

        view.Measure(new Windows.Foundation.Size(width / scale, Double.PositiveInfinity));
        int height = Math.Clamp(NativeWindow.Pixels(view.DesiredSize.Height, scale), 1, maxHeight);
        Point location = TrayPlacement.Origin(screen.Bounds, work, width, height, margin);
        var bounds = new RectInt32(location.X, location.Y, width, height);
        var corner = (CornerRadius)Application.Current.Resources["CardRadius"];
        int radius = NativeWindow.Pixels(corner.TopLeft, scale);
        if (placement is { } previous && previous.Bounds.Equals(bounds) && previous.Radius == radius &&
            previous.Position.Equals(AppWindow.Position) && previous.Size.Equals(AppWindow.Size)) return;
        NativeWindow.PlacePanel(this, bounds, radius);
        placement = (bounds, radius, AppWindow.Position, AppWindow.Size);
    }
}
