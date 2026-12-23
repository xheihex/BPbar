// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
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
        MewUiHotkeyTests.Run(Check);
        Direct2DBackend.Register();
        using (var session = HeadlessSession.Start(new HeadlessOptions
        {
            Rendering = HeadlessRendering.Offscreen, DefaultFontFamily = "Microsoft YaHei UI"
        }))
        {
            TestSettings(session, output);
            TestPanel(session, output);
            TestOfflineButtons(session, output);
            TestAudioSession(session, output);
            MewUiPanelSizeTests.Run(session, Check);
            MewUiTrayTests.Run(session, output, Check);
        }
        foreach (uint dpi in new uint[] { 120, 144, 192 })
        using (var scaled = HeadlessSession.Start(new HeadlessOptions
        {
            Dpi = dpi, Rendering = HeadlessRendering.Offscreen, DefaultFontFamily = "Microsoft YaHei UI"
        }))
        {
            TestOfflineButtons(scaled, output);
            TestAudioSession(scaled);
            if (dpi == 144)
            {
                MewUiPanelSizeTests.Run(scaled, Check);
                TestSettings(scaled, Path.Combine(output, "150pct"));
            }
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
        Directory.CreateDirectory(output);
        var applied = new Settings { Theme = "System", PollSeconds = 120 };
        int writes = 0;
        var view = session.Run(() => new SettingsView(applied, next =>
        {
            if (next.PanelHotkey == "F8") return "快捷键 F8 已被占用，请重设。";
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
        Check(session.Run(() => Math.Abs(normalHeight - 366) <= 2 && Math.Abs(normalHeight - link.Bounds.Bottom) <= 1),
            "settings client fits the last repository row without an unused footer");
        var theme = session.Run(() => Find<PreferenceChoice>(view.Root).Single(c => AutomationProperties.GetName(c) == "外观主题"));
        var interval = session.Run(() => Find<TextBox>(view.Root).Single(b => AutomationProperties.GetName(b) == "刷新间隔（秒）"));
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
        var hotkey = session.Run(() => Find<TextBox>(view.Root).Single(b => AutomationProperties.GetName(b) == "面板快捷键"));
        var clear = session.Run(() => Find<Button>(view.Root).Single(b => AutomationProperties.GetName(b) == "清除面板快捷键"));
        Check(session.Run(() => hotkey.Text == "F9" && hotkey.Bounds.Right < clear.Bounds.Left &&
            clear.Bounds.Bottom < link.Bounds.Top), "default hotkey and clear button fit the last preference row");
        window.SendClick(session.Run(hotkey.CenterInWindow));
        window.SendKeyPress(Key.F8);
        Check(session.Run(() => hotkey.Text == "F9" && Find<Label>(view.Root).Any(l => l.IsVisible && l.Text.Contains("占用")))
            && writes == 4, "rejected shortcut restores F9 and shows conflict feedback");
        Save(window.CaptureFrame(), output, "settings-hotkey-conflict");
        window.SendKeyPress(Key.F10, ModifierKeys.Control | ModifierKeys.Shift);
        Check(applied.PanelHotkey == "Ctrl+Shift+F10" && writes == 5 &&
            session.Run(() => Math.Abs(window.ClientSize.Height - normalHeight) <= 1),
            "a new function key combination clears the conflict");
        window.SendKeyPress(Key.A, ModifierKeys.Control);
        window.SendTextInput("alt+ctrl+b");
        window.SendKeyPress(Key.Escape);
        Check(session.Run(() => hotkey.Text == "Ctrl+Shift+F10") && writes == 5, "Escape discards the shortcut draft");
        window.SendKeyPress(Key.A, ModifierKeys.Control);
        window.SendTextInput("alt+ctrl+b");
        window.SendKeyPress(Key.Enter);
        Check(applied.PanelHotkey == "Ctrl+Alt+B" && writes == 6, "typed shortcut normalizes and commits on Enter");
        window.SendClick(session.Run(clear.CenterInWindow));
        Check(applied.PanelHotkey == "" && writes == 7 && applied.PollSeconds == 3600, "clear disables only the panel shortcut");
        window.SendClick(session.Run(hotkey.CenterInWindow));
        window.SendKeyPress(Key.B, ModifierKeys.Control | ModifierKeys.Alt);
        Check(applied.PanelHotkey == "Ctrl+Alt+B" && writes == 8, "Ctrl+Alt+letter can also be pressed directly");
        window.SendKeyPress(Key.A, ModifierKeys.Control);
        window.SendTextInput("F9");
        session.Run(() => interval.Focus());
        Check(applied.PanelHotkey == "F9" && writes == 9, "leaving the shortcut field applies a typed F9");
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
        var ready = new HeadsetAudio(true, new(true, DefaultSelection.Other), new(true, DefaultSelection.Other));
        var audio = new AudioCardState(ready);
        var requests = new List<(DeviceGroup, AudioFlow)>();
        var view = session.Run(() => new BatteryView(() => { }, () => { }, _ => { }, _ => { }, (g, f) => requests.Add((g, f))));
        void Update(DeviceGroup[] groups, string theme, bool animate) => session.Run(() =>
        {
            Application.Current.SetTheme(Enum.Parse<ThemeVariant>(theme));
            view.Update(groups, new DateTime(2026, 12, 5, 6, 30, 0, DateTimeKind.Utc), false, theme,
                _ => ReconnectStatus.Idle, animate, _ => audio);
        });
        Update([devices[1]], "Light", false);
        Update([devices[1], devices[0]], "Light", false);
        var window = session.Run(() => Show(view.Root, 416, view.PreferredHeight));
        double TitleY(string title) => session.Run(() => Find<TextBlock>(view.Root).Single(t => t.Text == title).CenterInWindow().Y);
        Check(TitleY(devices[0].Name) < TitleY(devices[1].Name), "late-arriving headset is placed above the existing keyboard");
        double height = view.PreferredHeight;
        Check(session.Run(() => Find<Border>(view.Root).Count(b => b.Bounds.Height == 120 || b.Bounds.Height == 97)) == 2,
            "headset and keyboard cards arrange to 120 and 97 DIP");
        var frame = window.CaptureFrame();
        Save(frame, output, "panel-light");
        foreach (int percent in new[] { 20, 38, 78 })
        {
            Color expected = BatteryColors.Level(percent, "Light");
            Check(ContainsColor(frame, expected), $"Direct2D frame contains the shared {percent}% tray color");
        }
        var mic = session.Run(() => AudioButton(view, "麦克风"));
        var sound = session.Run(() => AudioButton(view, "音频"));
        bool Description(Button button, string text) => session.Run(() => AutomationProperties.GetName(button).Contains(text));
        Check(requests.Count == 0 && Description(mic, "默认输入") && Description(sound, "默认输出") &&
            ContainsColor(frame, new BatteryColors("Light").Audio(true, false).Tint),
            "separate amber input and output buttons without any automatic writes");
        window.SendClick(session.Run(mic.CenterInWindow));
        window.SendClick(session.Run(sound.CenterInWindow));
        Check(requests.SequenceEqual([(devices[0], AudioFlow.Input), (devices[0], AudioFlow.Output)]),
            "each button requests only its own direction on its own device");
        audio = new(ready, Busy: true, Direction: AudioFlow.Input, Working: true);
        Update(devices, "Light", false);
        window.SendClick(session.Run(mic.CenterInWindow));
        Check(requests.Count == 2 && !mic.IsEnabled && !sound.IsEnabled, "no duplicate or concurrent writes while busy");
        audio = new(ready with { Input = new(false) });
        Update(devices, "Light", false);
        Check(mic.IsEnabled && Description(mic, "仅刷新") && sound.IsEnabled, "gray mic can refresh, output stays available");
        Save(window.CaptureFrame(), output, "panel-mic-gray");
        audio = new(new(true, new(false), new(false)));
        Update(devices, "Light", false);
        Check(!sound.IsEnabled && Description(sound, "暂不可用"), "gray audio does not offer a reconnect");
        audio = default;
        Update(devices, "Light", false);
        Check(Description(mic, "未知") && !sound.IsEnabled, "unknown endpoints are labeled explicitly");
        audio = new(ready, Direction: AudioFlow.Input, Feedback: AudioChange.CheckSettings);
        Update(devices, "Dark", false);
        Check(mic.IsEnabled && Description(mic, "请检查") && !Description(sound, "请检查"), "failed recovery identifies only the affected role");
        Save(window.CaptureFrame(), output, "panel-audio-failed");
        audio = new(new(true, new(true, DefaultSelection.Default), new(true, DefaultSelection.Default)));
        Update(devices, "Dark", false);
        session.AdvanceTime(TimeSpan.FromMilliseconds(250));
        var dark = window.CaptureFrame();
        Save(dark, output, "panel-dark");
        Check(!mic.IsEnabled && !sound.IsEnabled && Description(mic, "已是默认输入") && view.PreferredHeight == height &&
            ContainsColor(dark, new BatteryColors("Dark").Audio(true, true).Tint),
            "green confirmed defaults disable both switches without moving the readings");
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

    private static Button AudioButton(BatteryView view, string name) =>
        Find<Button>(view.Root).Single(b => AutomationProperties.GetName(b)?.Contains("，" + name + " ·") == true);

    private static void TestOfflineButtons(HeadlessSession session, string output)
    {
        var group = Group("无线耳机 · 很长的蓝牙设备名称", "000000000001", null, null, null);
        group.ComputerConnected = false;
        var view = session.Run(() => new BatteryView(() => { }, () => { }, _ => { }, _ => { }, (_, _) => { }));
        void Draw(string theme, ReconnectStatus status)
        {
            Application.Current.SetTheme(Enum.Parse<ThemeVariant>(theme));
            view.Update([group], null, false, theme, _ => status, false,
                _ => new AudioCardState(new(false, new(false), new(false))));
        }
        var window = session.Run(() =>
        {
            Draw("Light", ReconnectStatus.Idle);
            return Show(view.Root, 416, view.PreferredHeight);
        });
        double scale = session.Run(() => window.DpiScale);
        foreach (string theme in new[] { "Light", "Dark" })
        foreach (var status in new[] { ReconnectStatus.Idle, ReconnectStatus.Connecting, ReconnectStatus.Failed })
        {
            session.Run(() => Draw(theme, status));
            session.RunJobs();
            Check(session.Run(() =>
            {
                Button Get(string text) => Find<Button>(view.Root).Single(b => b.Content is TextBlock t && t.Text == text);
                var reconnect = Get(status == ReconnectStatus.Connecting ? "连接中…" : "重新连接");
                var remove = Get("删除");
                var caption = (TextBlock)reconnect.Content;
                var mic = AudioButton(view, "麦克风");
                var sound = AudioButton(view, "音频");
                bool Aligned(Button upper, Button lower) => Math.Abs(upper.Bounds.Left - lower.Bounds.Left) * scale <= 1 &&
                    Math.Abs(upper.Bounds.Right - lower.Bounds.Right) * scale <= 1 && upper.Bounds.Bottom < lower.Bounds.Top;
                if (!Aligned(reconnect, mic) || !Aligned(remove, sound))
                    Console.WriteLine($"upper {reconnect.Bounds} / {remove.Bounds} lower {mic.Bounds} / {sound.Bounds}");
                return Aligned(reconnect, mic) && Aligned(remove, sound) && reconnect.IsVisible && remove.IsVisible && reconnect.Bounds.Size == remove.Bounds.Size &&
                    Math.Abs(reconnect.Bounds.Width - 66) * scale <= 1 && Math.Abs(reconnect.Bounds.Height - 28) * scale <= 1 &&
                    reconnect.CenterInWindow().Y == remove.CenterInWindow().Y && reconnect.Bounds.Right <= remove.Bounds.Left &&
                    caption.Bounds.Width + 1 / scale >= caption.DesiredSize.Width &&
                    caption.Bounds.Left >= reconnect.Bounds.Left && caption.Bounds.Right <= reconnect.Bounds.Right &&
                    reconnect.IsEnabled == (status != ReconnectStatus.Connecting) && remove.IsEnabled == reconnect.IsEnabled;
            }), $"offline actions at {scale:P0}, {theme}, {status}: equal bounds, full caption and unchanged availability");
            if (status == ReconnectStatus.Failed)
                Save(window.CaptureFrame(), output, $"offline-buttons-{theme}-{scale * 100:0}");
        }
        group = Group("无线耳机", group.Address, 100, 100, 100);
        var other = Group("键盘", "000000000002", 90);
        session.Run(() => view.Update([group, other], null, false, "Dark", _ => ReconnectStatus.Idle, false,
            _ => new AudioCardState(new(true, new(true, DefaultSelection.Default), new(true, DefaultSelection.Other)))));
        session.RunJobs();
        Check(session.Run(() =>
        {
            var full = Find<Label>(view.Root).Where(l => l.Text == "100%").OrderBy(l => l.Bounds.Left).ToArray();
            return full.Length == 3 && full.All(l => l.Bounds.Width + 1 / scale >= l.DesiredSize.Width) &&
                full[0].Bounds.Right < full[1].Bounds.Left && full[1].Bounds.Right < full[2].Bounds.Left &&
                full[2].Bounds.Right < AudioButton(view, "麦克风").Bounds.Left;
        }), $"three full batteries fit alongside audio with scrolling at {scale:P0}");
        Save(window.CaptureFrame(), output, $"full-batteries-{scale * 100:0}");
        session.Run(window.Close);
    }

    private sealed class ReturningMicrophone : IHeadsetAudio
    {
        internal volatile bool Available;
        internal int Writes;
        public HeadsetAudio Read(string address) => new(true,
            Available ? new(true, DefaultSelection.Other) : new(false), new(true, DefaultSelection.Default));
        public AudioResult Switch(string address, AudioFlow flow)
        {
            Writes++;
            return new(Read(address), AudioChange.Blocked);
        }
    }

    private static void TestAudioSession(HeadlessSession session, string output = null)
    {
        var demo = new DemoSession();
        var headset = demo.Snapshot.Devices[0];
        var sameName = Group(headset.Name, "000000000009", 53);
        sameName.Headset = true;
        var speaker = Group("音箱", "000000000010", 83);
        speaker.Audio = true;
        DeviceGroup[] groups = [headset, sameName, speaker];
        BatteryView view = null;
        AudioPanelSession audio = null;
        void Draw() => view.Update(groups, null, false, "Light", _ => ReconnectStatus.Idle, false, audio.Card);
        var window = session.Run(() =>
        {
            audio = new AudioPanelSession(demo, () => groups, Draw);
            view = new BatteryView(() => { }, () => { }, _ => { }, _ => { }, async (g, f) => await audio.Activate(g, f));
            Draw();
            var panel = Show(view.Root, 416, view.PreferredHeight);
            audio.SetVisible(true);
            return panel;
        });
        bool WaitFor(Func<bool> predicate) => SpinWait.SpinUntil(() => session.Run(predicate), 3000);
        Check(WaitFor(() => audio.Card(headset.Address).Audio.CanSwitch(AudioFlow.Input)), "opening reads the isolated demo on the UI session");
        var buttons = session.Run(() => Find<Button>(view.Root)
            .Where(b => AutomationProperties.GetName(b)?.Contains(" · ") == true).ToArray());
        Check(buttons.Length == 4 && session.Run(() => Find<Border>(view.Root).Count(b => b.Height == 97) == 2),
            "same-name single and multi headsets have independent buttons, speaker has none");
        var mic = buttons.Single(b => AutomationProperties.GetName(b).Contains("默认输入"));
        var sound = buttons.Single(b => AutomationProperties.GetName(b).Contains("默认输出"));
        void Hover(Button button, string label, string action, string file)
        {
            window.SendMouseMove(new Point(6, 6));
            session.AdvanceTime(TimeSpan.FromMilliseconds(350));
            var before = window.CaptureFrame();
            var bounds = session.Run(() => button.Bounds);
            window.SendMouseMove(session.Run(button.CenterInWindow));
            session.AdvanceTime(TimeSpan.FromSeconds(2));
            var after = window.CaptureFrame();
            if (output != null) Save(after, output, file);
            // Headless tooltips render on the owner surface. Only the button may repaint.
            bool outside = false;
            for (int y = 0; y < after.Height && !outside; y++)
                for (int x = 0; x < after.Width && !outside; x++)
                    if (before.GetPixel(x, y) != after.GetPixel(x, y))
                        outside = x < bounds.Left * after.DpiScale - 1 || x > bounds.Right * after.DpiScale + 1 ||
                            y < bounds.Top * after.DpiScale - 1 || y > bounds.Bottom * after.DpiScale + 1;
            Check(!outside && session.Run(() => button.IsMouseOver && button.ToolTip == null &&
                AutomationProperties.GetName(button) == headset.Name + "，" + label + " · " + action),
                $"{file}: two seconds of hover without a popup, accessible name and action intact");
        }
        Hover(mic, "麦克风", "可用，点击设为默认输入", "hover-input");
        Hover(sound, "音频", "可用，点击设为默认输出", "hover-output");
        // The other headset's gray microphone is also in the tab order.
        for (int i = 0; i < buttons.Length && !session.Run(() => mic.IsFocused); i++)
            window.SendKeyPress(Key.Tab);
        Check(session.Run(() => mic.IsFocused), "Tab focuses the headset microphone");
        window.SendKeyPress(Key.Tab);
        Check(session.Run(() => sound.IsFocused), "Tab moves focus to headset audio");
        window.SendKeyPress(Key.Tab, ModifierKeys.Shift);
        Check(session.Run(() => mic.IsFocused), "Shift+Tab returns focus to the microphone");
        window.SendClick(session.Run(mic.CenterInWindow));
        Check(WaitFor(() => !mic.IsEnabled && sound.IsEnabled && audio.Card(headset.Address).Audio.Input.Selection == DefaultSelection.Default &&
            audio.Card(headset.Address).Audio.Output.Selection == DefaultSelection.Other &&
            audio.Card(sameName.Address).Audio.Input.Selection == DefaultSelection.Unknown),
            "clicking the microphone through the async demo changes input alone");
        session.Run(() => { demo.Refresh(); audio.Refresh(); });
        Check(WaitFor(() => mic.IsEnabled && audio.Card(headset.Address).Audio.Input.Available == false),
            "a missing mic becomes a gray refresh button");
        Hover(mic, "麦克风", "暂不可用，点击仅刷新状态", "hover-input-gray");
        window.SendClick(session.Run(mic.CenterInWindow));
        Check(WaitFor(() => !audio.Busy && sound.IsEnabled && audio.Card(headset.Address).Audio.Input.Available == false),
            "gray refresh does not pretend that the microphone recovered");
        window.SendClick(session.Run(sound.CenterInWindow));
        Check(WaitFor(() => !sound.IsEnabled && audio.Card(headset.Address).Audio.Output.Selection == DefaultSelection.Default &&
            audio.Card(headset.Address).Audio.Input.Available == false), "audio switches independently when the headset microphone is unavailable");
        var returning = new ReturningMicrophone();
        session.Run(() =>
        {
            audio.SetVisible(false);
            audio = new AudioPanelSession(returning, () => groups, Draw);
            audio.SetVisible(true);
        });
        Check(WaitFor(() => audio.Card(headset.Address).Audio.Input.Available == false), "gray microphone before recovery");
        returning.Available = true;
        window.SendClick(session.Run(mic.CenterInWindow));
        Check(WaitFor(() => !audio.Busy && mic.IsEnabled && audio.Card(headset.Address).Audio.CanSwitch(AudioFlow.Input)) &&
            returning.Writes == 0, "a returning microphone turns amber on refresh without selecting it");
        session.Run(() => { audio.SetVisible(false); window.Close(); });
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
