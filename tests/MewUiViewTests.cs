// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Headless;
using BPbar;
using BPbar.MewUI;

internal static class MewUiViewTests
{
    private static int passed;

    [STAThread]
    public static int Main(string[] args)
    {
        string output = Path.GetFullPath(args.Single());
        Directory.CreateDirectory(output);
        TestMenuOwnership();
        Direct2DBackend.Register();
        using (var session = HeadlessSession.Start(new HeadlessOptions
        {
            Rendering = HeadlessRendering.Offscreen, DefaultFontFamily = "Microsoft YaHei UI"
        }))
        {
            TestSettings(session, output);
            TestPanel(session, output);
            MewUiPanelSizeTests.Run(session, Check);
            MewUiTrayTests.Run(session, output, Check);
        }
        using (var scaled = HeadlessSession.Start(new HeadlessOptions
        {
            Dpi = 144, Rendering = HeadlessRendering.Offscreen, DefaultFontFamily = "Microsoft YaHei UI"
        }))
        {
            MewUiPanelSizeTests.Run(scaled, Check);
        }
        Console.WriteLine($"MewUI view assertions: {passed}/{passed} passed.");
        return 0;
    }

    private static void Check(bool condition, string scenario)
    {
        if (!condition) throw new InvalidOperationException(scenario);
        passed++;
        Console.WriteLine("PASS " + scenario);
    }

    private static void TestMenuOwnership()
    {
        using var taskbarOwner = new System.Windows.Forms.Form();
        using var panel = new System.Windows.Forms.Form { Owner = taskbarOwner };
        using var menu = new System.Windows.Forms.Form { Owner = panel };
        using var sibling = new System.Windows.Forms.Form { Owner = taskbarOwner };
        var input = new BPbar.WinUI.PanelInputMonitor();
        Check(input.IsOwnedBy(menu.Handle, panel.Handle), "a popup click belongs to its panel despite the hidden taskbar owner");
        Check(!input.IsOwnedBy(sibling.Handle, panel.Handle), "sharing the taskbar owner does not make another window a panel click");
    }

    private static Window Show(UIElement root, double width, double height)
    {
        var window = new Window().Resizable(width, height).Padding(0).Content(root);
        window.Show();
        return window;
    }

    internal static List<T> Find<T>(Element element) where T : Element
    {
        var matches = new List<T>();
        Visit(element);
        return matches;
        bool Visit(Element node)
        {
            if (node is T match) matches.Add(match);
            if (node is IVisualTreeHost host) host.VisitChildren(Visit);
            return true;
        }
    }

