// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using System.Collections.Generic;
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
        private readonly Func<CatalogDevice[]> listDevices;
        private readonly Func<Settings, CatalogDevice[], IReadOnlyDictionary<string, DeviceReadRequest>, Task<Snapshot>> readBattery;
        private readonly Func<string, bool?> readConnection;
        private readonly Dictionary<string, BluetoothLinkState> links = new(StringComparer.OrdinalIgnoreCase);
        private readonly ReconnectFeedback reconnectFeedback = new();
        private readonly CancellationTokenSource reconnectCancellation = new();
        private HashSet<string> connected = new(StringComparer.OrdinalIgnoreCase);
        private int connectionRevision;
        private long catalogRequest, latestCatalog;
        private bool busy, exiting, checkingConnections, connectionRefreshPending, historyDirty;
        public BatteryMonitor(Settings settings, Action<Settings> saveSettings, Action<Snapshot> saveSnapshot,
            Func<CatalogDevice[]> listDevices = null,
            Func<Settings, CatalogDevice[], IReadOnlyDictionary<string, DeviceReadRequest>, Task<Snapshot>> readBattery = null,
            Func<string, bool?> readConnection = null)
        {
            this.settings = settings;
            this.saveSettings = saveSettings;
            this.saveSnapshot = saveSnapshot;
            this.listDevices = listDevices ?? BluetoothCatalog.List;
            this.readBattery = readBattery ?? Reader.ReadAsync;
            this.readConnection = readConnection ?? (address => BluetoothConnection.Read(address, out _));
        }

        public Settings Settings { get { return settings; } }
        public Snapshot Snapshot { get { return snapshot; } }
        public bool IsRefreshing { get { return busy; } }

        public event Action RefreshStarted;
        // The argument reports whether a connection change has queued an immediate follow-up.
        public event Action<bool> RefreshCompleted;
        public event Action ReconnectStatusChanged;

        public void Start() => Refresh();

        public string ApplySettings(Settings next)
        {
            if (settings.HasSamePreferences(next)) return null;
            next.Devices = settings.Devices;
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
            historyDirty = false;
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
            if (readConnection(group.Address) != false)
            {
                Refresh();
                return false;
            }

            var next = settings.Copy();
            next.Devices = settings.Devices.Where(d => !String.Equals(d.Address, group.Address, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (String.Equals(BluetoothConnection.Normalize(next.EarbudAddress), group.Address, StringComparison.OrdinalIgnoreCase))
                next.EarbudAddress = "";
            if (String.Equals(BluetoothConnection.Normalize(next.KeyboardAddress), group.Address, StringComparison.OrdinalIgnoreCase))
                next.KeyboardAddress = "";
            next.RemovedDeviceAddresses = next.RemovedDeviceAddresses.Where(a =>
                !String.Equals(BluetoothConnection.Normalize(a), group.Address, StringComparison.OrdinalIgnoreCase)).ToArray();
            try { saveSettings(next); }
            catch (Exception e)
            {
                Files.Log("remove device history: " + e.Message);
                error = "无法删除设备历史：" + e.Message;
                return false;
            }

            settings = next;
            historyDirty = false;
            connectionRevision++;
            snapshot = Reader.CommitRead(next, snapshot.Devices.Where(g =>
                !String.Equals(g.Address, group.Address, StringComparison.OrdinalIgnoreCase)));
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
            connectionRevision++;
            NotifyReconnectStatusChanged();
            bool succeeded = false;
            CancellationToken cancellation = reconnectCancellation.Token;
            try
            {
                succeeded = await Task.Run(() => BluetoothReconnect.TryConnect(group.Address, group.Audio || group.Letter == "F",
                    cancellation), cancellation);
            }
            catch (Exception e)
            {
                if (cancellation.IsCancellationRequested) return;
                Files.Log("reconnect " + group.Name + ": " + e.Message);
            }
            if (exiting) return;

            connectionRevision++;
            reconnectFeedback.SetStatus(group.Address, succeeded ? ReconnectStatus.Connected : ReconnectStatus.Failed);
            if (succeeded) Link(group.Address).ScheduleBatteryRead();
            connectionRefreshPending = true;
            if (busy) NotifyReconnectStatusChanged(); else Refresh();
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

        private BluetoothLinkState Link(string address)
        {
            if (!links.TryGetValue(address, out var link))
                links.Add(address, link = new BluetoothLinkState());
            return link;
        }

        private bool ObserveCatalog(CatalogDevice[] catalog)
        {
            var next = catalog.Where(d => d.Connected).Select(d => d.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (connected.SetEquals(next)) return false;
            foreach (string address in next.Except(connected, StringComparer.OrdinalIgnoreCase))
            {
                Link(address).ScheduleBatteryRead();
                UpdateReconnectFromLink(address, true);
            }
            foreach (string address in connected.Except(next, StringComparer.OrdinalIgnoreCase))
            {
                Link(address).CancelBatteryRead();
                UpdateReconnectFromLink(address, false);
            }
            connected = next;
            connectionRevision++;
            return true;
        }

        public async void CheckConnections()
        {
            if (checkingConnections || exiting) return;
            checkingConnections = true;
            long request = ++catalogRequest;
            try
            {
                var catalog = await Task.Run(listDevices);
                if (exiting || request < latestCatalog) return;
                latestCatalog = request;
                if (ObserveCatalog(catalog))
                {
                    connectionRefreshPending = true;
                    if (!busy) Refresh();
                }
            }
            catch (Exception error) { Files.Log("connection check: " + error.Message); }
            finally { checkingConnections = false; }
        }

        public async void Refresh()
        {
            if (busy || exiting) return;
            busy = true;
            connectionRefreshPending = false;
            RefreshStarted?.Invoke();
            long request = ++catalogRequest;
            var activeReads = new Dictionary<string, DeviceReadRequest>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var catalog = await Task.Run(listDevices);
                if (exiting) return;
                if (request < latestCatalog) { connectionRefreshPending = true; return; }
                latestCatalog = request;
                ObserveCatalog(catalog);
                foreach (var address in connected)
                    activeReads.Add(address, Link(address).BeginRead());
                int revision = connectionRevision;
                var poll = settings.Copy();
                var next = await Task.Run(() => readBattery(poll, catalog, activeReads));
                if (exiting) return;
                if (revision != connectionRevision)
                {
                    connectionRefreshPending = true;
                    return;
                }

                snapshot = next;
                if (!settings.Devices.SequenceEqual(poll.Devices))
                {
                    settings.Devices = poll.Devices;
                    historyDirty = true;
                }
                foreach (DeviceGroup group in next.Devices.Where(g => g.HasComputerLink))
                    if (GetReconnectStatus(group.Address) is ReconnectStatus.Failed or ReconnectStatus.Connected)
                        reconnectFeedback.Remove(group.Address);
                if (historyDirty)
                {
                    try { saveSettings(settings); historyDirty = false; }
                    catch (Exception e) { Files.Log("settings: " + e.Message); }
                }
                try { saveSnapshot(next); } catch (Exception e) { Files.Log("snapshot save: " + e.Message); }
            }
            catch (Exception error)
            {
                snapshot = Reader.Failure(settings, error.Message);
                Files.Log("refresh: " + error);
            }
            finally
            {
                foreach (var address in activeReads.Keys) Link(address).CompleteBatteryRead();
                busy = false;
                if (!exiting)
                {
                    RefreshCompleted?.Invoke(connectionRefreshPending);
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
            foreach (var link in links.Values) link.CancelBatteryRead();
        }
    }

    internal readonly record struct DeviceReadRequest(bool NewLink, CancellationToken Token);

    internal sealed class BluetoothLinkState
    {
        private CancellationTokenSource pendingRead,activeRead;

        public void ScheduleBatteryRead()
        {
            CancelBatteryRead();
            pendingRead=new CancellationTokenSource();
        }

        public DeviceReadRequest BeginRead()
        {
            bool newLink = pendingRead != null;
            activeRead = pendingRead ?? new CancellationTokenSource();
            pendingRead = null;
            return new DeviceReadRequest(newLink, activeRead.Token);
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

    }
}
