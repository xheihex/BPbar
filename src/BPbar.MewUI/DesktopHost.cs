// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace BPbar.MewUI;

internal sealed class DesktopHost : IDisposable
{
    private readonly BatteryMonitor monitor;
    private readonly DemoSession demo;
    private readonly BatteryView batteryView;
    private readonly AudioPanelSession audio;
    private readonly TrayPresenter tray;
    private readonly PanelHost panel;
    private PanelHotkey hotkey;
    private string hotkeyError;
    private readonly DispatcherTimer poll, connections;
    private readonly IconSource icon = IconSource.FromResource<DesktopHost>("BPbar.app.ico");
    private readonly Command refresh = new("bpbar.refresh", "立即刷新"),
        configure = new("bpbar.settings", "设置"), folder = new("bpbar.folder", "打开程序文件夹"), exit = new("bpbar.exit", "退出");
    private Window settingsWindow;
    private SettingsView settingsView;
    private RegisteredWaitHandle showWait, settingsWait;
    private DispatcherTimer smokeTimer;
    private bool disposed, exitAfterSwitch;

    private Settings Current => demo?.Settings ?? monitor.Settings;
    private Snapshot Snapshot => demo?.Snapshot ?? monitor.Snapshot;
    internal bool SmokePassed { get; private set; }

    internal DesktopHost(bool useDemo)
    {
        if (useDemo) demo = new DemoSession();
        else
        {
            var preferences = JsonFiles.ReadSettings();
            preferences.Normalize();
            monitor = new BatteryMonitor(preferences, JsonFiles.SaveSettings, JsonFiles.SaveSnapshot);
        }
        ApplyTheme();
        audio = new AudioPanelSession(useDemo ? demo : new AudioRouting(() => new WindowsAudio()),
            () => DisplayModel.VisibleGroups(Snapshot, Current), RenderPanel);
        batteryView = new BatteryView(Refresh, ShowSettings, Reconnect, Remove, SwitchAudio);
        panel = new PanelHost(batteryView, CreateMenu(), RenderPanel, visible =>
        {
            if (demo != null) demo.Feedback.SetPanelVisible(visible);
            else monitor.SetReconnectPanelVisible(visible);
            audio.SetVisible(visible);
        });
        tray = new TrayPresenter(CreateMenu, OpenPanel);
        poll = new DispatcherTimer(TimeSpan.FromSeconds(Current.PollSeconds));
        connections = new DispatcherTimer(TimeSpan.FromSeconds(2));
        if (monitor != null)
        {
            poll.Tick += monitor.Refresh;
            connections.Tick += monitor.CheckConnections;
            connections.Tick += audio.Refresh;
            monitor.RefreshStarted += () => { poll.Stop(); Render(); };
            monitor.RefreshCompleted += pending => { Render(); audio.Refresh(); if (!pending) poll.Start(); };
            monitor.ReconnectStatusChanged += Render;
        }
        Application.Current.ThemeChanged += OnThemeChanged;
    }

    internal void Start(EventWaitHandle showEvent, EventWaitHandle settingsEvent, bool background, bool openSettings, bool smoke)
    {
        var commands = Application.Current.Commands;
        var dispatcher = Application.Current.Dispatcher;
        // Complete menu dismissal before transferring focus or closing its owner.
        commands.Register(refresh, () => dispatcher.BeginInvoke(Refresh), () => monitor?.IsRefreshing != true);
        commands.Register(configure, () => dispatcher.BeginInvoke(ShowSettings));
        commands.Register(folder, () => dispatcher.BeginInvoke(OpenFolder));
        commands.Register(exit, () => dispatcher.BeginInvoke(Exit));
        showWait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => dispatcher.BeginInvoke(() => { if (!disposed) ShowPanel(); }), null, -1, false);
        settingsWait = ThreadPool.RegisterWaitForSingleObject(settingsEvent, (_, _) => dispatcher.BeginInvoke(() => { if (!disposed) ShowSettings(); }), null, -1, false);

