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
            DisplayTests.Run(Files.AppDir, Check);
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
            await Run(VerifyPresentationFallback);
            await Run(VerifySettingsPreview);
            await Run(VerifyReconnectFeedback);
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
            panel.WarmUp(cursor);
            Check(!IsPanelVisible(panel) && !input.IsListening,
                theme + " panel warm-up composes out of view with no dismissal listener");
            await WaitFor(() => !panel.AppWindow.IsVisible);
            Check(view.IsLoaded && view.ActualWidth > 0 && view.ActualHeight > 0 && !panel.AppWindow.IsVisible,
                theme + " precomposed content stays loaded after the warm-up window is hidden");
            panel.ShowAtTray(cursor);
            Check(!IsPanelVisible(panel) && input.IsListening,
                theme + " the panel remains cloaked while waiting for its content frame");
            await Settle();
            Check(IsPanelVisible(panel) && Part<TextBlock>(view, "UpdatedText").Text == "等待首次读取" &&
                  !Part<Button>(view, "RefreshButton").IsEnabled,
                theme + " initial read shows pending state and disables refresh");

            Update();
            await Settle();
            var root = (FrameworkElement)panel.Content;
            var cardSurface = (Border)view.Content;
            var cards = Part<StackPanel>(view, "Cards");
            var reversed = new Snapshot { CheckedUtc = sample.CheckedUtc, Devices = DisplayModel.Groups(sample).Reverse().ToArray() };
            panel.Update(reversed, false, prefs, _ => ReconnectStatus.Idle);
            Check(Part<TextBlock>((DeviceCard)cards.Children[0], "DeviceName").Text == reversed.Devices[1].Name,
                theme + " headset appears first when Windows returns the keyboard first");
            Update();
            var earbuds = (DeviceCard)cards.Children[0];
            var keyboard = (DeviceCard)cards.Children[1];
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

            var expectedPosition = panel.AppWindow.Position;
            panel.AppWindow.Move(new Windows.Graphics.PointInt32(expectedPosition.X + 8, expectedPosition.Y));
            panel.ShowAtTray(cursor);
            await Settle();
            Check(panel.AppWindow.IsVisible && panel.AppWindow.Position.Equals(expectedPosition),
                theme + " reopening restores the tray anchor after the hidden window moved");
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

            panel.ShowAtTray(cursor);
            input.Press(hwnd);
            await Settle();
            Check(!panel.AppWindow.IsVisible && !input.IsListening,
                theme + " an outside press cancels a pending reveal even over the cloaked panel's bounds");

            panel.ShowAtTray(cursor);
            panel.Hide();
            panel.ShowAtTray(cursor);
            await Settle();
            Check(IsPanelVisible(panel) && input.IsListening,
                theme + " a new request opens normally after a canceled frame wait");
        }
        finally
        {
            panel.Hide();
            panel.Close();
        }
    }

    private static async Task VerifyPresentationFallback()
    {
        var root = new Grid { Visibility = Visibility.Collapsed };
        var window = new Window { Content = root };
        var presentation = new PanelPresentation(window, root);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            presentation.PrepareToShow(() => { }, () =>
            {
                presentation.Reveal();
                ready.TrySetResult();
            });
            bool startedCloaked = window.AppWindow.IsVisible && !IsPanelVisible(window) && !ready.Task.IsCompleted;
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Check(startedCloaked && root.ActualWidth == 0 && IsPanelVisible(window),
                "the bounded fallback reveals a window when no content frame is ready");
        }
        finally
        {
            presentation.Hide();
            window.Close();
        }
    }

    private static bool IsPanelVisible(Window window) =>
        window.AppWindow.IsVisible && DwmGetWindowAttribute(NativeWindow.Handle(window), 14, out int state, sizeof(int)) == 0 &&
        state == 0;

    private static async Task VerifySettingsPreview()
    {
        var prefs = new Settings { Theme = "Light" };
        var settings = new SettingsWindow(prefs, _ => null, false, _ => null);
        var input = new PanelInputFixture();
        var view = new BatteryView(() => { }, () => { }, _ => { }, _ => { });
        var panel = new BatteryWindow(view, MakeMenu(() => { }), input);
        IntPtr settingsHandle = NativeWindow.Handle(settings), panelHandle = NativeWindow.Handle(panel);
        int panelActivations = 0;
        bool settingsClosed = false;
        settings.Closed += (_, _) => settingsClosed = true;
        panel.Activated += (_, args) =>
        {
            if (args.WindowActivationState != WindowActivationState.Deactivated) panelActivations++;
        };

        async Task ReturnToSettings()
        {
            input.SetForeground(panelHandle);
            panel.ShowAtTray(settings.CenterPoint);
            await WaitFor(() => IsPanelVisible(panel));
            input.SetForeground(settingsHandle);
            settings.ShowExisting();
            await Settle();
        }

        try
        {
            panel.Update(Sample(), false, prefs, _ => ReconnectStatus.Idle);
            panel.PreviewWith(settings);
            input.SetForeground(settingsHandle);
            settings.ShowAtCenter();
            await WaitFor(() => IsPanelVisible(panel));
            Check(IsPanelVisible(panel) && input.IsListening && panelActivations == 0,
                "settings activation previews the panel without activating it");

            IntPtr popup = new(3);
            input.OwnedPopup = (popup, settingsHandle);
            input.Press(settingsHandle);
            input.SetForeground(popup);
            input.Press(popup);
            await Settle();
            Check(IsPanelVisible(panel), "settings and its owned popup count as inside the preview");

            input.SetForeground(new IntPtr(4));
            await Settle();
            Check(settings.AppWindow.IsVisible && !IsPanelVisible(panel) && !input.IsListening,
                "leaving settings hides its preview and keeps the settings window open");

            await ReturnToSettings();
            Check(IsPanelVisible(panel) && input.IsListening,
                "returning to settings reopens the preview after a tray opening");

            input.SetForeground(panelHandle);
            await Settle();
            input.Press(settingsHandle);
            await Settle();
            Check(!IsPanelVisible(panel) && !input.IsListening,
                "taking focus in the preview restores ordinary outside-click dismissal");

            await ReturnToSettings();
            bool previewBeforeClose = IsPanelVisible(panel) && input.IsListening;
            settings.Close();
            Check(previewBeforeClose && !panel.AppWindow.IsVisible && !input.IsListening,
                "closing active settings ends its preview session");
        }
        finally
        {
            if (!settingsClosed) settings.Close();
            panel.Hide();
            panel.Close();
        }
    }

    private static async Task VerifyReconnectFeedback()
    {
        var prefs = new Settings { Theme = "Light" };
        var settings = new SettingsWindow(prefs, _ => null, false, _ => null);
        var input = new PanelInputFixture();
        var feedback = new ReconnectFeedback();
        var view = new BatteryView(() => { }, () => { }, _ => { }, _ => { });
        var panel = new BatteryWindow(view, MakeMenu(() => { }), input);
        var sample = Sample();
        panel.Update(sample, false, prefs, _ => ReconnectStatus.Idle);
        var keyboard = (DeviceCard)Part<StackPanel>(view, "Cards").Children[1];
        var status = Part<TextBlock>(keyboard, "Status");
        var retry = Part<Button>(keyboard, "ReconnectButton");
        Point cursor = Cursor.Position;

        void Update(bool refreshing = false)
        {
            bool preparingToShow = panel.DisplayState == PanelDisplayState.Preparing;
            panel.Update(sample, refreshing, prefs, address => feedback.GetDisplayStatus(address, preparingToShow));
        }

        bool ShowsFailure() => status.Text == "连接失败" && status.Style == UiTheme.Style("ErrorText");

        panel.DisplayStateChanged += state =>
        {
            feedback.SetPanelVisible(state == PanelDisplayState.Visible);
            if (state == PanelDisplayState.Preparing) Update();
        };

        try
        {
            feedback.SetStatus(sample.KeyboardAddress, ReconnectStatus.Failed);
            Update();
            panel.WarmUp(cursor);
            await WaitFor(() => !panel.AppWindow.IsVisible);
            Check(panel.DisplayState == PanelDisplayState.Hidden && !panel.AppWindow.IsVisible && status.Text == "未连接",
                "hidden warm-up leaves reconnect feedback pending and keeps the normal disconnected card");

            panel.ShowAtTray(cursor);
            Check(panel.DisplayState == PanelDisplayState.Preparing && !IsPanelVisible(panel) && ShowsFailure(),
                "the cloaked first frame already includes the pending reconnect failure");
            input.Press(new IntPtr(4));
            await WaitFor(() => panel.DisplayState == PanelDisplayState.Hidden);
            Check(!IsPanelVisible(panel) && feedback.GetDisplayStatus(sample.KeyboardAddress, true) == ReconnectStatus.Failed,
                "canceling before reveal leaves the pending reconnect failure for the next opening");

            panel.ShowAtTray(cursor);
            await WaitFor(() => panel.DisplayState == PanelDisplayState.Visible);
            Check(IsPanelVisible(panel) && ShowsFailure() && retry.IsEnabled,
                "the next visible panel shows the deferred failure and allows retry");

            Update(refreshing: true);
            panel.ShowAtTray(cursor);
            Check(ShowsFailure() && feedback.GetDisplayStatus(sample.KeyboardAddress) == ReconnectStatus.Failed,
                "refreshing and showing an already visible window preserve the failure for that opening");

            input.Press(new IntPtr(4));
            await WaitFor(() => panel.DisplayState == PanelDisplayState.Hidden);
            panel.PreviewWith(settings);
            input.SetForeground(NativeWindow.Handle(settings));
            settings.ShowAtCenter();
            await WaitFor(() => panel.DisplayState == PanelDisplayState.Visible);
            Check(IsPanelVisible(panel) && status.Text == "未连接" && status.Style == UiTheme.Style("SecondaryText"),
                "settings preview after dismissal restores the normal disconnected state and style");

            feedback.SetStatus(sample.KeyboardAddress, ReconnectStatus.Failed);
            Update();
            Check(IsPanelVisible(panel) && ShowsFailure() && retry.IsEnabled,
                "another failure appears immediately when the settings preview is visible");
        }
        finally
        {
            settings.Close();
            panel.Hide();
            panel.Close();
        }
    }

    private static async Task VerifySettingsAndMenu(string theme)
    {
        var prefs = new Settings { Theme = theme, PollSeconds = 120, SeparateIcons = true };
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
            var disconnectedChoice = Part<ComboBox>(view, "DisconnectedChoice");
            var trayChoice = Part<ComboBox>(view, "TrayChoice");
            var interval = Part<TextBox>(view, "IntervalInput");
            var less = Part<Button>(view, "IntervalLess");
            var more = Part<Button>(view, "IntervalMore");
            var error = Part<InfoBar>(view, "ErrorBar");
            Check(settings.AppWindow.IsShownInSwitchers && settings.Title == "BPbar · 设置" && view.ActualTheme == UiTheme.For(theme) &&
                  !error.IsOpen && error.Visibility == Visibility.Collapsed && saves == 0 && startupWrites == 0,
                theme + " settings load a normal window with no unsolicited writes or error space");

            var viewport = Descendants(interval).OfType<ScrollViewer>().Single(child => child.Name == "ContentElement");
            double CenterY(FrameworkElement element) => element.TransformToVisual(view).TransformPoint(
                new Windows.Foundation.Point(0, element.ActualHeight / 2)).Y;
            double midline = CenterY(interval);
            Check(viewport.VerticalAlignment == VerticalAlignment.Center && viewport.Padding.Top == 0 && viewport.Padding.Bottom == 0 &&
                  Math.Abs(midline - CenterY(viewport)) <= 1 && Math.Abs(midline - CenterY(less)) <= 1 &&
                  Math.Abs(midline - CenterY(more)) <= 1 && interval.ActualHeight == less.ActualHeight &&
                  interval.ActualHeight == more.ActualHeight,
                theme + " the number editor is vertically centered at the step-button height");

            await SaveScales(view, "settings-" + theme.ToLowerInvariant());
            double fieldsRight = more.TransformToVisual(view).TransformPoint(new Windows.Foundation.Point(more.ActualWidth, 0)).X;
            foreach (var choice in new[] { themeChoice, disconnectedChoice, trayChoice })
            {
                var value = Descendants(choice).OfType<ContentPresenter>().Single(part => part.Name == "ContentPresenter");
                var valueCenter = value.TransformToVisual(choice).TransformPoint(
                    new Windows.Foundation.Point(0, value.ActualHeight / 2));
                var fieldOrigin = choice.TransformToVisual(view).TransformPoint(new Windows.Foundation.Point(0, 0));
                choice.IsDropDownOpen = true;
                await Settle();
                var popup = OpenPopup(view);
                var surface = Descendants(popup.Child).Prepend(popup.Child).OfType<Border>()
                    .Single(border => border.Name == "PopupBorder");
                var scroll = (ScrollViewer)surface.Child;
                Check(surface.CornerRadius.Equals(new CornerRadius(10)) && surface.BorderThickness.Equals(new Thickness(1)) &&
                      Math.Abs(surface.ActualWidth - choice.ActualWidth) <= 1 && Math.Abs(popup.HorizontalOffset) <= 1 &&
                      Math.Abs(fieldOrigin.X + choice.ActualWidth - fieldsRight) <= 1,
                    $"{theme} {choice.Name} opens a rounded popup over the right-aligned field");

                var rows = Enumerable.Range(0, choice.Items.Count).Select(i => (ComboBoxItem)choice.ContainerFromIndex(i)).ToArray();
                var selectedLabel = Descendants(rows[choice.SelectedIndex]).OfType<ContentPresenter>()
                    .Single(part => part.Name == "Label");
                var optionCenter = selectedLabel.TransformToVisual(surface).TransformPoint(
                    new Windows.Foundation.Point(0, selectedLabel.ActualHeight / 2));
                double textDeltaX = popup.HorizontalOffset + optionCenter.X - valueCenter.X;
                double textDeltaY = popup.VerticalOffset + optionCenter.Y - valueCenter.Y;
                log.WriteLine($"CHOICE {theme} {choice.Name}: text delta {textDeltaX:F1}, {textDeltaY:F1} DIP");
                Check(Math.Abs(textDeltaX) <= 1.6 && Math.Abs(textDeltaY) <= 1.6,
                    $"{theme} {choice.Name} opens with the selected text aligned to the closed value");
                var indicators = rows.Select(row => Descendants(row).OfType<Border>()
                    .Single(part => part.Name == "SelectionIndicator"));
                var fills = rows.Select(row => Descendants(row).OfType<Border>()
                    .Single(part => part.Name == "SelectionFill"));
                Check(rows.All(row => Math.Abs(row.ActualWidth - scroll.ActualWidth) <= 1 && row.ActualHeight >= 36) &&
                      indicators.Zip(rows).All(pair => (pair.First.Visibility == Visibility.Visible) == pair.Second.IsSelected) &&
                      fills.Zip(rows).All(pair => (pair.First.Visibility == Visibility.Visible) == pair.Second.IsSelected) &&
                      rows.Count(row => row.IsSelected) == 1 && rows[choice.SelectedIndex].IsSelected &&
                      choice.SelectionChangedTrigger == ComboBoxSelectionChangedTrigger.Committed && saves == 0,
                    $"{theme} {choice.Name} keeps full-width rows and marks only the applied selection");
                if (choice == themeChoice) await SaveScales(surface, "dropdown-" + theme.ToLowerInvariant());
                choice.IsDropDownOpen = false;
                await Settle();
            }
            themeChoice.SelectedIndex = theme == "Light" ? 2 : 1;
            disconnectedChoice.SelectedIndex = 1;
            trayChoice.SelectedIndex = 1;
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
            Check(prefs.PollSeconds == 120 && error.IsOpen, theme + " invalid interval preserves the applied value");
            await Click(more);
            Check(prefs.PollSeconds == 121 && !error.IsOpen, theme + " plus steps from the previous valid value and clears the error");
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
                  items.Select(item => item.Text).SequenceEqual(new[] { "立即刷新", "设置", "打开程序文件夹", "退出" }) &&
                  items.All(item => item.ActualHeight >= 36), theme + " native tray menu opens with four full rows while settings remain open");
            await SavePreview(OpenPopup(menu).Child, "menu-" + theme.ToLowerInvariant(), 100);
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(items[0]).GetPattern(PatternInterface.Invoke)).Invoke();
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
        public (IntPtr Window, IntPtr Owner) OwnedPopup { get; set; }

        public bool IsOwnedBy(IntPtr target, IntPtr owner) => target != IntPtr.Zero &&
            (target == owner || (target, owner) == OwnedPopup);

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

    private static TrayMenu MakeMenu(Action refresh) => new(refresh, () => { }, () => { }, () => { });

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

    private static async Task WaitFor(Func<bool> condition)
    {
        long deadline = Environment.TickCount64 + 2000;
        while (!condition() && Environment.TickCount64 < deadline) await Task.Delay(20);
    }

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
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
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
