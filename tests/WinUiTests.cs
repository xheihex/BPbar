// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Cursor = System.Windows.Forms.Cursor;
using Screen = System.Windows.Forms.Screen;

namespace BPbar.WinUI;

internal sealed class WinUiTests : App
{
    private static readonly int[] Scales = { 100, 125, 150, 200 };
    private static TextWriter log;
    private static int checks, failures;

    private WinUiTests() : base(true, false) { }

    [STAThread]
    public static int Main()
    {
        using var output = new StreamWriter(Path.Combine(Files.AppDir, "results.txt")) { AutoFlush = true };
        log = output;
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(parameters =>
            {
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                _ = new WinUiTests();
            });
        }
        catch (Exception e) { Check(false, e.ToString()); }
        log.WriteLine($"WinUI assertions: {checks - failures}/{checks} passed.");
        return checks > 0 && failures == 0 ? 0 : 1;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var lifetime = new Window();
        try
        {
            Check(FocusVisualKind == FocusVisualKind.DottedLine, "WinUI requests dotted keyboard focus");
            foreach (string theme in new[] { "Light", "Dark" })
            {
                await Run(() => VerifyPanel(theme));
                await Run(() => VerifySettingsAndMenu(theme));
            }
            VerifyPlacement();
        }
        finally
        {
            lifetime.Close();
            Exit();
        }
    }

    private static async Task Run(Func<Task> test)
    {
        try { await test(); }
        catch (Exception e) { Check(false, e.ToString()); }
    }

    private static async Task VerifyPanel(string theme)
    {
        var prefs = new Settings { Theme = theme };
        int refreshes = 0;
        string reconnected = null, removed = null;
        var view = new BatteryView(() => refreshes++, () => { }, group => reconnected = group.Address, group => removed = group.Address);
        var menu = MakeMenu(() => { });
        var input = new PanelInputFixture();
        var panel = new BatteryWindow(view, menu, input);
        Snapshot sample = Sample();
        Point cursor = Cursor.Position;
        void Update(bool busy = false, ReconnectStatus reconnect = ReconnectStatus.Idle) =>
            panel.Update(sample, busy, prefs, address => address == sample.KeyboardAddress ? reconnect : ReconnectStatus.Idle);

        try
        {
            panel.Update(null, true, prefs, _ => ReconnectStatus.Idle);
            panel.ShowAtTray(cursor);
            await Settle();
            Check(Part<TextBlock>(view, "UpdatedText").Text == "等待首次读取" && !Part<Button>(view, "RefreshButton").IsEnabled,
                theme + " initial read shows pending state and disables refresh");

            Update();
            await Settle();
            var root = (FrameworkElement)panel.Content;
            var cardSurface = (Border)view.Content;
            var earbuds = Part<DeviceCard>(view, "Earbuds");
            var keyboard = Part<DeviceCard>(view, "Keyboard");
            Check(panel.AppWindow.IsVisible && !panel.AppWindow.IsShownInSwitchers && view.ActualTheme == UiTheme.For(theme) &&
                  earbuds.Visibility == Visibility.Visible && keyboard.Visibility == Visibility.Visible,
                theme + " panel opens in the requested theme with two cards and no taskbar entry");
            Check(Part<TextBlock>(earbuds, "Status").Text == "已连接" && Part<TextBlock>(keyboard, "Status").Text == "未连接",
                theme + " a single-ear link keeps the earbud card online");
            var left = Part<BatteryReading>(earbuds, "LeftEarbud");
            var right = Part<BatteryReading>(earbuds, "RightEarbud");
            var chargingCase = Part<BatteryReading>(earbuds, "ChargingCase");
            Check(Part<TextBlock>(left, "Reading").Text == "未连接" && Part<TextBlock>(right, "Reading").Text == "81%" &&
                  Part<TextBlock>(chargingCase, "Reading").Text == "100%", theme + " each ear and case have independent readings");
            Check(Part<ProgressBar>(left, "Meter").Value == 0 && Part<ProgressBar>(right, "Meter").Value == 81 &&
                  Part<ProgressBar>(keyboard, "KeyboardMeter").Value == 0,
                theme + " stale values never fill offline gauges");
            Check(Part<StackPanel>(earbuds, "Actions").Visibility == Visibility.Collapsed &&
                  Part<StackPanel>(keyboard, "Actions").Visibility == Visibility.Visible,
                theme + " only addressed offline devices offer reconnect and remove");
            await Click(Part<Button>(view, "RefreshButton"));
            await Click(Part<Button>(keyboard, "ReconnectButton"));
            await Click(Part<Button>(keyboard, "RemoveButton"));
            Check(refreshes == 1 && reconnected == sample.KeyboardAddress && removed == sample.KeyboardAddress,
                theme + " panel actions dispatch the correct device and refresh");
            Update(true, ReconnectStatus.Connecting);
            Check(!Part<Button>(view, "RefreshButton").IsEnabled && !Part<Button>(keyboard, "ReconnectButton").IsEnabled &&
                  !Part<Button>(keyboard, "RemoveButton").IsEnabled &&
                  Part<TextBlock>(keyboard, "Status").Text == "连接中…",
                theme + " refresh and the targeted reconnect suppress duplicate actions");
            Update(false, ReconnectStatus.Failed);
            Check(Part<TextBlock>(keyboard, "Status").Text == "连接失败" && Part<Button>(keyboard, "ReconnectButton").IsEnabled,
                theme + " a reconnect failure stays on the card and allows retry");
            await Settle();

            var hwnd = NativeWindow.Handle(panel);
            _ = GetWindowRect(hwnd, out Rect outer);
            _ = GetClientRect(hwnd, out Rect client);
            log.WriteLine($"LAYOUT {theme}: window {outer.Right - outer.Left}x{outer.Bottom - outer.Top}, " +
                          $"client {client.Right}x{client.Bottom}, XAML {root.ActualWidth}x{root.ActualHeight}, " +
                          $"surface {cardSurface.ActualWidth}x{cardSurface.ActualHeight} at {root.XamlRoot.RasterizationScale:F2}x.");
            Check(RegionMatchesClient(hwnd, outer, client), theme + " rounded native clip includes all four surface edges");
            var scroll = (ScrollViewer)((Grid)cardSurface.Child).Children[0];
            Screen screen = Screen.FromPoint(cursor);
            int heightLimit = screen.WorkingArea.Height - 2 * NativeWindow.Pixels(12, NativeWindow.ScaleAt(cursor));
            Check(scroll.ScrollableHeight < 1 || client.Bottom == heightLimit,
                theme + " scrolling is needed only when the panel has reached the work-area height limit");
            await SaveScales(view, "panel-" + theme.ToLowerInvariant());

            bool topEdge = screen.WorkingArea.Top > screen.Bounds.Top;
            int Anchor() => panel.AppWindow.Position.Y + (topEdge ? 0 : panel.AppWindow.Size.Height);
            int previous = Anchor();
            prefs.HideDisconnected = true;
            Update();
            await Settle();
            Check(keyboard.Visibility == Visibility.Collapsed && Anchor() == previous,
                theme + " hiding a card preserves the panel's anchored edge");
            sample.Values[1].Connected = false;
            sample.Values[2].Connected = false;
            Update();
            await Settle();
            Check(earbuds.Visibility == Visibility.Collapsed && Part<TextBlock>(view, "EmptyState").Visibility == Visibility.Visible,
                theme + " hiding all disconnected devices shows the empty message");

            input.SetForeground(hwnd);
            await Settle();
            menu.Flyout.ShowAt(root);
            await Settle();
            Check(menu.Flyout.IsOpen && panel.AppWindow.IsVisible, theme + " the owned menu leaves the panel open");
            input.SetForeground(new IntPtr(3));
            await Settle();
            Check(!panel.AppWindow.IsVisible && !menu.Flyout.IsOpen && !input.IsListening,
                theme + " simulated outside foreground transfer dismisses both surfaces and stops listening");

            panel.ShowAtTray(cursor);
            await Settle();
            Check(panel.AppWindow.IsVisible, theme + " the same panel can reopen while the original window retains foreground");
            input.Press(hwnd);
            await Settle();
            Check(panel.AppWindow.IsVisible, theme + " a click within the panel keeps it open");
            input.Press(new IntPtr(4));
            panel.ShowAtTray(cursor);
            await Settle();
            Check(panel.AppWindow.IsVisible, theme + " a pending outside click from the previous opening is discarded");
            input.Press(new IntPtr(4));
            await Settle();
            Check(!panel.AppWindow.IsVisible && !input.IsListening, theme + " an outside click dismisses without a foreground change");
        }
        finally
        {
            panel.Hide();
            panel.Close();
        }
    }

    private static async Task VerifySettingsAndMenu(string theme)
    {
        var prefs = new Settings { Theme = theme };
        int saves = 0, startupWrites = 0, commands = 0;
        bool failSave = false, failStartup = false;
        var settings = new SettingsWindow(prefs, next =>
        {
            saves++;
            if (failSave) return "无法写入测试设置";
            prefs = next;
            return null;
        }, false, _ =>
        {
            startupWrites++;
            return failStartup ? "无法写入测试启动项" : null;
        });
        var menu = MakeMenu(() => commands++);
        var host = new TrayMenuWindow(menu);
        try
        {
            settings.ShowAtCenter();
            await Settle();
            var view = (SettingsView)((ScrollViewer)settings.Content).Content;
            var themeChoice = Part<ComboBox>(view, "ThemeChoice");
            var interval = Part<TextBox>(view, "IntervalInput");
            var error = Part<InfoBar>(view, "ErrorBar");
            Check(settings.AppWindow.IsShownInSwitchers && settings.Title == "BPbar · 设置" && view.ActualTheme == UiTheme.For(theme) &&
                  !error.IsOpen && error.Visibility == Visibility.Collapsed && saves == 0 && startupWrites == 0,
                theme + " settings load a normal window with no unsolicited writes or error space");

            await SaveScales(view, "settings-" + theme.ToLowerInvariant());
            themeChoice.IsDropDownOpen = true;
            await Settle();
            var choices = Enumerable.Range(0, themeChoice.Items.Count).Select(i => (ComboBoxItem)themeChoice.ContainerFromIndex(i)).ToArray();
            var checks = choices.Select(choice => Descendants(choice).OfType<FontIcon>().Single(icon => icon.Name == "Check")).ToArray();
            Check(choices.All(choice => choice.ActualWidth > 150 && choice.ActualHeight >= 36) &&
                  checks.Count(mark => mark.Opacity == 1) == 1 &&
                  themeChoice.SelectionChangedTrigger == ComboBoxSelectionChangedTrigger.Committed,
                theme + " dropdown uses full rows, one separate checkmark and committed selection");
            await SavePreview(OpenPopup(view).Child, "dropdown-" + theme.ToLowerInvariant(), 100);
            themeChoice.IsDropDownOpen = false;
            await Settle();
            themeChoice.SelectedIndex = theme == "Light" ? 2 : 1;
            Part<ComboBox>(view, "DisconnectedChoice").SelectedIndex = 1;
            Part<ComboBox>(view, "TrayChoice").SelectedIndex = 1;
            Check(saves == 3 && prefs.Theme != theme && prefs.HideDisconnected && !prefs.SeparateIcons,
                theme + " theme, hidden devices and tray mode apply independently");
            themeChoice.SelectedIndex = themeChoice.SelectedIndex;
            Check(saves == 3, theme + " reselecting a setting does not write again");

            var startup = Part<ToggleSwitch>(view, "StartupToggle");
            startup.IsOn = true;
            await Settle();
            Check(startup.IsOn && startupWrites == 1, theme + " startup switch submits a change once");
            failStartup = true;
            startup.IsOn = false;
            await Settle();
            Check(startup.IsOn && error.IsOpen && startupWrites == 2, theme + " startup error restores the switch without retrying");

            interval.Text = "14";
            view.FlushIntervalEdit();
            Check(prefs.PollSeconds == 60 && error.IsOpen, theme + " invalid interval preserves the applied value");
            await Click(Part<Button>(view, "IntervalMore"));
            Check(prefs.PollSeconds == 61 && !error.IsOpen, theme + " plus steps from the previous valid value and clears the error");
            interval.Text = "1";
            interval.Text = "120";
            await Task.Delay(450);
            Check(prefs.PollSeconds == 120, theme + " text debounce applies the last valid value");
            failSave = true;
            interval.Text = "180";
            view.FlushIntervalEdit();
            Check(interval.Text == "120" && prefs.PollSeconds == 120 && error.IsOpen,
                theme + " a failed save rolls back the interval field");
            failSave = false;

            host.ShowAt(Cursor.Position, theme);
            await Settle();
            var items = menu.Flyout.Items.OfType<MenuFlyoutItem>().ToArray();
            Check(menu.Flyout.IsOpen && !host.AppWindow.IsShownInSwitchers && settings.AppWindow.IsVisible &&
                  items.Select(item => item.Text).SequenceEqual(new[] { "显示电量面板", "立即刷新", "设置", "打开程序文件夹", "退出" }) &&
                  items.All(item => item.ActualHeight >= 36), theme + " native tray menu opens with five full rows while settings remain open");
            await SavePreview(OpenPopup(menu).Child, "menu-" + theme.ToLowerInvariant(), 100);
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(items[1]).GetPattern(PatternInterface.Invoke)).Invoke();
            await Settle();
            Check(commands == 1 && !menu.Flyout.IsOpen && !host.AppWindow.IsVisible,
                theme + " tray command executes and the temporary host closes");

            interval.Text = "240";
        }
        finally
        {
            host.Hide();
            host.Close();
            settings.Close();
        }
        Check(prefs.PollSeconds == 240, theme + " closing settings commits a pending valid interval");
    }

    private static bool RegionMatchesClient(IntPtr hwnd, Rect outer, Rect client)
    {
        Point origin = Point.Empty;
        if (!ClientToScreen(hwnd, ref origin)) return false;
        int x = origin.X - outer.Left, y = origin.Y - outer.Top;
        int right = x + client.Right, bottom = y + client.Bottom;
        int middleX = x + client.Right / 2, middleY = y + client.Bottom / 2;
        IntPtr region = CreateRectRgn(0, 0, 0, 0);
        if (region == IntPtr.Zero) return false;
        try
        {
            return GetWindowRgn(hwnd, region) != 0 &&
                PtInRegion(region, x, middleY) && PtInRegion(region, right - 1, middleY) &&
                PtInRegion(region, middleX, y) && PtInRegion(region, middleX, bottom - 1) &&
                !PtInRegion(region, right, middleY) && !PtInRegion(region, middleX, bottom) &&
                !PtInRegion(region, x, y);
        }
        finally { DeleteObject(region); }
    }

    private static void VerifyPlacement()
    {
        var bounds = new Rectangle(-1920, 0, 1920, 1080);
        var topLeft = new Rectangle(-1872, 48, 1872, 1032);
        var bottom = new Rectangle(-1920, 0, 1920, 1032);
        foreach (int scale in Scales)
        {
            int width = NativeWindow.Pixels(416, scale / 100d), margin = NativeWindow.Pixels(12, scale / 100d);
            Point nearLeft = TrayPlacement.Origin(bounds, topLeft, width, 250, margin);
            Point nearBottom = TrayPlacement.Origin(bounds, bottom, width, 250, margin);
            Check(nearLeft == new Point(topLeft.Left + margin, topLeft.Top + margin) &&
                  nearBottom.X + width == bottom.Right - margin && nearBottom.Y + 250 == bottom.Bottom - margin,
                $"{scale}% simulated placement respects workspace edges and negative coordinates");
        }
    }

    private sealed class PanelInputFixture : IPanelInputMonitor
    {
        private Action onForeground;
        private Action<IntPtr> onPress;
        public IntPtr Foreground { get; private set; } = new(2);
        public bool IsListening => onForeground != null;

        public bool IsOwnedBy(IntPtr target, IntPtr owner) => target == owner;

        public void Start(Action foregroundChanged, Action<IntPtr> pointerPressed)
        {
            onForeground = foregroundChanged;
            onPress = pointerPressed;
        }

        public void Stop()
        {
            onForeground = null;
            onPress = null;
        }

        public void SetForeground(IntPtr window)
        {
            Foreground = window;
            onForeground?.Invoke();
        }

        public void Press(IntPtr window) => onPress?.Invoke(window);
    }

    private static TrayMenu MakeMenu(Action refresh) => new(() => { }, refresh, () => { }, () => { }, () => { });

    private static Snapshot Sample() => new()
    {
        CheckedUtc = new DateTime(2026, 11, 28, 9, 41, 0, DateTimeKind.Utc),
        EarbudAddress = "001122334455",
        KeyboardAddress = "AABBCCDDEEFF",
        Values = new[]
        {
            new DeviceValue { Name = "左耳", Connected = false, Percent = 16 },
            new DeviceValue { Name = "右耳", Connected = true, Percent = 81 },
            new DeviceValue { Name = "充电盒", Connected = true, Percent = 100 },
            new DeviceValue { Name = "K380 键盘", Connected = false, Percent = 44 }
        }
    };

    private static Microsoft.UI.Xaml.Controls.Primitives.Popup OpenPopup(FrameworkElement owner) =>
        VisualTreeHelper.GetOpenPopupsForXamlRoot(owner.XamlRoot).Single(popup => popup.IsOpen);

    private static T Part<T>(FrameworkElement element, string name) where T : FrameworkElement =>
        (T)(element.FindName(name) ?? throw new InvalidOperationException("Missing named control: " + name));

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (DependencyObject nested in Descendants(child)) yield return nested;
        }
    }

    private static async Task Click(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        await Settle();
    }

    private static Task Settle() => Task.Delay(180);

    private static async Task SaveScales(FrameworkElement element, string name)
    {
        foreach (int scale in Scales) await SavePreview(element, name, scale);
    }

    private static async Task SavePreview(UIElement element, string name, int scale)
    {
        var size = ((FrameworkElement)element).ActualSize;
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element, (int)Math.Ceiling(size.X * scale / 100), (int)Math.Ceiling(size.Y * scale / 100));
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        using var reader = DataReader.FromBuffer(await bitmap.GetPixelsAsync());
        var pixels = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(pixels);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight,
            96 * scale / 100d, 96 * scale / 100d, pixels);
        await encoder.FlushAsync();
        stream.Seek(0);
        using var encoded = new DataReader(stream);
        var png = new byte[await encoded.LoadAsync((uint)stream.Size)];
        encoded.ReadBytes(png);
        File.WriteAllBytes(Path.Combine(Files.AppDir, $"{name}-{scale}.png"), png);
        log.WriteLine($"RENDER: {name}-{scale}.png ({bitmap.PixelWidth}x{bitmap.PixelHeight})");
    }

    private static void Check(bool condition, string text)
    {
        checks++;
        if (!condition) failures++;
        log.WriteLine((condition ? "PASS: " : "FAIL: ") + text);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hwnd, ref Point point);
    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(IntPtr hwnd, IntPtr region);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")]
    private static extern bool PtInRegion(IntPtr region, int x, int y);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr region);
}
