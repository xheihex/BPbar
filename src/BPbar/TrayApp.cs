// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Win32;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;

namespace BPbar
{
    // WPF owns the single UI dispatcher. WinForms is used only for NotifyIcon.
    internal sealed class TrayApp : IDisposable
    {
        private Settings settings;
        private Snapshot snapshot;
        private readonly Forms.NotifyIcon[] icons=new Forms.NotifyIcon[2];
        private readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer timer,connectionTimer;
        private readonly BluetoothLinkState earbudLink=new BluetoothLinkState();
        private readonly BluetoothLinkState keyboardLink=new BluetoothLinkState();
        private readonly Dictionary<string,ReconnectStatus> reconnectStates=new Dictionary<string,ReconnectStatus>(StringComparer.OrdinalIgnoreCase);
        private readonly CancellationTokenSource reconnectCancellation=new CancellationTokenSource();
        private int reconnectRevision;
        private readonly ContextMenu menu=TrayMenu.Create();
        private readonly MenuItem refreshItem;
        private BatteryPopup popup;
        private SettingsWindow settingsWindow;
        private bool busy,exiting,checkingConnections,connectionRefreshPending,resetEarbudBackoff;
        private readonly EventWaitHandle showSignal,settingsSignal;
        private readonly RegisteredWaitHandle showWait,settingsWait;

        public TrayApp(bool background,bool openSettings)
        {
            try { settings=Files.Json.Deserialize<Settings>(File.ReadAllText(Files.SettingsFile)); } catch { settings=new Settings(); }
            if(settings==null) settings=new Settings(); settings.Normalize();
            try { Startup.MigrateLegacy(); } catch(Exception e) { Files.Log("startup migration: "+e.Message); }
            AddMenu("显示电量面板",ShowPopup);
            refreshItem=AddMenu("立即刷新",Refresh);
            AddMenu("设置",ShowSettings);
            menu.Items.Add(new Separator());
            AddMenu("打开程序文件夹",()=>Process.Start("explorer.exe",Files.AppDir));
            menu.Items.Add(new Separator());
            AddMenu("退出",()=>Application.Current.Shutdown());
            for(int i=0;i<icons.Length;i++)
            {
                icons[i]=new Forms.NotifyIcon { Text="BPbar · 正在读取" };
                icons[i].MouseClick+=(s,e)=>
                {
                    if(e.Button==Forms.MouseButtons.Left) { menu.IsOpen=false; ShowPopup(); }
                    else if(e.Button==Forms.MouseButtons.Right) ShowMenu();
                };
            }
            timer=new DispatcherTimer { Interval=TimeSpan.FromSeconds(settings.PollSeconds) };
            timer.Tick+=(s,e)=>Refresh();
            connectionTimer=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromSeconds(2) };
            connectionTimer.Tick+=(s,e)=>CheckConnections();
            SystemEvents.UserPreferenceChanged+=PreferenceChanged;
            showSignal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\FreeClipBattery-Show");
            settingsSignal=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\FreeClipBattery-Settings");
            showWait=ThreadPool.RegisterWaitForSingleObject(showSignal,(s,t)=>Dispatch(ShowPopup),null,-1,false);
            settingsWait=ThreadPool.RegisterWaitForSingleObject(settingsSignal,(s,t)=>Dispatch(ShowSettings),null,-1,false);
            Render(); connectionTimer.Start();
            if(openSettings) ShowSettings(); else if(!background) ShowPopup();
            earbudLink.ScheduleBatteryRead(); keyboardLink.ScheduleBatteryRead();
            CheckConnections();
            Refresh();
        }
        private MenuItem AddMenu(string text,Action action)
        { return TrayMenu.AddCommand(menu,text,action); }
        private void Dispatch(Action action)
        { if(!exiting && !dispatcher.HasShutdownStarted) dispatcher.BeginInvoke((Action)(()=> { if(!exiting) action(); })); }
        private void PreferenceChanged(object sender,UserPreferenceChangedEventArgs e)
        { Dispatch(()=> { Render(); if(settingsWindow!=null && !settingsWindow.IsDisposed) settingsWindow.ApplyTheme(); }); }
        private void ShowPopup()
        {
            if(popup==null || popup.IsDisposed) { popup=new BatteryPopup(Refresh,ShowSettings,RemoveDevice,ReconnectDevice); popup.ContextMenu=menu; }
            UpdatePopup(); popup.ShowAtTray();
        }
        private void ShowMenu()
        {
            if(popup!=null) popup.Hide();
            TrayMenu.Apply(menu,Palette.For(settings.Theme));
            TrayMenu.OpenAtCursor(menu);
        }
        private void ShowSettings()
        {
            if(popup!=null) popup.Hide();
            menu.IsOpen=false;
            if(settingsWindow==null || settingsWindow.IsDisposed)
            {
                settingsWindow=new SettingsWindow(settings,ApplySettings,Startup.Enabled,ApplyStartup);
                settingsWindow.Show();
            }
            settingsWindow.WindowState=WindowState.Normal;
            settingsWindow.Activate();
        }
        private string ApplySettings(Settings next)
        {
            if(settings.HasSamePreferences(next)) return null;
            next.EarbudAddress=settings.EarbudAddress; next.KeyboardAddress=settings.KeyboardAddress;
            next.RemovedDeviceAddresses=settings.RemovedDeviceAddresses;
            try { Files.Save(Files.SettingsFile,next); }
            catch(Exception e) { Files.Log("apply settings: "+e); return "无法应用设置："+e.Message; }

            bool updateInterval=next.PollSeconds!=settings.PollSeconds;
            bool updateDisplay=next.Theme!=settings.Theme || next.HideDisconnected!=settings.HideDisconnected
                || next.SeparateIcons!=settings.SeparateIcons;
            settings=next;
            if(updateInterval)
            {
                bool running=timer.IsEnabled;
                timer.Stop();
                timer.Interval=TimeSpan.FromSeconds(settings.PollSeconds);
                if(running) timer.Start();
            }
            if(updateDisplay) Render();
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
            if(exiting || busy || snapshot==null) return;
            var group=DisplayModel.VisibleGroups(snapshot,settings).FirstOrDefault(g=>g.Letter==requested.Letter && g.Address==requested.Address);
            if(group==null || !group.CanRemove || IsReconnecting(group.Address)
                || GetReconnectStatus(group.Address)==ReconnectStatus.Connected) return;
            string status;
            if(BluetoothConnection.Read(group.Address,out status)==true) { Refresh(); return; }

            string[] previous=settings.RemovedDeviceAddresses;
            settings.RemovedDeviceAddresses=previous.Concat(new[] { group.Address }).ToArray();
            try { Files.Save(Files.SettingsFile,settings); }
            catch(Exception e)
            {
                settings.RemovedDeviceAddresses=previous;
                Files.Log("remove device cache: "+e.Message);
                MessageBox.Show("无法删除设备缓存："+e.Message,"BPbar");
                return;
            }
            reconnectStates.Remove(group.Address);
            Render();
        }

