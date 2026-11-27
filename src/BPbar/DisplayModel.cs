// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Linq;
using Microsoft.Win32;

namespace BPbar
{
    internal sealed class DeviceGroup
    {
        public string Name, Letter, Address;
        public Color Accent;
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
                new DeviceGroup { Name="HUAWEI FreeClip", Letter="F", Address=earbudAddress, Accent=Color.FromArgb(65,145,246), Values=values.Take(3).ToArray() },
                new DeviceGroup { Name="Logitech K380", Letter="K", Address=keyboardAddress, Accent=Color.FromArgb(168,117,238), Values=values.Skip(3).ToArray() }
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

    internal sealed class Palette
    {
        public bool Dark;
        public Color Background, Card, Text, Muted, Border, Track, Button;
        public static Palette For(string theme)
        {
            bool dark = theme == "Dark";
            if (theme == "System")
            {
                try { using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) dark = key != null && Convert.ToInt32(key.GetValue("AppsUseLightTheme", 1)) == 0; }
                catch { dark = false; }
            }
            return dark
                ? new Palette { Dark=true, Background=Color.FromArgb(23,26,32), Card=Color.FromArgb(34,38,46), Text=Color.FromArgb(239,242,248), Muted=Color.FromArgb(150,158,173), Border=Color.FromArgb(58,64,76), Track=Color.FromArgb(60,66,79), Button=Color.FromArgb(46,53,66) }
                : new Palette { Background=Color.FromArgb(244,247,251), Card=Color.White, Text=Color.FromArgb(30,40,58), Muted=Color.FromArgb(110,121,139), Border=Color.FromArgb(219,226,236), Track=Color.FromArgb(229,235,242), Button=Color.FromArgb(233,239,248) };
        }

        public Color Level(int? percent, bool connected)
        {
            if (!connected || !percent.HasValue) return Dark ? Color.FromArgb(81,88,103) : Color.FromArgb(207,215,226);
            return percent <= 20 ? Color.FromArgb(190,53,65) : percent <= 40 ? Color.FromArgb(157,100,16) : Color.FromArgb(24,123,86);
        }

    }
}
