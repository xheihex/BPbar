// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace BPbar
{
    internal sealed class TrayIcons : IDisposable
    {
        private readonly List<NotifyIcon> icons = new();
        private readonly Action showPanel, showMenu;

        public TrayIcons(Action showPanel, Action showMenu)
        {
            this.showPanel = showPanel;
            this.showMenu = showMenu;
        }

        public void Render(Snapshot snapshot, Settings settings, Palette palette)
        {
            DeviceGroup[] groups = DisplayModel.VisibleGroups(snapshot, settings);
            DeviceGroup[] cachedGroups = DisplayModel.CachedGroups(snapshot, settings);
            string details = String.Join(" / ", cachedGroups.Select(g =>
                g.Name + " " + (g.TrayPercent.HasValue ? DisplayModel.Percent(g.TrayPercent) : "未连接")));
            int count = settings.SeparateIcons ? Math.Max(1, groups.Length) : 1;
            for (int i = 0; i < Math.Max(icons.Count, count); i++)
            {
                if (i == icons.Count)
                {
                    var added = new NotifyIcon();
                    added.MouseClick += (s, e) =>
                    {
                        if (e.Button == MouseButtons.Left) showPanel();
                        else if (e.Button == MouseButtons.Right) showMenu();
                    };
                    icons.Add(added);
                }
                NotifyIcon icon = icons[i];
                if (i >= count) { icon.Visible = false; continue; }

                DeviceGroup group = settings.SeparateIcons && i < groups.Length ? groups[i] : null;
                int? percent = group == null ? DisplayModel.OverallPercent(snapshot) : group.TrayPercent;
                bool connected = group == null ? cachedGroups.Any(g => g.Connected) : group.Connected;
                string device = group == null ? "B" : group.Letter;
                var previous = icon.Icon;
                icon.Icon = TrayImage.Create(device, percent, connected, Palette.TrayAccent(device), palette);
                if (previous != null) previous.Dispose();

                string summary = percent.HasValue ? "最低 " + DisplayModel.Percent(percent) : "未连接";
                string text = snapshot == null ? "BPbar · 正在读取" :
                    group != null ? "BPbar · " + DisplayModel.Tooltip(group) :
                    "BPbar · " + summary + (details.Length == 0 ? "" : "\n" + details);
                icon.Text = text.Length > 63 ? text.Substring(0, 63) : text;
                icon.Visible = true;
            }
        }

        public void Dispose()
        {
            foreach (NotifyIcon icon in icons)
            {
                icon.Visible = false;
                var image = icon.Icon;
                icon.Dispose();
                if (image != null) image.Dispose();
            }
        }
    }
}
