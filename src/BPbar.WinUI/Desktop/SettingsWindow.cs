// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace BPbar.WinUI;

internal sealed class SettingsWindow : Window
{
    private const int WidthDip = 520;
    private readonly OverlappedPresenter presenter = OverlappedPresenter.Create();
    private readonly ScrollViewer surface;
    private readonly SettingsView view;
    private string theme;
    private bool closed;

    public SettingsWindow(Settings settings, Func<Settings, string> applySettings, bool startupEnabled, Func<bool, string> applyStartup)
    {
        Title = "BPbar · 设置";
        presenter.IsMaximizable = presenter.IsResizable = false;
        AppWindow.SetPresenter(presenter);
        view = new SettingsView(settings, applySettings, startupEnabled, applyStartup);
        surface = new ScrollViewer { Content = view, HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Content = surface;
        ApplyTheme(settings.Theme);
        view.ThemeChanged += ApplyTheme;
        view.ErrorSizeChanged += () =>
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                if (!closed && AppWindow.IsVisible) Fit(Screen.FromRectangle(WindowBounds()), false);
            });
        };
        view.CloseRequested += Close;
        AppWindow.Closing += (_, _) => view.FlushIntervalEdit();
        Closed += (_, _) =>
        {
            closed = true;
            view.FlushIntervalEdit();
        };
        surface.ActualThemeChanged += (_, _) => UpdateCaption();
    }

    public void ShowAtCenter()
    {
        Fit(Screen.FromPoint(Cursor.Position), true);
        Activate();
    }

    public void ShowExisting()
    {
        presenter.Restore();
        Activate();
    }

    public Point CenterPoint
    {
        get
        {
            Rectangle bounds = WindowBounds();
            return new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        }
    }

    public void UpdateCaption() => NativeWindow.SetCaptionTheme(this, Palette.For(theme).Dark);

    private void ApplyTheme(string value)
    {
        theme = value;
        surface.RequestedTheme = UiTheme.For(value);
        UpdateCaption();
    }

    private Rectangle WindowBounds()
    {
        PointInt32 point = AppWindow.Position;
        SizeInt32 size = AppWindow.Size;
        return new Rectangle(point.X, point.Y, size.Width, size.Height);
    }

    private void Fit(Screen screen, bool center)
    {
        Rectangle work = screen.WorkingArea;
        var middle = new Point(work.Left + work.Width / 2, work.Top + work.Height / 2);
        double scale = NativeWindow.ScaleAt(middle);
        Rectangle previous = WindowBounds();
        if (center) AppWindow.Move(new PointInt32(middle.X, middle.Y));
        int frameWidth = AppWindow.Size.Width - AppWindow.ClientSize.Width;
        int frameHeight = AppWindow.Size.Height - AppWindow.ClientSize.Height;
        int width = Math.Max(1, Math.Min(NativeWindow.Pixels(WidthDip, scale), work.Width) - frameWidth);
        view.Measure(new Windows.Foundation.Size(width / scale, Double.PositiveInfinity));
        int height = Math.Min(NativeWindow.Pixels(view.DesiredSize.Height, scale), Math.Max(1, work.Height - frameHeight));
        AppWindow.ResizeClient(new SizeInt32(width, height));
        SizeInt32 size = AppWindow.Size;
        int left = center ? middle.X - size.Width / 2 : previous.Left;
        int top = center ? middle.Y - size.Height / 2 : previous.Top;
        AppWindow.Move(new PointInt32(Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - size.Width)),
                                      Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - size.Height))));
    }
}
