// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.IO;
using BPbar;

internal static class DisplayTests
{
    internal static void Run(string directory, Action<bool, string> check)
    {
        var legacy = JsonFiles.ParseSettings("{\"SeparateIcons\":false,\"PollSeconds\":1}");
        legacy.Normalize();
        check(!legacy.SeparateIcons && legacy.Theme == "System" && !legacy.HideDisconnected && legacy.PollSeconds == 15,
            "existing settings migrate without losing icon preference");

        var palette = Palette.For("Dark");
        check(palette.Dark && !Palette.For("Light").Dark, "explicit light and dark palettes");
        check(palette.Level(20, true) != palette.Level(21, true) && palette.Level(40, true) != palette.Level(41, true),
            "tray colors change at 20 and 40 percent");
        check(palette.Level(10, false) == palette.Level(null, true), "unknown and disconnected use a neutral tray background");

        using (var strip = new Bitmap(288, 64))
        using (var graphics = Graphics.FromImage(strip))
        {
            graphics.Clear(Color.FromArgb(24, 24, 24));
            int index = 0;
            foreach (int? value in new int?[] { 100, 60, 40, 21, 20, 5, 0, null })
            {
                using var icon = TrayImage.Draw("F", value, true, Color.CornflowerBlue, palette);
                graphics.DrawImageUnscaled(icon, index++ * 36, 16);
            }
            strip.Save(Path.Combine(directory, "tray-levels.png"));
        }

        using (var atlas = new Bitmap(396, 360))
        using (var graphics = Graphics.FromImage(atlas))
        {
            graphics.Clear(Color.FromArgb(24, 24, 24));
            for (int value = 0; value <= 100; value++)
            {
                using var icon = TrayImage.Draw("F", value, true, Color.CornflowerBlue, palette);
                graphics.DrawImageUnscaled(icon, value % 11 * 36, value / 11 * 36);
            }
            atlas.Save(Path.Combine(directory, "tray-0-100.png"));
        }
    }
}
