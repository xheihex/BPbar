// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BPbar
{
    internal static class Reader
    {
        // The diagnostic entry reads once. The resident session supplies one cancellation token
        // for each newly connected device that qualifies for the bounded 0/2/4-second series.
        public static Snapshot Read(Settings settings) =>
            ReadAsync(settings, BluetoothCatalog.List(), new Dictionary<string, CancellationToken>()).GetAwaiter().GetResult();

        internal static async Task<Snapshot> ReadAsync(Settings settings, CatalogDevice[] catalog,
            IReadOnlyDictionary<string, CancellationToken> connectionReads)
        {
            var history = settings.Devices.ToDictionary(d => d.Address, StringComparer.OrdinalIgnoreCase);
            var reads = catalog.Where(d => d.Connected)
                .DistinctBy(d => d.Address, StringComparer.OrdinalIgnoreCase)
                .Select(device => Task.Run(async () =>
                {
                    history.TryGetValue(device.Address, out KnownDevice known);
                    bool earbuds = known?.Earbuds == true || device.Name.Contains("FreeClip", StringComparison.OrdinalIgnoreCase)
                        || String.Equals(device.Address, BluetoothConnection.Normalize(settings.EarbudAddress), StringComparison.OrdinalIgnoreCase);
                    var identity = new KnownDevice { Address = device.Address,
                        Name = String.IsNullOrWhiteSpace(device.Name) ? known?.Name : device.Name,
                        Earbuds = earbuds, Audio = earbuds || ((device.ClassOfDevice >> 8) & 31) == 4 };
                    bool bounded = connectionReads.TryGetValue(device.Address, out var token);
                    try
                    {
                        if (earbuds)
                        {
                            // Reset the old connection's backoff on this worker before the
                            // new connection's first query, never after a newer result.
                            if (bounded) HuaweiBattery.ObserveDisconnected(device.Address);
                            HuaweiBatteryResult h = bounded
                                ? await ConnectionBatteryRead.Run(() => HuaweiBattery.Query(device.Address, 6500, true),
                                    result => result != null && result.LeftAvailable.HasValue && result.RightAvailable.HasValue,
                                    () => BluetoothConnection.Read(device.Address, out _), token).ConfigureAwait(false)
                                : HuaweiBattery.Query(device.Address, 6500);
                            return EarbudGroup(identity, h, address => NativeKeyboardBattery.ReadPnpBattery(BluetoothCatalog.FindContainer(address)));
                        }

                        // The standard Windows container battery property is tried for every device.
                        // The HID++ fallback checks Logitech VID/PID before opening a vendor collection.
                        KeyboardBatteryReading battery = bounded
                            ? await ConnectionBatteryRead.Run(() => NativeKeyboardBattery.Read(device.Address),
                                b => b != null && (b.Percent.HasValue || b.BatteryUnsupported),
                                () => BluetoothConnection.Read(device.Address, out _), token).ConfigureAwait(false)
                            : NativeKeyboardBattery.Read(device.Address);
                        if (battery == null || !battery.Connected)
                            return Unavailable(identity, battery?.ConnectionKnown == true ? false : null, battery?.Status);
                        return new DeviceGroup { Address = identity.Address, Name = identity.Name, Letter = "K", Audio = identity.Audio,
                            ComputerConnected = true, Values = new[] { new DeviceValue { Name = "电量", Percent = battery.Percent,
                                Connected = true, ObservedUtc = battery.Percent.HasValue ? battery.ObservedUtc : null,
                                Source = battery.Source, Status = battery.Status } } };
                    }
                    catch (Exception error)
                    {
                        return Unavailable(identity, null, error.Message);
                    }
                })).ToArray();
            var sampled = (await Task.WhenAll(reads).ConfigureAwait(false)).ToDictionary(g => g.Address, StringComparer.OrdinalIgnoreCase);
            // A slower sibling query may have outlived this device's PC connection.
            foreach (string address in sampled.Keys.ToArray())
            {
                var group = sampled[address];
                bool? linked = BluetoothConnection.Read(address, out string status);
                if (linked != true) sampled[address] = Unavailable(Identity(group), linked, status);
            }
            foreach (var known in history.Values.Where(d => !sampled.ContainsKey(d.Address)))
            {
                bool listed = catalog.Any(d => String.Equals(known.Address, d.Address, StringComparison.OrdinalIgnoreCase));
                sampled.Add(known.Address, Unavailable(known, listed ? false : BluetoothConnection.Read(known.Address, out _), "未取得电量"));
            }
            return CommitRead(settings, sampled.Values);
        }

        internal static Snapshot CommitRead(Settings settings, IEnumerable<DeviceGroup> samples)
        {
            var history = settings.Devices.ToDictionary(d => d.Address, StringComparer.OrdinalIgnoreCase);
            var groups = new Dictionary<string, DeviceGroup>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in samples)
            {
                bool live = group.HasComputerLink && group.CardReadings.Any(DisplayModel.HasLiveBattery);
                if (!history.TryGetValue(group.Address, out var known))
                {
                    if (!live || String.IsNullOrWhiteSpace(group.Name)) continue;
                    known = Identity(group);
                }
                group.Name = known.Name;
                if (group.Letter == "F" && group.HasComputerLink)
                {
                    var box = group.Values[2];
                    if (DisplayModel.HasLiveBattery(box)) known = known with { LastCase = box.Percent };
                    else if (known.LastCase.HasValue)
                    {
                        box.Percent = known.LastCase;
                        box.Connected = box.ConnectionKnown = true;
                        box.Source = "设备最近报告值";
                    }
                }
                history[group.Address] = known;
                groups[group.Address] = group;
            }
            settings.Devices = history.Values.ToArray();
            var visible = settings.Devices.Select(d => groups.TryGetValue(d.Address, out var g)
                ? g : Unavailable(d, null, "等待检查连接")).ToArray();
            return new Snapshot { CheckedUtc = DateTime.UtcNow, Devices = visible, Values = visible.SelectMany(g => g.Values).ToArray() };
        }

        private static KnownDevice Identity(DeviceGroup group) => new KnownDevice { Name = group.Name,
            Address = group.Address, Earbuds = group.Letter == "F", Audio = group.Audio };

        internal static DeviceGroup Unavailable(KnownDevice device, bool? linked, string status)
        {
            string[] names = device.Earbuds ? new[] { "左耳", "右耳", "充电盒" } : new[] { "电量" };
            return new DeviceGroup { Name = device.Name, Address = device.Address, Letter = device.Earbuds ? "F" : "K",
                Audio = device.Audio, ComputerConnected = linked, Values = names.Select(name => new DeviceValue { Name = name,
                    ConnectionKnown = linked == false, Status = status }).ToArray() };
        }
        internal static DeviceValue[] ComposeEarbuds(HuaweiBatteryResult sample)
        {
            DeviceValue Ear(string name, bool? reported, int? percent)
            {
                bool live = sample.Connected && reported == true;
                return new DeviceValue { Name = name, Connected = live,
                    ConnectionKnown = sample.Connected ? reported.HasValue : sample.ConnectionKnown,
                    Percent = live ? percent : null, ObservedUtc = live && percent.HasValue ? sample.ObservedUtc : null,
                    Source = "Huawei RFCOMM", Status = sample.Status };
            }
            return new[] {
                Ear("左耳", sample.LeftAvailable, sample.Left), Ear("右耳", sample.RightAvailable, sample.Right),
                new DeviceValue { Name = "充电盒", Connected = sample.Connected, ConnectionKnown = sample.Connected || sample.ConnectionKnown,
                    Percent = sample.Connected ? sample.Case : null,
                    ObservedUtc = sample.Connected && sample.Case.HasValue ? sample.ObservedUtc : null,
                    Source = "Huawei RFCOMM · 设备最近报告值", Status = sample.Status }
            };
        }

        internal static DeviceGroup EarbudGroup(KnownDevice device, HuaweiBatteryResult sample, Func<string, int?> readSystem)
        {
            if (sample == null || !sample.Connected)
                return Unavailable(device, sample?.ConnectionKnown == true ? false : null, sample?.Status);

            var group = new DeviceGroup { Address = device.Address, Name = device.Name, Letter = "F",
                Audio = true, ComputerConnected = true, Values = ComposeEarbuds(sample) };
            if (sample.LeftAvailable.HasValue || sample.RightAvailable.HasValue) return group;

            bool fromDevice = sample.Aggregate is >= 0 and <= 100;
            int? percent = fromDevice ? sample.Aggregate : readSystem(device.Address);
            if (percent is >= 0 and <= 100)
                group.HeadsetBattery = new DeviceValue {
                    Name = fromDevice ? "耳机电量" : "耳机电量（系统）", Percent = percent, Connected = true,
                    ObservedUtc = fromDevice ? sample.ObservedUtc : DateTime.UtcNow,
                    Source = fromDevice ? "Huawei RFCOMM · 汇总" : "Windows 设备电量（可能为系统缓存）",
                    Status = sample.Status
                };
            return group;
        }
        public static Snapshot Failure(Settings settings, string error)
        {
            return CommitRead(settings.Copy(), settings.Devices.Select(d => Unavailable(d, null, error)));
        }
    }
}
