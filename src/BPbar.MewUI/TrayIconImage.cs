// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using Aprillz.MewUI;
using Aprillz.MewUI.Rendering;
using Aprillz.MewUI.Text;

namespace BPbar.MewUI;

internal static class TrayIconImage
{
    internal static ReadOnlySpan<int> Sizes => [16, 20, 24, 28, 32, 36, 40, 48, 56, 64];
    internal static readonly Color SummaryAccent = Color.FromRgb(80, 173, 221);

    internal static Color Accent(DeviceGroup group, DeviceGroup[] cached)
    {
        if (group == null) return SummaryAccent;
        bool multi = group.Values.Length > 1;
        var baseColor = multi ? Color.FromRgb(65, 145, 246) : Color.FromRgb(168, 117, 238);
        int index = 0;
        // The full history stays in discovery order when hidden cards or tray slots change.
        foreach (var device in cached)
        {
            if ((device.Values.Length > 1) != multi) continue;
            bool match = string.IsNullOrEmpty(group.Address)
                ? string.Equals(device.Name, group.Name, StringComparison.Ordinal)
                : string.Equals(device.Address, group.Address, StringComparison.OrdinalIgnoreCase);
            if (match) break;
            index++;
        }
        if (index == 0) return baseColor;
        // Rotate by the golden angle so adjacent devices stay far apart on the color wheel.
        var hsv = HsvColor.FromColor(baseColor);
        return HsvColor.HsvToRgb((hsv.H + index * 137.508f) % 360, hsv.S, hsv.V);
    }

    internal static byte[] Draw(IGraphicsFactory factory, int size, int? percent, Color body, Color accent, Color foreground)
    {
        var text = percent?.ToString(CultureInfo.InvariantCulture) ?? "—";
        double fontSize = size * (percent == 100 ? 13.5 : 17) / 28;
        var layout = factory.TextEngine.CreateLayout(new TextLayoutRequest
        {
            Text = text.AsMemory(),
            DefaultStyle = new TextRunStyle("Segoe UI", fontSize, FontWeight.Bold)
        });
        using var surface = factory.CreateSurface(RenderSurfaceDescriptor.CpuPixels(size, size, premultiplied: true));
        using (var context = factory.CreateContext(surface))
        {
            context.BeginFrame(surface);
            try
            {
                context.Clear(body);
                context.FillRectangle(new Rect(0, 0, size, size / 8d), accent);
                var origin = new Point((size - layout.MeasuredSize.Width) / 2, size * 16d / 28 - layout.ContentHeight / 2);
                context.Text.Draw(layout, origin, new TextDrawOptions(foreground));
            }
            finally { context.EndFrame(); }
        }
        var pixels = new byte[size * size * 4];
        if (!factory.TryReadPixels(surface, pixels, size * 4))
            throw new InvalidOperationException("无法读取托盘图标像素。");
        return pixels;
    }
}
