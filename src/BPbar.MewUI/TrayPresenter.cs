// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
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
    private static readonly Color[] accents = [Color.FromRgb(65,145,246), Color.FromRgb(168,117,238),
        Color.FromRgb(32,170,186), Color.FromRgb(227,141,68), Color.FromRgb(215,112,149)];

    internal void Render(DeviceGroup[] visible, DeviceGroup[] cached, Settings settings)
    {
        int count = settings.SeparateIcons ? Math.Max(1, visible.Length) : 1;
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
            slot.Icon.ToolTipText = "BPbar · " + tip;
            var background = BatteryColors.Level(value, settings.Theme);
            var foreground = background.R * .299 + background.G * .587 + background.B * .114 > 170
                ? Color.FromRgb(30,40,58) : Color.FromRgb(255,255,255);
            var accent = group == null ? Color.FromRgb(80,173,221) : Accent(group);
            if (slot.Last != (value, background, accent, foreground))
            {
                var icon = new IconSource();
                var sources = new List<ImageSource>();
                foreach (int size in new[] {16, 20, 24, 32, 40, 48, 64})
                {
                    var source = ImageSource.FromBgraPixels(size, size, Pixels(size, value, background, accent, foreground));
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

    private static Color Accent(DeviceGroup group)
    {
        uint hash = 2166136261;
        foreach (char c in group.Name) hash = unchecked((hash ^ c) * 16777619);
        return accents[hash % (uint)accents.Length];
    }

    // Pixel-aligned 3×5 glyphs keep 100 readable even at the native 16 px tray size.
    private static readonly string[] digits = ["111101101101111","010110010010111","111001111100111",
        "111001111001111","101101111001001","111100111001111","111100111101111","111001010010010",
        "111101111101111","111101111001111","000000111000000"];

    private static byte[] Pixels(int size, int? percent, Color background, Color accent, Color foreground)
    {
        var pixels = new byte[size * size * 4];
        string text = percent?.ToString(CultureInfo.InvariantCulture) ?? "–";
        int strip = Math.Max(2, size / 8);
        int unitX = Math.Max(1, Math.Min((size - 2) / (text.Length * 4 - 1), (size - strip - 3) / 5));
        int unitY = Math.Max(1, (size - strip - 3) / 5);
        int left = (size - (text.Length * 4 - 1) * unitX) / 2, top = strip + (size - strip - 5 * unitY) / 2;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var color = y < strip ? accent : background;
            if (x >= left && y >= top && y < top + 5 * unitY)
            {
                int column = (x - left) / unitX, index = column / 4;
                if (index < text.Length && column % 4 < 3)
                {
                    int glyph = percent.HasValue ? text[index] - '0' : 10;
                    if (digits[glyph][(y - top) / unitY * 3 + column % 4] == '1') color = foreground;
                }
            }
            int offset = (size * y + x) * 4;
            pixels[offset] = color.B; pixels[offset + 1] = color.G; pixels[offset + 2] = color.R; pixels[offset + 3] = 255;
        }
        return pixels;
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
