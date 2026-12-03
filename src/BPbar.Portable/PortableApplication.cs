// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.Threading;

namespace BPbar.Portable;

internal sealed class PortableApplication : IDisposable
{
    private static readonly TimeSpan ConnectionInterval = TimeSpan.FromSeconds(2);

    private readonly BatteryMonitor monitor;
    private readonly PortableWindow window;
    private readonly Timer poll;
    private readonly Timer connections;
    private bool disposed;

    internal PortableApplication()
    {
        Settings settings = PortableJson.ReadSettings();
        settings.Normalize();
        monitor = new BatteryMonitor(settings, PortableJson.SaveSettings, static _ => { });
        window = new PortableWindow(monitor.Refresh, monitor.ReconnectDevice, RemoveDevice, ApplySettings,
            PortableStartup.IsEnabled, PortableStartup.SetEnabled, OpenFolder, Exit);
        poll = new Timer(_ => Post(monitor.Refresh));
        connections = new Timer(_ => Post(CheckConnections));

        monitor.RefreshStarted += RefreshStarted;
        monitor.RefreshCompleted += RefreshCompleted;
        monitor.ReconnectStatusChanged += Render;
        window.PanelVisibilityChanged += visible =>
        {
            monitor.SetReconnectPanelVisible(visible);
            if (visible) Render();
        };
    }

    internal void Run(bool background, bool openSettings, EventWaitHandle show, EventWaitHandle settings)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new WindowContext(window));
        var showWait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => Post(window.ShowPanel), null, Timeout.Infinite, false);
        var settingsWait = ThreadPool.RegisterWaitForSingleObject(settings, (_, _) => Post(window.ShowSettings), null, Timeout.Infinite, false);
        try
        {
            Render();
            if (openSettings) window.ShowSettings();
            else if (!background) window.ShowPanel();
            monitor.Start();
            connections.Change(ConnectionInterval, Timeout.InfiniteTimeSpan);
            window.Run();
        }
        finally
        {
            showWait.Unregister(null);
            settingsWait.Unregister(null);
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private void Post(Action action) => window.Post(() =>
    {
        if (!disposed) action();
    });

    private void CheckConnections()
    {
        monitor.CheckConnections();
        connections.Change(ConnectionInterval, Timeout.InfiniteTimeSpan);
    }

    private void SchedulePoll() => poll.Change(TimeSpan.FromSeconds(monitor.Settings.PollSeconds), Timeout.InfiniteTimeSpan);

    private void RefreshStarted()
    {
        poll.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        Render();
    }

    private void RefreshCompleted(bool refreshPending)
    {
        Render();
        if (!refreshPending) SchedulePoll();
    }

    private string ApplySettings(Settings next)
    {
        Settings previous = monitor.Settings;
        string error = monitor.ApplySettings(next);
        if (error != null || ReferenceEquals(previous, monitor.Settings)) return error;
        if (!monitor.IsRefreshing && previous.PollSeconds != next.PollSeconds) SchedulePoll();
        Render();
        return null;
    }

    private void RemoveDevice(DeviceGroup group)
    {
        if (monitor.RemoveDevice(group, out string error)) Render();
        else if (error != null) window.ShowError(error);
    }

    private void Render()
    {
        Snapshot current = monitor.Snapshot;
        Settings settings = monitor.Settings;
        string status = current == null ? "等待首次读取" : current.CheckedUtc.ToLocalTime().ToString("HH:mm:ss") + " 更新";
        window.Update(settings, DisplayModel.VisibleGroups(current, settings), DisplayModel.CachedGroups(current, settings), status, !monitor.IsRefreshing,
            monitor.GetReconnectDisplayStatus);
    }

    private void OpenFolder()
    {
        try
        {
            var start = new ProcessStartInfo("explorer.exe");
            start.ArgumentList.Add(Files.AppDir);
            Process.Start(start)?.Dispose();
        }
        catch (Exception error) { window.ShowError("无法打开程序文件夹：" + error.Message); }
    }

    private void Exit() => window.Close();

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        poll.Dispose();
        connections.Dispose();
        monitor.Dispose();
        window.Dispose();
    }

    private sealed class WindowContext(PortableWindow window) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object state) => window.Post(() => callback(state));
    }
}
