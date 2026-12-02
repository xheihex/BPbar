// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using Microsoft.Win32;

namespace BPbar
{
    internal sealed class Palette
    {
        public bool Dark { get; private init; }
        public static Palette For(string theme)
        {
            bool dark = theme == "Dark";
            if (theme == "System")
            {
                try { using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) dark = key != null && Convert.ToInt32(key.GetValue("AppsUseLightTheme", 1)) == 0; }
                catch { dark = false; }
            }
            return new Palette { Dark = dark };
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
