// SPDX-License-Identifier: MIT
using System;
using System.Linq;

namespace BPbar
{
    internal sealed class DeviceGroup
    {
        public string Name, Letter, Address;
        public DeviceValue[] Values;
        public bool Connected
        {
            // A reported case percentage alone must not make two unavailable earbuds live.
            get { return Values.Take(Letter == "F" ? 2 : Values.Length).Any(v => v.Connected && v.ConnectionKnown); }
        }
        public bool ConnectionKnown { get { return Values.Take(Letter == "F" ? 2 : Values.Length).All(v => v.ConnectionKnown); } }
        public bool HasComputerLink { get { return Values.Any(v=>v.Connected && v.ConnectionKnown); } }
        public bool CanRemove { get { return Address.Length!=0 && !HasComputerLink; } }
        public string ConnectionText
        {
            get { return HasComputerLink ? "已连接" : "未连接"; }
        }
        // The charging case is deliberately excluded from the earbud tray minimum.
        public int? TrayPercent { get { return DisplayModel.Minimum(Values.Take(Letter == "F" ? 2 : 1).Where(v => v.Connected && v.ConnectionKnown).Select(v => v.Percent)); } }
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
            string[] names = { "左耳", "右耳", "充电盒", "K380 键盘" };
            DeviceValue[] values = names.Select((name, i) => snapshot != null && snapshot.Values != null && i < snapshot.Values.Length && snapshot.Values[i] != null
                ? snapshot.Values[i] : new DeviceValue { Name = name, Status = "等待首次读取" }).ToArray();
            string earbudAddress=BluetoothConnection.Normalize(snapshot==null ? (settings==null ? null : settings.EarbudAddress) : snapshot.EarbudAddress);
            string keyboardAddress=BluetoothConnection.Normalize(snapshot==null ? (settings==null ? null : settings.KeyboardAddress) : snapshot.KeyboardAddress);
            return new[] {
                new DeviceGroup { Name="HUAWEI FreeClip", Letter="F", Address=earbudAddress, Values=values.Take(3).ToArray() },
                new DeviceGroup { Name="Logitech K380", Letter="K", Address=keyboardAddress, Values=values.Skip(3).ToArray() }
            };
        }

        public static DeviceGroup[] CachedGroups(Snapshot snapshot,Settings settings)
        {
            var removed=settings.RemovedDeviceAddresses ?? new string[0];
            return Groups(snapshot,settings).Where(g=>g.HasComputerLink || !removed.Contains(g.Address,StringComparer.OrdinalIgnoreCase)).ToArray();
        }

        public static DeviceGroup[] VisibleGroups(Snapshot snapshot, Settings settings)
        { return CachedGroups(snapshot,settings).Where(g => snapshot == null || !settings.HideDisconnected || g.Connected || !g.ConnectionKnown).ToArray(); }

        public static int? OverallPercent(Snapshot snapshot)
        { return Minimum(Groups(snapshot).Where(g => g.Connected).Select(g => g.TrayPercent)); }

        public static string Percent(int? value)
        { return value.HasValue && value >= 0 && value <= 100 ? value + "%" : "—"; }

        public static bool HasLiveBattery(DeviceValue value)
        { return value.ConnectionKnown && value.Connected && value.Percent >= 0 && value.Percent <= 100; }

        public static string BatteryText(DeviceValue value)
        { return HasLiveBattery(value) ? Percent(value.Percent) : "未连接"; }

        public static string Tooltip(DeviceGroup group)
        {
            return group.Name + " · " + group.ConnectionText + "\n" +
                String.Join(" / ", group.Values.Select(v => v.Name + " " + BatteryText(v)));
        }
    }
}
