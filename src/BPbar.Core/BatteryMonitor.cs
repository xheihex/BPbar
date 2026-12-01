// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BPbar
{
    // The host calls this session from one thread with a synchronization context.
    // Device queries run on the thread pool; state and notifications stay on the owning thread.
    internal sealed class BatteryMonitor : IDisposable
    {
        private Settings settings;
        private Snapshot snapshot;
        private readonly Action<Settings> saveSettings;
        private readonly Action<Snapshot> saveSnapshot;
        private readonly BluetoothLinkState earbudLink = new BluetoothLinkState();
        private readonly BluetoothLinkState keyboardLink = new BluetoothLinkState();
        private readonly ReconnectFeedback reconnectFeedback = new ReconnectFeedback();
        private readonly CancellationTokenSource reconnectCancellation = new CancellationTokenSource();
        private int reconnectRevision;
        private bool busy, exiting, checkingConnections, connectionRefreshPending, resetEarbudBackoff;

        public BatteryMonitor(Settings settings, Action<Settings> saveSettings, Action<Snapshot> saveSnapshot)
        {
            this.settings = settings;
            this.saveSettings = saveSettings;
            this.saveSnapshot = saveSnapshot;
        }

        public Settings Settings { get { return settings; } }
        public Snapshot Snapshot { get { return snapshot; } }
        public bool IsRefreshing { get { return busy; } }

        public event Action RefreshStarted;
        // The argument reports whether a connection change has queued an immediate follow-up.
        public event Action<bool> RefreshCompleted;
        public event Action ReconnectStatusChanged;

        public void Start()
        {
            earbudLink.ScheduleBatteryRead();
            keyboardLink.ScheduleBatteryRead();
            CheckConnections();
            Refresh();
        }

        public string ApplySettings(Settings next)
        {
            if (settings.HasSamePreferences(next)) return null;
            next.EarbudAddress = settings.EarbudAddress;
            next.KeyboardAddress = settings.KeyboardAddress;
            next.RemovedDeviceAddresses = settings.RemovedDeviceAddresses;
            try { saveSettings(next); }
            catch (Exception e)
            {
                Files.Log("apply settings: " + e);
                return "无法应用设置：" + e.Message;
            }

            settings = next;
            return null;
        }

        public bool RemoveDevice(DeviceGroup requested, out string error)
        {
            error = null;
            if (exiting || busy || snapshot == null) return false;
            var group = DisplayModel.VisibleGroups(snapshot, settings)
                .FirstOrDefault(g => g.Letter == requested.Letter && g.Address == requested.Address);
            if (group == null || !group.CanRemove || IsReconnecting(group.Address)
                || GetReconnectStatus(group.Address) == ReconnectStatus.Connected) return false;
            string status;
            if (BluetoothConnection.Read(group.Address, out status) == true)
            {
                Refresh();
                return false;
            }

            string[] previous = settings.RemovedDeviceAddresses;
            settings.RemovedDeviceAddresses = previous.Concat(new[] { group.Address }).ToArray();
            try { saveSettings(settings); }
            catch (Exception e)
            {
                settings.RemovedDeviceAddresses = previous;
                Files.Log("remove device cache: " + e.Message);
                error = "无法删除设备缓存：" + e.Message;
                return false;
            }

            reconnectFeedback.Remove(group.Address);
            return true;
        }

        public ReconnectStatus GetReconnectStatus(string address)
        {
            return reconnectFeedback.GetStatus(address);
        }

        public ReconnectStatus GetReconnectDisplayStatus(string address)
        {
            return reconnectFeedback.GetDisplayStatus(address);
        }

        public ReconnectStatus GetReconnectDisplayStatus(string address, bool preparingToShow)
        {
            return reconnectFeedback.GetDisplayStatus(address, preparingToShow);
        }

        public void SetReconnectPanelVisible(bool visible)
        {
            if (!exiting) reconnectFeedback.SetPanelVisible(visible);
        }

        private bool IsReconnecting(string address)
        { return GetReconnectStatus(address)==ReconnectStatus.Connecting; }

        public async void ReconnectDevice(DeviceGroup requested)
        {
            if(exiting || snapshot==null) return;
            var group=DisplayModel.VisibleGroups(snapshot,settings)
                .FirstOrDefault(g=>g.Letter==requested.Letter && g.Address==requested.Address);
            if(group==null || !group.CanRemove) return;
            ReconnectStatus state=GetReconnectStatus(group.Address);
            if(state==ReconnectStatus.Connecting || state==ReconnectStatus.Connected) return;

            reconnectFeedback.SetStatus(group.Address, ReconnectStatus.Connecting);
            reconnectRevision++;
            NotifyReconnectStatusChanged();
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
                reconnectFeedback.Remove(group.Address);
                NotifyReconnectStatusChanged();
                return;
            }

            reconnectFeedback.SetStatus(group.Address, connected ? ReconnectStatus.Connected : ReconnectStatus.Failed);
            if(connected)
            {
                var link=audioDevice ? earbudLink : keyboardLink;
                link.Observe(currentAddress,true);
                link.ScheduleBatteryRead();
            }
            connectionRefreshPending=true;
            if(busy) NotifyReconnectStatusChanged(); else Refresh();
        }

        private bool UpdateReconnectFromLink(string address,bool? connected)
        {
            ReconnectStatus state=GetReconnectStatus(address);
            if((state==ReconnectStatus.Failed && connected==true) || (state==ReconnectStatus.Connected && connected==false))
                return reconnectFeedback.Remove(address);
            return false;
        }

        private void NotifyReconnectStatusChanged()
        {
            if (ReconnectStatusChanged != null) ReconnectStatusChanged();
        }

        private bool RestoreCachedDevice(string address)
        {
            string normalized=BluetoothConnection.Normalize(address);
            if(!settings.RemovedDeviceAddresses.Contains(normalized,StringComparer.OrdinalIgnoreCase)) return false;
            settings.RemovedDeviceAddresses=settings.RemovedDeviceAddresses.Where(a=>!String.Equals(a,normalized,StringComparison.OrdinalIgnoreCase)).ToArray();
            return true;
        }
        public async void CheckConnections()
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
                if(busy) NotifyReconnectStatusChanged(); else Refresh();
            }
            finally { checkingConnections=false; }
        }
        public async void Refresh()
        {
            if(busy || exiting) return;
            CancellationToken? earbudRetry=earbudLink.BeginPendingRead(), keyboardRetry=keyboardLink.BeginPendingRead();
            int revisionAtSample=reconnectRevision;
            bool clearEarbudBackoff=resetEarbudBackoff;
            resetEarbudBackoff=false; connectionRefreshPending=false;
            busy = true;
            if (RefreshStarted != null) RefreshStarted();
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
                    ReconnectStatus state = GetReconnectStatus(group.Address);
                    if (state == ReconnectStatus.Connected || state == ReconnectStatus.Failed)
                        reconnectFeedback.Remove(group.Address);
                    RestoreCachedDevice(group.Address);
                }
                try { saveSettings(settings); } catch(Exception e) { Files.Log("settings: "+e.Message); }
                try { saveSnapshot(next); } catch(Exception e) { Files.Log("snapshot save: "+e.Message); }
                Files.Log(String.Join(" | ",next.Values.Select(v=>v.Name+": "+DisplayModel.Percent(v.Percent)+" "+v.Status)));
            }
            catch(Exception e) { snapshot=Reader.Failure(settings,e.Message); Files.Log("refresh: "+e); }
            finally
            {
                earbudLink.CompleteBatteryRead(); keyboardLink.CompleteBatteryRead();
                busy=false;
                if(!exiting)
                {
                    if (RefreshCompleted != null) RefreshCompleted(connectionRefreshPending);
                    if (connectionRefreshPending) Refresh();
                }
            }
        }

        public void Dispose()
        {
            if (exiting) return;
            exiting = true;
            reconnectCancellation.Cancel();
            reconnectCancellation.Dispose();
            earbudLink.CancelBatteryRead();
            keyboardLink.CancelBatteryRead();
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
