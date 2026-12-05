// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Aprillz.MewUI;
using Aprillz.MewUI.Headless;
using BPbar;
using BPbar.MewUI;
using Drawing = System.Drawing;

internal static class MewUiTrayTests
{
    internal static void Run(HeadlessSession session, string output, Action<bool, string> check)
    {
        var headphones = Device("A", 3);
        var keyboard = Device("B", 1);
        var mouse = Device("C", 1);
        DeviceGroup[] history = [headphones, keyboard, mouse];
        var summary = TrayIconImage.Accent(null, history);
        var multi = TrayIconImage.Accent(headphones, history);
        var single = TrayIconImage.Accent(keyboard, history);
        check(summary == Color.FromRgb(80, 173, 221) && multi == Color.FromRgb(65, 145, 246)
            && single == Color.FromRgb(168, 117, 238), "tray roles match the three SVG prototype stripes");
        var mouseAccent = TrayIconImage.Accent(mouse, history);
        mouse.Name = "renamed";
        var longHistory = history.Concat(Enumerable.Range(1, 16).Select(i => Device("accessory" + i, 1))).ToArray();
        check(mouseAccent != single && mouseAccent == TrayIconImage.Accent(mouse, longHistory)
            && longHistory.Select(device => TrayIconImage.Accent(device, longHistory)).Distinct().Count() == longHistory.Length,
            "additional devices keep distinct stripes as devices are added or renamed");

        int?[] examples = [0, 18, 35, 81, 100, null, null];
        Color[] accents = [summary, multi, single, summary, multi, single, single];
        string[] headings = ["0", "18", "35", "81", "100", "Dark —", "Light —"];
        int[] sizes = TrayIconImage.Sizes.ToArray();
        using var sheet = new Drawing.Bitmap(80 + examples.Length * 76, 38 + sizes.Sum(size => size + 10));
        using var graphics = Drawing.Graphics.FromImage(sheet);
        using var font = new Drawing.Font("Segoe UI", 13, Drawing.GraphicsUnit.Pixel);
        graphics.Clear(Drawing.Color.FromArgb(35, 39, 47));
        for (int column = 0; column < headings.Length; column++)
            graphics.DrawString(headings[column], font, Drawing.Brushes.White, 80 + column * 76, 8);
        var light = new BatteryColors("Light");
        var dark = new BatteryColors("Dark");
        int row = 35;
        foreach (int size in sizes)
        {
            graphics.DrawString(size + " px", font, Drawing.Brushes.White, 8, row + (size - 16) / 2);
            for (int column = 0; column < examples.Length; column++)
            {
                int? value = examples[column];
                var palette = column == examples.Length - 1 ? light : dark;
                var body = palette.Level(value);
                var foreground = palette.TrayForeground(value);
                var accent = accents[column];
                var pixels = session.Run(() => TrayIconImage.Draw(Application.Current.GraphicsFactory, size,
                    value, body, accent, foreground));
                using var icon = Bitmap(pixels, size);
                graphics.DrawImageUnscaled(icon, 80 + column * 76, row);
                CheckPixels(icon, body, accent, foreground, value);
            }
            check(true, $"{size} px tray tiles have full-width stripes and centered, antialiased, unclipped glyphs");
            row += size + 10;
        }
        sheet.Save(Path.Combine(output, "tray-icons.png"), Drawing.Imaging.ImageFormat.Png);
        ComparePrototype(session, check);

        var signatures = new HashSet<string>();
        for (int value = 0; value <= 100; value++)
        {
            byte[] pixels = session.Run(() => TrayIconImage.Draw(Application.Current.GraphicsFactory, 16, value,
                Color.FromRgb(24, 123, 86), summary, Color.White));
            signatures.Add(Convert.ToHexString(SHA256.HashData(pixels)));
        }
        check(signatures.Count == 101, "each percentage from 0 to 100 has a distinct 16 px glyph image");
    }

