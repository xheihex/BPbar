// SPDX-License-Identifier: MIT
using System.Drawing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Graphics;

namespace BPbar.WinUI;

internal sealed class TrayMenuWindow : Window
{
    private readonly TrayMenu menu;
    private bool openRequested;

    public TrayMenuWindow(TrayMenu menu)
    {
        this.menu = menu;
        Title = "BPbar";
        NativeWindow.ConfigureTransient(this, Hide);
        // A tray callback has no XAML target. The clipped window only supplies the XAML root.
        NativeWindow.ClipMenuAnchor(this);
        Content = menu;
        menu.Loaded += (_, _) => ShowFlyout();
        menu.Flyout.Closed += (_, _) =>
        {
            if (!openRequested && !menu.Flyout.IsOpen && AppWindow.IsVisible) AppWindow.Hide();
        };
    }

    public bool CanRefresh { set => menu.CanRefresh = value; }

    public void ShowAt(Point cursor, string theme)
    {
        if (openRequested || menu.Flyout.IsOpen) return;
        openRequested = true;
        menu.RequestedTheme = UiTheme.For(theme);
        AppWindow.MoveAndResize(new RectInt32(cursor.X, cursor.Y, 1, 1));
        NativeWindow.Activate(this);
        if (menu.IsLoaded) ShowFlyout();
    }

    public void Hide()
    {
        openRequested = false;
        if (menu.Flyout.IsOpen) menu.Flyout.Hide();
        if (AppWindow.IsVisible) AppWindow.Hide();
    }

    private void ShowFlyout()
    {
        if (!openRequested) return;
        openRequested = false;
        menu.Flyout.ShowAt(menu, new FlyoutShowOptions
        {
            Position = new Windows.Foundation.Point(0, 0),
            ShowMode = FlyoutShowMode.Standard
        });
    }
}
