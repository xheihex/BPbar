// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Resources;

namespace BPbar.MewUI;

internal sealed class TrayPresenter(Func<ContextMenu> menu, Action<DesktopNative.PixelPoint> show) : IDisposable
{
    private sealed class Slot
    {
        internal TrayIcon Icon;
        internal (int? Percent, Color Background, Color Accent, Color Foreground)? Last;
        internal List<ImageSource> Sources = new();
    }
    private readonly List<Slot> slots = new();

    internal void Render(DeviceGroup[] visible, DeviceGroup[] cached, Settings settings, bool hotkeyUnavailable)
    {
        int count = settings.SeparateIcons ? Math.Max(1, visible.Length) : 1;
        var palette = new BatteryColors(settings.Theme);
        while (slots.Count > count)
        {
            Remove(slots[^1]);
            slots.RemoveAt(slots.Count - 1);
        }
        for (int i = 0; i < count; i++)
        {
            if (slots.Count <= i)
            {
                var icon = new TrayIcon { ContextMenu = menu() };
                icon.Click += e => show(new((int)e.ScreenPosition.X, (int)e.ScreenPosition.Y));
                slots.Add(new Slot { Icon = icon });
            }
            var slot = slots[i];
            var group = settings.SeparateIcons && i < visible.Length ? visible[i] : null;
            int? value = group != null ? group.TrayPercent : DisplayModel.Minimum(cached.Select(g => g.TrayPercent));
            string tip = group != null ? DisplayModel.Tooltip(group) : value.HasValue ? "最低 " + DisplayModel.Percent(value) : "未连接";
            slot.Icon.ToolTipText = "BPbar · " + tip + (hotkeyUnavailable ? "\n面板快捷键不可用，请在设置中重设" : "");
            var background = palette.Level(value);
            var foreground = palette.TrayForeground(value);
            var accent = TrayIconImage.Accent(group, cached);
            if (slot.Last != (value, background, accent, foreground))
            {
                var icon = new IconSource();
                var sources = new List<ImageSource>();
                foreach (int size in TrayIconImage.Sizes)
                {
                    var pixels = TrayIconImage.Draw(Application.Current.GraphicsFactory, size, value, background, accent, foreground);
                    var source = ImageSource.FromBgraPixels(size, size, pixels);
                    sources.Add(source);
                    icon.Add(size, source);
                }
                slot.Icon.Icon = icon;
                foreach (var old in slot.Sources) old.Dispose();
                slot.Sources = sources;
                slot.Last = (value, background, accent, foreground);
            }
            slot.Icon.IsVisible = true;
        }
    }

    private static void Remove(Slot slot)
    {
        slot.Icon.Dispose();
        foreach (var source in slot.Sources) source.Dispose();
    }
    public void Dispose()
    {
        foreach (var slot in slots) Remove(slot);
        slots.Clear();
    }
}