    private static void TestSettings(HeadlessSession session, string output)
    {
        var applied = new Settings { Theme = "System", PollSeconds = 120 };
        int writes = 0;
        var view = session.Run(() => new SettingsView(applied, next =>
        {
            applied = next; writes++;
            Application.Current.SetTheme(Enum.Parse<ThemeVariant>(next.Theme));
            return null;
        }, false, _ => null));
        var window = session.Run(() =>
        {
            var settingsWindow = new Window { Padding = Thickness.Zero, WindowSize = SettingsView.ClientSize, Content = view.Root };
            settingsWindow.Show();
            return settingsWindow;
        });
        var link = session.Run(() => Find<Button>(view.Root).Single(b => AutomationProperties.GetName(b) == "在浏览器中打开 xheihex/BPbar"));
        double normalHeight = session.Run(() => window.ClientSize.Height);
        Check(session.Run(() => normalHeight < 320 && Math.Abs(normalHeight - link.Bounds.Bottom) <= 1),
            "settings client fits the last repository row without an unused footer");
        var theme = session.Run(() => Find<PreferenceChoice>(view.Root).Single(c => AutomationProperties.GetName(c) == "外观主题"));
        var interval = session.Run(() => Find<TextBox>(view.Root).Single());
        window.SendClick(session.Run(theme.CenterInWindow));
        Check(session.Run(() => theme.IsDropDownOpen), "theme opens from the rendered field");
        window.SendKeyPress(Key.Down);
        Check(writes == 0 && applied.Theme == "System", "arrow navigation preserves the applied theme");
        window.SendKeyPress(Key.Escape);
        Check(!session.Run(() => theme.IsDropDownOpen) && writes == 0, "Escape cancels a candidate");
        window.SendClick(session.Run(theme.CenterInWindow));
        window.SendKeyPress(Key.Down);
        window.SendKeyPress(Key.Enter);
        Check(writes == 1 && applied.Theme == "Light", "Enter applies a candidate exactly once");
        Save(window.CaptureFrame(), output, "settings-light");
        window.SendClick(session.Run(theme.CenterInWindow));
        Save(window.CaptureFrame(), output, "settings-choices-light");
        window.SendKeyPress(Key.Down);
        window.SendKeyPress(Key.Enter);
        Check(writes == 2 && applied.Theme == "Dark", "second keyboard selection applies dark theme");
        Save(window.CaptureFrame(), output, "settings-dark");
        void Enter(string input)
        {
            session.Run(() => interval.Focus());
            window.SendKeyPress(Key.A, ModifierKeys.Control);
            window.SendTextInput(input);
        }
        Enter("14");
        window.SendKeyPress(Key.Enter);
        Check(applied.PollSeconds == 120 && session.Run(() =>
            Find<Label>(view.Root).Any(label => label.Text.Contains("3600") && label.IsVisible)),
            "invalid interval leaves 120 active and shows the range");
        Check(session.Run(() => window.ClientSize.Height > normalHeight &&
            link.Bounds.Top >= Find<Label>(view.Root).Single(label => label.Text.Contains("3600") && label.IsVisible).Bounds.Bottom &&
            Math.Abs(window.ClientSize.Height - link.Bounds.Bottom) <= 1),
            "visible validation feedback grows the client and keeps the repository row below the message");
        Save(window.CaptureFrame(), output, "settings-validation-dark");
        Enter("15");
        session.AdvanceTime(TimeSpan.FromMilliseconds(300));
        Check(applied.PollSeconds == 15 && writes == 3, "debounced text commits the lower bound");
        Check(session.Run(() => Math.Abs(window.ClientSize.Height - normalHeight) <= 1),
            "clearing the validation message restores the compact settings height");
        var minus = session.Run(() => Find<Button>(view.Root).Single(b => AutomationProperties.GetName(b) == "减少刷新秒数"));
        window.SendClick(session.Run(minus.CenterInWindow));
        Check(applied.PollSeconds == 15 && writes == 3, "minus at the lower bound skips a duplicate save");
        Enter("3600");
        window.SendKeyPress(Key.Enter);
        Check(applied.PollSeconds == 3600 && writes == 4, "Enter commits the upper bound");
        session.Run(window.Close);
    }

    internal static DeviceGroup Group(string name, string address, params int?[] percentages)
    {
        string[] labels = percentages.Length == 1 ? new[] { "电量" } : new[] { "左耳", "右耳", "充电盒" };
        return new DeviceGroup { Name = name, Address = address, Letter = percentages.Length == 1 ? "B" : "F",
            Values = percentages.Select((p, i) => new DeviceValue { Name = labels[i], Percent = p,
                Connected = p.HasValue, ConnectionKnown = true }).ToArray() };
    }