        Render();
        if (demo == null)
        {
            hotkey = panel.BindHotkey();
            hotkeyError = hotkey.Change(Current.PanelHotkey, () => null);
            if (hotkeyError != null) Render();
        }
        if (openSettings) ShowSettings();
        else if (!background && !smoke) ShowPanel();
        else panel.Warm();
        monitor?.Start();
        if (monitor != null) connections.Start();
        if (smoke) StartSmoke();
    }

    private ContextMenu CreateMenu()
    {
        var menu = new ContextMenu { MinWidth = 284, ItemHeight = 36 };
        menu.AddItem(refresh); menu.AddItem(configure);
        menu.AddSeparator(); menu.AddItem(folder); menu.AddSeparator(); menu.AddItem(exit);
        return menu;
    }

    private void OpenPanel(DesktopNative.PixelPoint point) => panel.Show(point);
    private void ShowPanel() => OpenPanel(DesktopNative.Cursor);
    private static void OpenFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Files.AppDir) { UseShellExecute = true, Verb = "open" })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            DesktopNative.ShowError("无法打开程序文件夹：" + e.Message);
        }
    }

    private void Refresh()
    {
        if (demo == null) monitor.Refresh();
        else { demo.Refresh(); Render(); }
        audio.Refresh();
    }

    private async void SwitchAudio(DeviceGroup group, AudioFlow flow)
    {
        await audio.Activate(group, flow);
        if (exitAfterSwitch && !disposed) Exit();
    }

    private void Reconnect(DeviceGroup group)
    {
        if (demo == null) monitor.ReconnectDevice(group);
        else { demo.Feedback.SetStatus(group.Address, ReconnectStatus.Failed); Render(); }
    }

    private void Remove(DeviceGroup group)
    {
        if (demo != null) { demo.Remove(group); Render(); return; }
        if (monitor.RemoveDevice(group, out string error)) Render();
        else if (error != null) DesktopNative.ShowError(error);
    }

    private void RenderPanel() => batteryView.Update(DisplayModel.VisibleGroups(Snapshot, Current),
        Snapshot?.CheckedUtc, monitor?.IsRefreshing == true, Current.Theme, address => demo != null
            ? demo.Feedback.GetDisplayStatus(address, panel.Preparing)
            : monitor.GetReconnectDisplayStatus(address, panel.Preparing), panel.Visible, audio.Card);

    private void Render()
    {
        if (disposed) return;
        RenderPanel();
        tray.Render(DisplayModel.VisibleGroups(Snapshot, Current), DisplayModel.CachedGroups(Snapshot, Current), Current,
            hotkeyError != null);
    }

    private void ApplyTheme() => Application.Current.SetTheme(Current.Theme switch
    {
        "Dark" => ThemeVariant.Dark, "Light" => ThemeVariant.Light, _ => ThemeVariant.System
    });

    private void OnThemeChanged(Theme previous, Theme next)
    {
        Render();
        settingsView?.ApplyTheme(Current.Theme);
    }

    private string ApplySettings(Settings next)
    {
        var old = Current;
        bool unchanged = old.HasSamePreferences(next);
        // Enter on a failed startup binding retries it. Unrelated edits must still save.
        if (unchanged && hotkeyError == null) return null;
        bool rebind = unchanged || old.PanelHotkey != next.PanelHotkey;
        if (demo == null)
        {
            string error = rebind ? hotkey.Change(next.PanelHotkey, () => monitor.ApplySettings(next))
                : monitor.ApplySettings(next);
            if (error != null) return error;
            if (rebind) hotkeyError = null;
        }
        else { next.Devices = old.Devices; demo.Settings = next; }
        if (old.PollSeconds != Current.PollSeconds) poll.Interval = TimeSpan.FromSeconds(Current.PollSeconds);
        if (old.Theme != Current.Theme) ApplyTheme();
        Render();
        return null;
    }

    private void ShowSettings()
    {
        if (settingsWindow != null)
        {
            if (settingsWindow.WindowState == WindowState.Minimized) settingsWindow.Restore();
            settingsWindow.Activate();
            return;
        }
        settingsView = new SettingsView(Current, ApplySettings, demo?.Login ?? DesktopNative.LoginEnabled(), enabled =>
        {
            if (demo == null) return DesktopNative.SetLogin(enabled);
            demo.Login = enabled;
            return null;
        }, hotkeyError);
        var window = settingsWindow = new Window
        {
            Title = "BPbar · 设置", Icon = icon, CanMaximize = false,
            Padding = Thickness.Zero, WindowSize = SettingsView.ClientSize, Content = settingsView.Root
        };
        var activation = new DispatcherTimer(TimeSpan.FromMilliseconds(80));
        int attempts = 0;
        void CheckForeground()
        {
            if (disposed || window != settingsWindow) return;
            if (window.WindowState != WindowState.Minimized && DesktopNative.HasForeground(window))
            {
                activation.Stop();
                if (!panel.Preview)
                    panel.Show(DesktopNative.Center(window), window);
            }
            else if (--attempts <= 0) activation.Stop();
        }
        void Preview()
        {
            // Windows can grant the foreground after the activation message. Retry
            // only during the handoff, and check the actual owner before showing.
            attempts = 24;
            activation.Start();
            Application.Current.Dispatcher.BeginInvoke(CheckForeground);
        }
        activation.Tick += CheckForeground;
        window.Activated += Preview;
        window.PreviewMouseDown += _ => { if (!panel.Visible && !panel.Preparing) Preview(); };
        window.WindowStateChanged += state =>
        {
            if (state == WindowState.Minimized && panel.Preview) panel.Hide();
        };
        window.NativeMessage += message =>
        {
            if (message is not Win32NativeMessageEventArgs native) return;
            if (native.Msg == 0x0003) panel.ReanchorPreview(window);
            if (native.Msg == 0x001C && native.WParam != 0) Preview(); // WM_ACTIVATEAPP
        };
        window.ClientSizeChanged += _ => panel.ReanchorPreview(window);
        window.KeyDown += e =>
        {
            if (!e.Handled && e.Key == Key.Escape && !settingsView.IsChoiceOpen) { e.Handled = true; window.Close(); }
        };
        window.Closing += _ => settingsView.FlushEdits();
        window.Closed += () =>
        {
            activation.Dispose();
            if (panel.Preview) panel.Hide();
            settingsWindow = null; settingsView = null;
        };
        window.Show();
        Preview();
    }

    // Each phase observes a delivered frame or a realized native window. A missing event fails the run.
    private void StartSmoke()
    {
        int phase = -2, lastPhase = -3, ticks = 0;
        smokeTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(150));
        smokeTimer.Tick += () =>
        {
            if (phase != lastPhase)
            {
                lastPhase = phase;
                Console.Error.WriteLine($"smoke phase {phase}: panel visible={panel.Visible}, preparing={panel.Preparing}, settings HWND={settingsWindow?.Handle}, visible={DesktopNative.IsVisible(settingsWindow)}, active={settingsWindow?.IsActive}");
            }
            if (++ticks > 55)
            {
                Console.Error.WriteLine($"smoke timed out at phase {phase}: visible={panel.Visible}, preparing={panel.Preparing}");
                Exit();
                return;
            }
            switch (phase)
            {
                // Exercise the actual hotkey handler without registering a global key in demo mode.
                case -2 when ticks >= 3:
                    panel.ToggleFromHotkey();
                    if (!panel.Preparing) { Exit(); return; }
                    panel.ToggleFromHotkey();
                    phase++; break;
                case -1 when !panel.Visible && !panel.Preparing:
                    Console.Error.WriteLine("smoke hotkey: pending opening cancelled");
                    OpenPanel(DesktopNative.TrayAnchor); phase++; break;
                case 0 when panel.Visible && audio.Card(Snapshot.Devices[0].Address).Audio.CanSwitch(AudioFlow.Input)
                    && audio.Card(Snapshot.Devices[0].Address).Audio.CanSwitch(AudioFlow.Output):
                    Console.Error.WriteLine("smoke demo audio: input and output ready");
                    OpenPanel(DesktopNative.TrayAnchor);
                    if (!panel.Visible) { Exit(); return; }
                    panel.ToggleFromHotkey(); phase++; break;
                case 1 when !panel.Visible && !panel.Preparing:
                    Console.Error.WriteLine("smoke hotkey: tray-opened panel hidden");
                    panel.ToggleFromHotkey(); phase++; break;
                case 2 when panel.Visible:
                    Console.Error.WriteLine("smoke hotkey: panel reopened");
                    Refresh(); ShowSettings(); phase++; break;
                case 3 when DesktopNative.IsVisible(settingsWindow) &&
                    (!DesktopNative.HasForeground(settingsWindow) || (panel.Visible && panel.Preview)):
                    Console.Error.WriteLine($"smoke settings foreground={DesktopNative.HasForeground(settingsWindow)}, preview={panel.Visible && panel.Preview}");
                    var preferences = Current.Copy();
                    preferences.Theme = "Dark";
                    preferences.SeparateIcons = true;
                    ApplySettings(preferences);
                    settingsWindow.Close(); phase++; break;
                case 4:
                    Refresh(); Refresh(); ShowPanel(); phase++; break;
                case 5 when panel.Visible:
                    SmokePassed = DisplayModel.VisibleGroups(Snapshot, Current).Length == 0;
                    Console.Error.WriteLine($"smoke empty state: {SmokePassed}");
                    Exit(); break;
            }
        };
        smokeTimer.Start();
    }

    private void Exit()
    {
        // Do not interrupt a partially applied change or its recovery.
        if (audio.Busy) { exitAfterSwitch = true; return; }
        Dispose();
        Application.Shutdown();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (Application.IsRunning) Application.Current.ThemeChanged -= OnThemeChanged;
        showWait?.Unregister(null);
        settingsWait?.Unregister(null);
        smokeTimer?.Dispose();
        connections.Dispose();
        poll.Dispose();
        monitor?.Dispose();
        if (Application.IsRunning) settingsWindow?.Close();
        hotkey?.Dispose();
        tray.Dispose();
        panel.Dispose();
    }
}