        private ReconnectStatus GetReconnectStatus(string address)
        {
            ReconnectStatus state;
            return reconnectStates.TryGetValue(BluetoothConnection.Normalize(address),out state) ? state : ReconnectStatus.Idle;
        }

        private bool IsReconnecting(string address)
        { return GetReconnectStatus(address)==ReconnectStatus.Connecting; }

        private async void ReconnectDevice(DeviceGroup requested)
        {
            if(exiting || snapshot==null) return;
            var group=DisplayModel.VisibleGroups(snapshot,settings)
                .FirstOrDefault(g=>g.Letter==requested.Letter && g.Address==requested.Address);
            if(group==null || !group.CanRemove) return;
            ReconnectStatus state=GetReconnectStatus(group.Address);
            if(state==ReconnectStatus.Connecting || state==ReconnectStatus.Connected) return;

            reconnectStates[group.Address]=ReconnectStatus.Connecting;
            reconnectRevision++;
            UpdatePopup();
            bool audioDevice=group.Letter=="F";
            bool connected=false;
            CancellationToken cancellation=reconnectCancellation.Token;
            try
            {
                connected=await Task.Run(()=>BluetoothReconnect.TryConnect(group.Address,audioDevice,cancellation),cancellation);
            }
            catch(Exception e)
            {
                if(cancellation.IsCancellationRequested) return;
                Files.Log("reconnect "+group.Name+": "+e.Message);
            }
            if(exiting) return;

            reconnectRevision++;
            string currentAddress=audioDevice ? settings.EarbudAddress : settings.KeyboardAddress;
            if(!String.Equals(group.Address,BluetoothConnection.Normalize(currentAddress),StringComparison.OrdinalIgnoreCase))
            {
                reconnectStates.Remove(group.Address);
                UpdatePopup();
                return;
            }

            reconnectStates[group.Address]=connected ? ReconnectStatus.Connected : ReconnectStatus.Failed;
            if(connected)
            {
                var link=audioDevice ? earbudLink : keyboardLink;
                link.Observe(currentAddress,true);
                link.ScheduleBatteryRead();
            }
            connectionRefreshPending=true;
            if(busy) UpdatePopup(); else Refresh();
        }

        private bool UpdateReconnectFromLink(string address,bool? connected)
        {
            ReconnectStatus state=GetReconnectStatus(address);
            if((state==ReconnectStatus.Failed && connected==true) || (state==ReconnectStatus.Connected && connected==false))
                return reconnectStates.Remove(BluetoothConnection.Normalize(address));
            return false;
        }