    private static void ComparePrototype(HeadlessSession session, Action<bool, string> check)
    {
        using var reference = new Drawing.Bitmap(Path.Combine(AppContext.BaseDirectory, "prototype.png"));
        double scale = reference.Width / 1364d;
        int size = (int)Math.Round(28 * scale);
        var examples = new (int? Value, int RowY)[] { (18, 1142), (35, 1186), (81, 1230), (null, 1274) };
        foreach (var (value, rowY) in examples)
        {
            int left = (int)Math.Round(740 * scale), top = (int)Math.Round(rowY * scale);
            var expectedBody = reference.GetPixel(left, top + size - 1);
            var body = Color.FromRgb(expectedBody.R, expectedBody.G, expectedBody.B);
            byte[] pixels = session.Run(() => TrayIconImage.Draw(Application.Current.GraphicsFactory,
                size, value, body, TrayIconImage.SummaryAccent, Color.White));
            using var actual = Bitmap(pixels, size);
            int overlap = 0, union = 0;
            for (int y = (int)Math.Ceiling(size / 8d); y < size; y++)
            for (int x = 0; x < size; x++)
            {
                bool renderedInk = IsWhiteInk(actual.GetPixel(x, y));
                bool prototypeInk = IsWhiteInk(reference.GetPixel(left + x, top + y));
                if (renderedInk && prototypeInk) overlap++;
                if (renderedInk || prototypeInk) union++;
            }
            // DirectWrite and the SVG rasterizer may threshold antialiased edge pixels differently.
            double similarity = overlap / (double)union;
            check(similarity >= .78 && actual.GetPixel(0, 0) == reference.GetPixel(left, top),
                $"prototype {value?.ToString() ?? "—"} glyph overlap {similarity:P0}, matching stripe");
        }

        static bool IsWhiteInk(Drawing.Color c) => Math.Min(c.R, Math.Min(c.G, c.B)) > 172;
    }

    private static DeviceGroup Device(string address, int units) =>
        new() { Address = address, Name = address, Values = new DeviceValue[units] };

    private static Drawing.Bitmap Bitmap(byte[] pixels, int size)
    {
        var image = new Drawing.Bitmap(size, size, PixelFormat.Format32bppArgb);
        var bits = image.LockBits(new Drawing.Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, image.PixelFormat);
        try { Marshal.Copy(pixels, 0, bits.Scan0, pixels.Length); }
        finally { image.UnlockBits(bits); }
        return image;
    }

    private static void CheckPixels(Drawing.Bitmap icon, Color body, Color accent, Color foreground, int? value)
    {
        int size = icon.Width;
        int left = size, right = -1, top = size, bottom = -1, blended = 0;
        int bodyArgb = Drawing.Color.FromArgb(body.R, body.G, body.B).ToArgb();
        int accentArgb = Drawing.Color.FromArgb(accent.R, accent.G, accent.B).ToArgb();
        int foregroundArgb = Drawing.Color.FromArgb(foreground.R, foreground.G, foreground.B).ToArgb();
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var pixel = icon.GetPixel(x, y);
            int argb = pixel.ToArgb();
            if (pixel.A != 255 || (y < size / 8 && argb != accentArgb))
                throw new InvalidDataException($"{size}px tray tile has a transparent pixel or incomplete stripe at {x},{y}");
            if (y < Math.Ceiling(size / 8d) || argb == bodyArgb) continue;
            if (x == 0 || y == size - 1 || x == size - 1)
                throw new InvalidDataException($"{size}px {value} glyph touches the tile edge at {x},{y}");
            if (argb != foregroundArgb) blended++;
            if (Math.Max(Math.Abs(pixel.R - body.R), Math.Abs(pixel.B - body.B)) < 12) continue;
            left = Math.Min(left, x); right = Math.Max(right, x);
            top = Math.Min(top, y); bottom = Math.Max(bottom, y);
        }
        if (right < left || Math.Abs((left + right + 1) / 2d - size / 2d) > size * .12
            || Math.Abs((top + bottom + 1) / 2d - size * 16d / 28) > size * .13
            || (value.HasValue && blended < 2) || (!value.HasValue && right - left <= bottom - top))
            throw new InvalidDataException($"{size}px {value} glyph bounds ({left},{top})-({right},{bottom}), blended {blended}");
    }
}
