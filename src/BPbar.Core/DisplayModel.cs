// SPDX-License-Identifier: MIT
using System;
using System.Linq;

namespace BPbar
{
    public sealed class DeviceGroup
    {
        public string Name, Letter, Address;
        public DeviceValue[] Values;
        public DeviceValue HeadsetBattery;
        public bool? ComputerConnected;
        public bool Audio;
        public bool Headset;
        internal bool IsHeadset => Headset || Letter == "F";
        // A whole-headset reading is usable only while the PC link is confirmed
        // and the device hasn't reported either ear's availability.
        internal bool ShowsHeadsetBattery => Letter == "F" && ComputerConnected == true &&
            HeadsetBattery != null && DisplayModel.HasLiveBattery(HeadsetBattery) &&
            !Values[0].ConnectionKnown && !Values[1].ConnectionKnown;
        internal DeviceValue[] CardReadings => ShowsHeadsetBattery ? [HeadsetBattery, Values[2]] : Values;
        public bool Connected
        {
            // A reported case percentage alone must not make two unavailable earbuds live.
            get { return ShowsHeadsetBattery || Values.Take(Letter == "F" ? 2 : Values.Length).Any(v => v.Connected && v.ConnectionKnown); }
        }
        public bool ConnectionKnown { get { return Values.Take(Letter == "F" ? 2 : Values.Length).All(v => v.ConnectionKnown); } }
        public bool HasComputerLink { get { return ComputerConnected ?? Values.Any(v=>v.Connected && v.ConnectionKnown); } }
        public bool CanRemove { get { return !String.IsNullOrEmpty(Address) && (ComputerConnected == false || (ConnectionKnown && !HasComputerLink)); } }
        public string ConnectionText
        {
            get { return HasComputerLink ? "已连接" : "未连接"; }
        }
        // The charging case is deliberately excluded from the earbud tray minimum.
        public int? TrayPercent => ShowsHeadsetBattery ? HeadsetBattery.Percent :
            DisplayModel.Minimum(Values.Take(Letter == "F" ? 2 : 1).Where(v => v.Connected && v.ConnectionKnown).Select(v => v.Percent));
    }

    internal static class DisplayModel
    {
        public static int? Minimum(System.Collections.Generic.IEnumerable<int?> values)
        {
            int[] known = values.Where(x => x.HasValue && x >= 0 && x <= 100).Select(x => x.Value).ToArray();
            return known.Length == 0 ? (int?)null : known.Min();
        }

        public static DeviceGroup[] Groups(Snapshot snapshot,Settings settings=null)
        {
            if (snapshot?.Devices != null) return snapshot.Devices;
            if (snapshot == null) return (settings?.Devices ?? Array.Empty<KnownDevice>())
                .Select(d => Reader.Unavailable(d, null, "等待首次读取")).ToArray();
            // Adapt the four-column snapshots produced by the original WinUI version.
            // New snapshots and first launch take the dynamic paths above.
            string[] names = { "左耳", "右耳", "充电盒", "电量" };
            DeviceValue[] values = names.Select((name, i) => snapshot.Values != null && i < snapshot.Values.Length && snapshot.Values[i] != null
                ? snapshot.Values[i] : new DeviceValue { Name = name, Status = "等待首次读取" }).ToArray();
            string earbudAddress=BluetoothConnection.Normalize(snapshot.EarbudAddress);
            string keyboardAddress=BluetoothConnection.Normalize(snapshot.KeyboardAddress);
            return new[] {
                new DeviceGroup { Name="耳机", Letter="F", Address=earbudAddress, Values=values.Take(3).ToArray() },
                new DeviceGroup { Name=values[3].Name, Letter="K", Address=keyboardAddress, Values=values.Skip(3).ToArray() }
            };
        }

        public static DeviceGroup[] CachedGroups(Snapshot snapshot,Settings settings)
        {
            if (snapshot?.Devices != null) return snapshot.Devices;
            var removed=settings.RemovedDeviceAddresses ?? new string[0];
            return Groups(snapshot,settings).Where(g=>g.HasComputerLink || !removed.Contains(g.Address,StringComparer.OrdinalIgnoreCase)).ToArray();
        }

        public static DeviceGroup[] VisibleGroups(Snapshot snapshot, Settings settings)
        { return CachedGroups(snapshot,settings).Where(g => snapshot == null || !settings.HideDisconnected || g.Connected || !g.ConnectionKnown).ToArray(); }

        internal static DeviceGroup[] PanelOrder(DeviceGroup[] groups) =>
            groups.OrderByDescending(g => g.IsHeadset)
                .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(g => g.Address, StringComparer.OrdinalIgnoreCase).ToArray();

        public static int? OverallPercent(Snapshot snapshot)
        { return Minimum(Groups(snapshot).Where(g => g.Connected).Select(g => g.TrayPercent)); }

        public static bool HasAnyBattery(Snapshot snapshot) =>
            Groups(snapshot).Any(group => group.CardReadings.Any(HasLiveBattery));

        public static string Percent(int? value)
        { return value.HasValue && value >= 0 && value <= 100 ? value + "%" : "—"; }

        public static bool HasLiveBattery(DeviceValue value)
        { return value.ConnectionKnown && value.Connected && value.Percent >= 0 && value.Percent <= 100; }

        public static string BatteryText(DeviceValue value)
        { return HasLiveBattery(value) ? Percent(value.Percent) : "未连接"; }

        public static string Tooltip(DeviceGroup group)
        {
            return group.Name + " · " + group.ConnectionText + "\n" +
                String.Join(" / ", group.CardReadings.Select(v => v.Name + " " + BatteryText(v)));
        }
    }
}
