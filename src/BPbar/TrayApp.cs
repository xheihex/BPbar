// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BPbar
{
    // WPF owns the UI dispatcher and timers. WinForms is used only for NotifyIcon.
    internal sealed class TrayApp : IDisposable
    {
        private readonly BatteryMonitor monitor;
        private readonly TrayIcons icons;
        private readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer timer,connectionTimer;
        private readonly ContextMenu menu=TrayMenu.Create();
        private readonly MenuItem refreshItem;
        private BatteryPopup popup;
        private SettingsWindow settingsWindow;
        private bool exiting;
        private readonly EventWaitHandle showSignal,settingsSignal;
        private readonly RegisteredWaitHandle showWait,settingsWait;

        public TrayApp(bool background,bool openSettings)
        {
            Settings settings = JsonFiles.ReadSettings() ?? new Settings();
            settings.Normalize();
            monitor = new BatteryMonitor(settings, JsonFiles.SaveSettings, JsonFiles.SaveSnapshot);
            try { Startup.MigrateLegacy(); } catch(Exception e) { Files.Log("startup migration: "+e.Message); }
            AddMenu("显示电量面板",ShowPopup);
            refreshItem=AddMenu("立即刷新",monitor.Refresh);
            AddMenu("设置",ShowSettings);
            menu.Items.Add(new Separator());
            AddMenu("打开程序文件夹",()=>Process.Start("explorer.exe",Files.AppDir));
            menu.Items.Add(new Separator());
            AddMenu("退出",()=>Application.Current.Shutdown());
            icons=new TrayIcons(()=> { menu.IsOpen=false; ShowPopup(); },ShowMenu);
            timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(settings.PollSeconds) };
            timer.Tick+=(s,e)=>monitor.Refresh();
            connectionTimer=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromSeconds(2) };
            connectionTimer.Tick+=(s,e)=>monitor.CheckConnections();
            monitor.RefreshStarted += OnRefreshStarted;
            monitor.RefreshCompleted += OnRefreshCompleted;
            monitor.ReconnectStatusChanged += UpdatePopup;
            SystemEvents.UserPreferenceChanged+=PreferenceChanged;
            showSignal=new EventWaitHandle(false,EventResetMode.AutoReset,DesktopEntry.ShowSignal);
            settingsSignal=new EventWaitHandle(false,EventResetMode.AutoReset,DesktopEntry.SettingsSignal);
            showWait=ThreadPool.RegisterWaitForSingleObject(showSignal,(s,t)=>Dispatch(ShowPopup),null,-1,false);
            settingsWait=ThreadPool.RegisterWaitForSingleObject(settingsSignal,(s,t)=>Dispatch(ShowSettings),null,-1,false);
            Render(); connectionTimer.Start();
            if(openSettings) ShowSettings(); else if(!background) ShowPopup();
            monitor.Start();
        }

        private void OnRefreshStarted()
        {
            timer.Stop();
            refreshItem.IsEnabled = false;
            UpdatePopup();
        }

        private void OnRefreshCompleted(bool refreshPending)
        {
            refreshItem.IsEnabled = true;
            Render();
            if (!refreshPending) timer.Start();
        }

        private MenuItem AddMenu(string text,Action action)
        { return TrayMenu.AddCommand(menu,text,action); }
        private void Dispatch(Action action)
        { if(!exiting && !dispatcher.HasShutdownStarted) dispatcher.BeginInvoke((Action)(()=> { if(!exiting) action(); })); }
        private void PreferenceChanged(object sender,UserPreferenceChangedEventArgs e)
        { Dispatch(()=> { Render(); if(settingsWindow!=null && !settingsWindow.IsDisposed) settingsWindow.ApplyTheme(); }); }
        private void ShowPopup()
        {
            if(popup==null || popup.IsDisposed)
            {
                popup = new BatteryPopup(monitor.Refresh, ShowSettings, RemoveDevice, monitor.ReconnectDevice);
                popup.ContextMenu = menu;
                popup.IsVisibleChanged += (s,e) => monitor.SetReconnectPanelVisible((bool)e.NewValue);
            }
            monitor.SetReconnectPanelVisible(true);
            UpdatePopup(); popup.ShowAtTray();
        }
        private void ShowMenu()
        {
            if(popup!=null) popup.Hide();
            TrayMenu.Apply(menu,Palette.For(monitor.Settings.Theme));
            TrayMenu.OpenAtCursor(menu);
        }
        private void ShowSettings()
        {
            if(popup!=null) popup.Hide();
            menu.IsOpen=false;
            if(settingsWindow==null || settingsWindow.IsDisposed)
            {
                settingsWindow=new SettingsWindow(monitor.Settings,ApplySettings,Startup.Enabled,ApplyStartup);
                settingsWindow.Show();
            }
            settingsWindow.WindowState=WindowState.Normal;
            settingsWindow.Activate();
        }
        private string ApplySettings(Settings next)
        {
            Settings previous = monitor.Settings;
            string error = monitor.ApplySettings(next);
            if (error != null || ReferenceEquals(previous, monitor.Settings)) return error;

            if (next.PollSeconds != previous.PollSeconds)
            {
                bool running = timer.IsEnabled;
                timer.Stop();
                timer.Interval = TimeSpan.FromSeconds(next.PollSeconds);
                if (running) timer.Start();
            }
            if (next.Theme != previous.Theme || next.HideDisconnected != previous.HideDisconnected
                || next.SeparateIcons != previous.SeparateIcons) Render();
            return null;
        }
        private static string ApplyStartup(bool enabled)
        {
            try
            {
                if(Startup.Enabled!=enabled) Startup.Set(enabled);
                return null;
            }
            catch(Exception e) { Files.Log("apply startup: "+e); return "无法更新登录后启动："+e.Message; }
        }
        private void RemoveDevice(DeviceGroup requested)
        {
            string error;
            if (monitor.RemoveDevice(requested, out error)) Render();
            else if (error != null) MessageBox.Show(error, "BPbar");
        }

        private void UpdatePopup()
        {
            if(popup!=null && !popup.IsDisposed)
                popup.UpdateValues(monitor.Snapshot, monitor.IsRefreshing, monitor.Settings, monitor.GetReconnectDisplayStatus);
        }

        private void Render()
        {
            Palette palette=Palette.For(monitor.Settings.Theme);
            TrayMenu.Apply(menu,palette);
            icons.Render(monitor.Snapshot,monitor.Settings,palette);
            UpdatePopup();
        }
        public void Dispose()
        {
            if(exiting) return; exiting=true;
            monitor.Dispose();
            SystemEvents.UserPreferenceChanged-=PreferenceChanged; timer.Stop(); connectionTimer.Stop();
            showWait.Unregister(null); settingsWait.Unregister(null); showSignal.Dispose(); settingsSignal.Dispose();
            menu.IsOpen=false;
            if(popup!=null && !popup.IsDisposed) { popup.AllowExit=true; popup.Close(); }
            if(settingsWindow!=null && !settingsWindow.IsDisposed) settingsWindow.Close();
            icons.Dispose();
        }
    }
}
