// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Headless;
using BPbar;
using BPbar.MewUI;
using Rectangle = System.Drawing.Rectangle;
using static MewUiViewTests;

internal static class MewUiPanelSizeTests
{
    internal static void Run(HeadlessSession session, Action<bool, string> check)
    {
        var display = new Rectangle(-1920, -20, 1920, 1081);
        var work = new Rectangle(-1920, -20, 1920, 1033);
        var devices = Enumerable.Range(1, 12).Select(i => Group($"设备 {i}", i.ToString("X12"), 70)).ToArray();
        var view = session.Run(() => new BatteryView(() => { }, () => { }, _ => { }, _ => { }, (_, _) => { }));
        var window = session.Run(() =>
        {
            var result = new Window { Borderless = true, Padding = Thickness.Zero, Content = view.Root };
            result.Show();
            return result;
        });
        double scale = session.Run(() => window.DpiScale);
        Rectangle Bounds() => DesktopNative.PanelBounds(display, work, scale, view.PreferredHeightPixels(scale));
        void Resize()
        {
            var bounds = Bounds();
            window.WindowSize = WindowSize.Fixed(bounds.Width / scale, bounds.Height / scale);
        }
        void Update(DeviceGroup[] groups, bool animate = false)
        {
            session.Run(() => view.Update(groups, null, false, "Light", _ => ReconnectStatus.Idle, animate, _ => default));
            session.RunJobs();
        }
        void Assert(bool condition, string scenario) => check(condition, $"panel at {scale:P0}: {scenario}");

        session.Run(() => { view.SizeChanged += Resize; Resize(); });
        session.RunJobs();
        var scroll = session.Run(() => Find<ScrollViewer>(view.Root).Single());
        var vertical = session.Run(() => Find<ScrollBar>(scroll).Single(b => b.Orientation == Orientation.Vertical));
        var horizontal = session.Run(() => Find<ScrollBar>(scroll).Single(b => b.Orientation == Orientation.Horizontal));
        var refresh = session.Run(() => Find<Button>(view.Root).Single(b => b.Content is TextBlock t && t.Text == "立即刷新"));
        bool Fits() => session.Run(() => !vertical.IsVisible && !horizontal.IsVisible &&
            scroll.VerticalOffset == 0 && Math.Abs(scroll.ViewportHeight - scroll.ExtentHeight) * scale <= 1.01);
        Assert(Fits(), "empty state fits its viewport with no scrollbar");

        Update(devices[..3]);
        var compact = session.Run(Bounds);
        int cardHeight = LayoutRounding.RoundToPixelInt(97, scale);
        double expectedBodyPixels = cardHeight * 3 + 24 * scale;
        Assert(Fits() && Math.Abs(session.Run(() => scroll.ExtentHeight) * scale - expectedBodyPixels) <= 1,
            "three single cards fit after each card is rounded to device pixels");
        Assert(session.Run(() => Math.Abs(scroll.ViewportWidth - (view.Root.Bounds.Width - 40)) * scale <= 1),
            "a short list uses the full card width without reserving a scrollbar gutter");

        int OverflowPixels() => session.Run(() => LayoutRounding.RoundToPixelInt(scroll.ExtentHeight, scale)
            - LayoutRounding.RoundToPixelInt(scroll.ViewportHeight, scale));
        void LimitClientHeight(int pixels)
        {
            session.Run(() => window.WindowSize = WindowSize.Fixed(compact.Width / scale, pixels / scale));
            session.RunJobs();
        }
        Assert(OverflowPixels() == 0 && Fits(), "an exact fit hides the scrollbar");
        LimitClientHeight(compact.Height - 1);
        Assert(OverflowPixels() == 1 && session.Run(() => vertical.IsVisible && !horizontal.IsVisible),
            "one physical pixel of overflow shows only the vertical scrollbar");
        LimitClientHeight(compact.Height);
        Assert(OverflowPixels() == 0 && Fits(), "restoring that one pixel hides the scrollbar");

        Update(devices);
        var capped = session.Run(Bounds);
        Assert(capped.Height == 720 && work.Contains(capped) && capped.Bottom == compact.Bottom && capped.Right == compact.Right &&
            session.Run(() => Math.Abs(window.ClientSize.Height * scale - capped.Height) < 0.01),
            "overflow caps at floor(1081 × 2/3) physical pixels and keeps the tray-side corner");
        Assert(session.Run(() => vertical.IsVisible && !horizontal.IsVisible && scroll.ExtentHeight > scroll.ViewportHeight),
            "only the vertical card scrollbar appears for twelve cards");
        var footer = session.Run(() => refresh.Bounds);
        session.Run(() => scroll.ScrollBy(1000));
        session.RunJobs();
        Assert(session.Run(() => scroll.VerticalOffset > 0 && refresh.Bounds.Equals(footer) &&
            Math.Abs(scroll.ExtentHeight - scroll.ViewportHeight - scroll.VerticalOffset) * scale <= 1),
            "scrolling reaches the last card while the footer stays fixed");

        Update(devices[..1], animate: true);
        session.AdvanceTime(TimeSpan.FromMilliseconds(70));
        Assert(session.Run(Bounds) == capped, "outgoing cards retain their space during the fade");
        session.AdvanceTime(TimeSpan.FromMilliseconds(240));
        var single = session.Run(Bounds);
        Assert(Fits() && single.Height < compact.Height && single.Right == capped.Right && single.Bottom == capped.Bottom,
            "removing cards shrinks to one card, clears the old offset and preserves the corner");

        var shortWork = new Rectangle(display.Left + 45, display.Top + 20, 320, 301);
        var limited = DesktopNative.PanelBounds(display, shortWork, scale, int.MaxValue);
        Assert(limited == shortWork, "a smaller work area takes priority and contains the panel");
        session.Run(() => { view.SizeChanged -= Resize; window.Close(); });
    }
}
