// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using Microsoft.Win32;

namespace BPbar
{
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

        public static Color TrayAccent(string device)
        {
            if (device == "F") return Color.FromArgb(65, 145, 246);
            if (device == "K") return Color.FromArgb(168, 117, 238);
            return Color.FromArgb(80, 173, 221);
        }
    }
}