    private static void TestPanel(HeadlessSession session, string output)
    {
        var devices = new[] { Group("HUAWEI FreeClip", "000000000001", 78, 38, 91),
            Group("蓝牙键盘", "000000000002", 20) };
        var view = session.Run(() => new BatteryView(() => { }, () => { }, _ => { }, _ => { }));
        void Update(DeviceGroup[] groups, string theme, bool animate) => session.Run(() =>
        {
            Application.Current.SetTheme(Enum.Parse<ThemeVariant>(theme));
            view.Update(groups, new DateTime(2026, 12, 5, 6, 30, 0, DateTimeKind.Utc), false, theme, _ => ReconnectStatus.Idle, animate);
        });
        Update([devices[1]], "Light", false);
        Update([devices[1], devices[0]], "Light", false);
        var window = session.Run(() => Show(view.Root, 416, view.PreferredHeight));
        double TitleY(string title) => session.Run(() => Find<TextBlock>(view.Root).Single(t => t.Text == title).CenterInWindow().Y);
        Check(TitleY(devices[0].Name) < TitleY(devices[1].Name), "late-arriving headset is placed above the existing keyboard");
        double height = view.PreferredHeight;
        Check(session.Run(() => Find<Border>(view.Root).Count(b => b.Bounds.Height == 120 || b.Bounds.Height == 97)) == 2,
            "multi-unit and single cards arrange to 120 and 97 DIP");
        var frame = window.CaptureFrame();
        Save(frame, output, "panel-light");
        foreach (int percent in new[] { 20, 38, 78 })
        {
            Color expected = BatteryColors.Level(percent, "Light");
            Check(ContainsColor(frame, expected), $"Direct2D frame contains the shared {percent}% tray color");
        }
        Update(devices, "Dark", false);
        Save(window.CaptureFrame(), output, "panel-dark");
        var headset = devices[0];
        var fallback = Reader.EarbudGroup(new KnownDevice { Name = headset.Name, Address = headset.Address, Earbuds = true },
            new HuaweiBatteryResult { Connected = true, Case = 63 }, _ => 20);
        Update([fallback, devices[1]], "Dark", false);
        Check(view.PreferredHeight == height && session.Run(() => Find<Label>(view.Root).Any(l => l.Text == "耳机电量（系统）") &&
            Find<ProgressBar>(view.Root).Count(b => b.Value == 20) == 2),
            "system headset reading is labeled and rendered on the original multi-unit card");
        Save(window.CaptureFrame(), output, "panel-earbud-system");
        Update(devices, "Dark", false);
        Check(view.PreferredHeight == height && session.Run(() => !Find<Label>(view.Root).Any(l => l.Text == "耳机电量（系统）") &&
            Find<ProgressBar>(view.Root).Any(b => b.Value == 38)), "the same card returns to the per-ear layout after a detailed read");
        var bar = session.Run(() => Find<ProgressBar>(view.Root).Single(b => b.Value == 20));
        devices[1].Values[0].Percent = 100;
        Update(devices, "Dark", true);
        session.AdvanceTime(TimeSpan.FromMilliseconds(90));
        Check(session.Run(() => bar.Value is > 20 and < 100), "visible bar rises through intermediate values");
        session.AdvanceTime(TimeSpan.FromMilliseconds(220));
        Check(session.Run(() => bar.Value == 100), "bar reaches its new value");
        devices[1].Values[0].Percent = 0;
        Update(devices, "Dark", true);
        session.AdvanceTime(TimeSpan.FromMilliseconds(90));
        Check(session.Run(() => bar.Value is > 0 and < 100), "visible bar descends through intermediate values");
        session.AdvanceTime(TimeSpan.FromMilliseconds(220));
        Check(session.Run(() => bar.Value == 0 && bar.Fill == BatteryColors.Level(0, "Dark")), "zero percent has zero length and the low tray color");
        devices[1] = Group("蓝牙键盘", "000000000002", (int?)null);
        Update(devices, "Dark", false);
        Check(view.PreferredHeight == height && session.Run(() => bar.Value == 0), "offline card retains height and empties its track");
        Update(new[] { devices[0] }, "Dark", true);
        session.AdvanceTime(TimeSpan.FromMilliseconds(75));
        Check(session.Run(() => Find<Border>(view.Root).Any(b => b.Height == 97 && b.Opacity is > 0 and < 1)), "hidden card fades before releasing its space");
        session.AdvanceTime(TimeSpan.FromMilliseconds(240));
        Check(view.PreferredHeight == height - 109, "fade completion removes the card and inter-card gap");
        Update(Array.Empty<DeviceGroup>(), "Light", false);
        Check(session.Run(() => Find<Label>(view.Root).Any(label => label.Text == "没有已连接的设备" && label.IsVisible)), "empty list shows the empty state");
        const string displayName = "Windows_设备_显示名称";
        var anotherSingle = Group(displayName, "000000000003", 41);
        Update(new[] { anotherSingle, devices[1] }, "Light", false);
        Check(session.Run(() => Find<TextBlock>(view.Root).Any(title => title.Text == displayName)), "Windows device name preserves literal underscores");
        Check(session.Run(() => Find<Border>(view.Root).Count(card => card.Height == 97 && card.Bounds.Height == 97)) == 2,
            "online and offline single-unit cards have identical arranged heights");
        var earlier = Group("A", "000000000004", 21);
        Update([anotherSingle, earlier], "Light", false);
        Check(TitleY(earlier.Name) < TitleY(displayName), "a new alphabetically earlier single-unit device moves before an existing card");
        Update([anotherSingle, earlier], "Light", true);
        Check(TitleY(earlier.Name) < TitleY(displayName), "subsequent refresh preserves alphabetical visual order");
        session.Run(window.Close);
    }

    private static bool ContainsColor(HeadlessFrame frame, Color expected)
    {
        for (int y = 0; y < frame.Height; y++)
            for (int x = 0; x < frame.Width; x++)
                if (frame.GetPixel(x, y) == expected) return true;
        return false;
    }

    private static void Save(HeadlessFrame frame, string output, string name)
    {
        var pixels = GCHandle.Alloc(frame.Pixels.ToArray(), GCHandleType.Pinned);
        try
        {
            using var bitmap = new System.Drawing.Bitmap(frame.Width, frame.Height, frame.Stride,
                PixelFormat.Format32bppPArgb, pixels.AddrOfPinnedObject());
            bitmap.Save(Path.Combine(output, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        finally { pixels.Free(); }
    }
}
