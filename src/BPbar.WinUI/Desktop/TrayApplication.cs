// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace BPbar.WinUI;

internal sealed class TrayApplication : IDisposable
{
    private readonly DispatcherQueue dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly BatteryMonitor monitor;
    private readonly DispatcherQueueTimer poll, connections;
    private readonly TrayIcons icons;
    private readonly BatteryWindow panel;
    private readonly TrayMenuWindow trayMenu;
    private readonly EventWaitHandle showSignal, settingsSignal;
    private readonly RegisteredWaitHandle showWait, settingsWait;
    private SettingsWindow settingsWindow;
    private bool exiting;

    public TrayApplication(bool background, bool openSettings)
    {
        Settings settings = JsonFiles.ReadSettings();
        settings.Normalize();
        monitor = new BatteryMonitor(settings, JsonFiles.SaveSettings, JsonFiles.SaveSnapshot);
        try { Startup.MigrateLegacy(); }
        catch (Exception e) { Files.Log("startup migration: " + e.Message); }

        var batteryView = new BatteryView(monitor.Refresh, ShowSettings, monitor.ReconnectDevice, RemoveDevice);
        panel = new BatteryWindow(batteryView, CreateMenu());
        trayMenu = new TrayMenuWindow(CreateMenu());
        icons = new TrayIcons(ShowPanel, ShowMenu);
        poll = dispatcher.CreateTimer();
        poll.Interval = TimeSpan.FromSeconds(settings.PollSeconds);
        poll.Tick += (_, _) => monitor.Refresh();
        connections = dispatcher.CreateTimer();
        connections.Interval = TimeSpan.FromSeconds(2);
        connections.Tick += (_, _) => monitor.CheckConnections();
        monitor.RefreshStarted += OnRefreshStarted;
        monitor.RefreshCompleted += OnRefreshCompleted;
        monitor.ReconnectStatusChanged += UpdatePanel;
        panel.DisplayStateChanged += state =>
        {
            monitor.SetReconnectPanelVisible(state == PanelDisplayState.Visible);
            if (state == PanelDisplayState.Preparing) UpdatePanel();
        };

        showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, DesktopEntry.ShowSignal);
        settingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, DesktopEntry.SettingsSignal);
        showWait = ThreadPool.RegisterWaitForSingleObject(showSignal, (_, _) => Dispatch(ShowPanel), null, -1, false);
        settingsWait = ThreadPool.RegisterWaitForSingleObject(settingsSignal, (_, _) => Dispatch(ShowSettings), null, -1, false);
        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;

        Render();
        connections.Start();
        if (openSettings) ShowSettings();
        else if (!background) ShowPanel();
        monitor.Start();
        dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (exiting) return;
            try { panel.WarmUp(Forms.Cursor.Position); }
            catch (Exception e) { Files.Log("panel warm-up: " + e.Message); }
        });
    }

    private TrayMenu CreateMenu() => new(ShowPanel, monitor.Refresh, ShowSettings, OpenFolder, Exit);

    private static void OpenFolder()
    {
        var start = new ProcessStartInfo("explorer.exe");
        start.ArgumentList.Add(Files.AppDir);
        Process.Start(start)?.Dispose();
    }

    private void ShowPanel()
    {
        trayMenu.Hide();
        panel.ShowAtTray(Forms.Cursor.Position);
    }

    private void ShowMenu()
    {
        var position = Forms.Cursor.Position;
        panel.Hide();
        trayMenu.ShowAt(position, monitor.Settings.Theme);
    }

    private void ShowSettings()
    {
        trayMenu.Hide();
        if (settingsWindow != null)
        {
            settingsWindow.ShowExisting();
            return;
        }

        settingsWindow = new SettingsWindow(monitor.Settings, ApplySettings, Startup.Enabled, ApplyStartup);
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        panel.PreviewWith(settingsWindow);
        settingsWindow.ShowAtCenter();
    }

    private void OnRefreshStarted()
    {
        poll.Stop();
        panel.CanRefresh = trayMenu.CanRefresh = false;
        UpdatePanel();
    }

    private void OnRefreshCompleted(bool refreshPending)
    {
        panel.CanRefresh = trayMenu.CanRefresh = true;
        Render();
        if (!refreshPending) poll.Start();
    }

    private string ApplySettings(Settings next)
    {
        Settings previous = monitor.Settings;
        string error = monitor.ApplySettings(next);
        if (error != null || ReferenceEquals(previous, monitor.Settings)) return error;

        if (next.PollSeconds != previous.PollSeconds)
        {
            bool running = poll.IsRunning;
            poll.Stop();
            poll.Interval = TimeSpan.FromSeconds(next.PollSeconds);
            if (running) poll.Start();
        }
        if (next.Theme != previous.Theme || next.HideDisconnected != previous.HideDisconnected ||
            next.SeparateIcons != previous.SeparateIcons) Render();
        return null;
    }

    private static string ApplyStartup(bool enabled)
    {
        try
        {
            if (Startup.Enabled != enabled) Startup.Set(enabled);
            return null;
        }
        catch (Exception e)
        {
            Files.Log("apply startup: " + e);
            return "无法更新登录后启动：" + e.Message;
        }
    }

    private void RemoveDevice(DeviceGroup group)
    {
        if (monitor.RemoveDevice(group, out string error)) Render();
        else if (error != null) panel.ShowError(error);
    }

    private void UpdatePanel()
    {
        bool preparingToShow = panel.DisplayState == PanelDisplayState.Preparing;
        panel.Update(monitor.Snapshot, monitor.IsRefreshing, monitor.Settings,
            address => monitor.GetReconnectDisplayStatus(address, preparingToShow));
    }

    private void Render()
    {
        icons.Render(monitor.Snapshot, monitor.Settings, Palette.For(monitor.Settings.Theme));
        UpdatePanel();
    }

    private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs args) =>
        Dispatch(() =>
        {
            Render();
            settingsWindow?.UpdateCaption();
        });

    private void Dispatch(Action action) => dispatcher.TryEnqueue(() =>
    {
        if (!exiting) action();
    });

    private void Exit()
    {
        Dispose();
        Application.Current.Exit();
    }

    public void Dispose()
    {
        if (exiting) return;
        exiting = true;
        SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        poll.Stop();
        connections.Stop();
        showWait.Unregister(null);
        settingsWait.Unregister(null);
        showSignal.Dispose();
        settingsSignal.Dispose();
        icons.Dispose();
        settingsWindow?.Close();
        monitor.Dispose();
        trayMenu.Hide();
        panel.Hide();
        trayMenu.Close();
        panel.Close();
    }
}