        private void UpdatePopup()
        {
            if(popup!=null && !popup.IsDisposed) popup.UpdateValues(snapshot,busy,settings,GetReconnectStatus);
        }

        private bool RestoreCachedDevice(string address)
        {
            string normalized=BluetoothConnection.Normalize(address);
            if(!settings.RemovedDeviceAddresses.Contains(normalized,StringComparer.OrdinalIgnoreCase)) return false;
            settings.RemovedDeviceAddresses=settings.RemovedDeviceAddresses.Where(a=>!String.Equals(a,normalized,StringComparison.OrdinalIgnoreCase)).ToArray();
            return true;
        }
        private async void CheckConnections()
        {
            if(checkingConnections || exiting) return;
            string earbudAddress=settings.EarbudAddress, keyboardAddress=settings.KeyboardAddress;
            if(String.IsNullOrWhiteSpace(earbudAddress) && String.IsNullOrWhiteSpace(keyboardAddress)) return;
            string[] removedAtSample=settings.RemovedDeviceAddresses;
            int revisionAtSample=reconnectRevision;
            bool checkEarbud=!IsReconnecting(earbudAddress), checkKeyboard=!IsReconnecting(keyboardAddress);
            checkingConnections=true;
            try
            {
                // Read only Windows' existing link state. Battery I/O remains in Refresh.
                var links=await Task.Run(()=>
                {
                    string status;
                    return Tuple.Create(checkEarbud ? BluetoothConnection.Read(earbudAddress,out status) : null,
                        checkKeyboard ? BluetoothConnection.Read(keyboardAddress,out status) : null);
                });
                // Ignore samples that straddle a cache removal or manual reconnect.
                if(exiting || removedAtSample!=settings.RemovedDeviceAddresses || revisionAtSample!=reconnectRevision) return;
                bool sameEarbud=String.Equals(settings.EarbudAddress,earbudAddress,StringComparison.OrdinalIgnoreCase);
                bool sameKeyboard=String.Equals(settings.KeyboardAddress,keyboardAddress,StringComparison.OrdinalIgnoreCase);
                bool earbudChanged=sameEarbud && (earbudLink.Observe(earbudAddress,links.Item1)
                    | UpdateReconnectFromLink(earbudAddress,links.Item1));
                bool keyboardChanged=sameKeyboard && (keyboardLink.Observe(keyboardAddress,links.Item2)
                    | UpdateReconnectFromLink(keyboardAddress,links.Item2));
                bool restored=sameEarbud && links.Item1==true && RestoreCachedDevice(earbudAddress);
                restored |= sameKeyboard && links.Item2==true && RestoreCachedDevice(keyboardAddress);
                if(!earbudChanged && !keyboardChanged && !restored) return;
                if(earbudChanged)
                {
                    if(links.Item1==true) earbudLink.ScheduleBatteryRead();
                    else { earbudLink.CancelBatteryRead(); resetEarbudBackoff=true; }
                }
                if(keyboardChanged)
                {
                    if(links.Item2==true) keyboardLink.ScheduleBatteryRead();
                    else keyboardLink.CancelBatteryRead();
                }
                connectionRefreshPending=true;
                Refresh();
            }
            finally { checkingConnections=false; }
        }
        private async void Refresh()
        {
            if(busy || exiting) return;
            CancellationToken? earbudRetry=earbudLink.BeginPendingRead(), keyboardRetry=keyboardLink.BeginPendingRead();
            int revisionAtSample=reconnectRevision;
            bool clearEarbudBackoff=resetEarbudBackoff;
            resetEarbudBackoff=false; connectionRefreshPending=false;
            timer.Stop();
            busy=true; refreshItem.IsEnabled=false;
            UpdatePopup();
            Settings poll=new Settings { EarbudAddress=settings.EarbudAddress,KeyboardAddress=settings.KeyboardAddress };
            try
            {
                Snapshot next=await Task.Run(()=>
                {
                    if(clearEarbudBackoff) HuaweiBattery.ObserveDisconnected(poll.EarbudAddress);
                    return Reader.Read(poll,earbudRetry,keyboardRetry);
                });
                if(exiting || (earbudRetry.HasValue && earbudRetry.Value.IsCancellationRequested)
                    || (keyboardRetry.HasValue && keyboardRetry.Value.IsCancellationRequested)) return;
                if(revisionAtSample!=reconnectRevision && connectionRefreshPending) return;
                snapshot=next; settings.EarbudAddress=poll.EarbudAddress; settings.KeyboardAddress=poll.KeyboardAddress;
                foreach(DeviceGroup group in DisplayModel.Groups(next).Where(g=>g.HasComputerLink))
                {
                    if(GetReconnectStatus(group.Address)==ReconnectStatus.Connected) reconnectStates.Remove(group.Address);
                    RestoreCachedDevice(group.Address);
                }
                try { Files.Save(Files.SettingsFile,settings); } catch(Exception e) { Files.Log("settings: "+e.Message); }
                try { Files.Save(Path.Combine(Files.Runtime,"latest.json"),next); } catch(Exception e) { Files.Log("snapshot save: "+e.Message); }
                Files.Log(String.Join(" | ",next.Values.Select(v=>v.Name+": "+DisplayModel.Percent(v.Percent)+" "+v.Status)));
            }
            catch(Exception e) { snapshot=Reader.Failure(settings,e.Message); Files.Log("refresh: "+e); }
            finally
            {
                earbudLink.CompleteBatteryRead(); keyboardLink.CompleteBatteryRead();
                busy=false;
                if(!exiting)
                {
                    refreshItem.IsEnabled=true; Render();
                    if(connectionRefreshPending) Refresh(); else timer.Start();
                }
            }
        }
        private void Render()
        {
            Palette palette=Palette.For(settings.Theme); TrayMenu.Apply(menu,palette);
            DeviceGroup[] groups=DisplayModel.VisibleGroups(snapshot,settings);
            DeviceGroup[] cachedGroups=DisplayModel.CachedGroups(snapshot,settings);
            int count=settings.SeparateIcons ? Math.Max(1,groups.Length) : 1;
            for(int i=0;i<icons.Length;i++)
            {
                if(i>=count) { icons[i].Visible=false; continue; }
                DeviceGroup group=settings.SeparateIcons && i<groups.Length ? groups[i] : null;
                int? percent=group==null ? DisplayModel.OverallPercent(snapshot) : group.TrayPercent;
                bool connected=group==null ? cachedGroups.Any(g=>g.Connected) : group.Connected;
                Drawing.Icon image=TrayImage.Create(group==null ? "B" : group.Letter,percent,connected,group==null ? Drawing.Color.FromArgb(80,173,221) : group.Accent,palette);
                Drawing.Icon previous=icons[i].Icon; icons[i].Icon=image; if(previous!=null) previous.Dispose();
                string summary=percent.HasValue ? "最低 "+DisplayModel.Percent(percent) : "未连接";
                string details=String.Join(" / ",cachedGroups.Select(g=>g.Name+" "+(g.TrayPercent.HasValue ? DisplayModel.Percent(g.TrayPercent) : "未连接")));
                string text=snapshot==null ? "BPbar · 正在读取" : group!=null ? "BPbar · "+DisplayModel.Tooltip(group) : "BPbar · "+summary+(details.Length==0 ? "" : "\n"+details);
                icons[i].Text=text.Length>63 ? text.Substring(0,63) : text; icons[i].Visible=true;
            }
            UpdatePopup();
        }
        public void Dispose()
        {
            if(exiting) return; exiting=true;
            reconnectCancellation.Cancel();
            reconnectCancellation.Dispose();
            earbudLink.CancelBatteryRead(); keyboardLink.CancelBatteryRead();
            SystemEvents.UserPreferenceChanged-=PreferenceChanged; timer.Stop(); connectionTimer.Stop();
            showWait.Unregister(null); settingsWait.Unregister(null); showSignal.Dispose(); settingsSignal.Dispose();
            menu.IsOpen=false;
            if(popup!=null && !popup.IsDisposed) { popup.AllowExit=true; popup.Close(); }
            if(settingsWindow!=null && !settingsWindow.IsDisposed) settingsWindow.Close();
            foreach(Forms.NotifyIcon icon in icons) { icon.Visible=false; Drawing.Icon image=icon.Icon; icon.Dispose(); if(image!=null) image.Dispose(); }
        }
    }

    internal sealed class BluetoothLinkState
    {
        private string address;
        private bool? connected;
        private CancellationTokenSource pendingRead,activeRead;

        public void ScheduleBatteryRead()
        {
            CancelBatteryRead();
            pendingRead=new CancellationTokenSource();
        }

        public CancellationToken? BeginPendingRead()
        {
            activeRead=pendingRead; pendingRead=null;
            return activeRead==null ? (CancellationToken?)null : activeRead.Token;
        }

        public void CancelBatteryRead()
        {
            if(pendingRead!=null) { pendingRead.Dispose(); pendingRead=null; }
            if(activeRead!=null) activeRead.Cancel();
        }

        public void CompleteBatteryRead()
        {
            if(activeRead!=null) { activeRead.Dispose(); activeRead=null; }
        }

        public bool Observe(string deviceAddress,bool? state)
        {
            if(!String.Equals(address,deviceAddress,StringComparison.OrdinalIgnoreCase))
            {
                address=deviceAddress;
                connected=null;
            }
            if(!state.HasValue) return false;
            bool changed=connected.HasValue && connected!=state;
            connected=state;
            return changed;
        }
    }
}
