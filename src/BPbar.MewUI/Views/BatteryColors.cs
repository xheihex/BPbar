// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using Aprillz.MewUI;
using Microsoft.Win32;

namespace BPbar.MewUI;

internal sealed class BatteryColors
{
    internal readonly Color Surface, Card, Outline, Frame, Text, Muted, Error, Selected, Accent, Track;
    private readonly bool contrast, dark;

    internal BatteryColors(string theme)
    {
        var hc = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
        contrast = SystemParametersInfo(0x42, hc.Size, ref hc, 0) && (hc.Flags & 1) != 0;
        dark = theme == "Dark" || theme == "System" && IsSystemDark();
        Color Pick(uint light, uint night, int system) =>
            contrast ? SystemColor(system) : Color.FromArgb(0xff000000 | (dark ? night : light));
        Surface = Pick(0xf4f7fb, 0x171a20, 5);
        Card = Pick(0xffffff, 0x22262e, 5);
        Outline = Pick(0xdbe2ec, 0x3a404c, 8);
        Frame = Pick(0xa2b1c4, 0x515f73, 8);
        Text = Pick(0x1e283a, 0xeff2f8, 8);
        Muted = Pick(0x526077, 0x969ead, 8);
        Error = Pick(0x9f2636, 0xef7782, 8);
        Selected = Pick(0xe9f0f8, 0x323b48, 5);
        Accent = Pick(0x08758b, 0x6dcdde, 13);
        Track = Pick(0xcfd7e2, 0x515867, 17);
    }

    internal (Color Ink, Color Tint, Color Edge, Color Badge, Color Symbol) Audio(bool available, bool selected)
    {
        if (contrast) return (Text, Card, Outline, Text, Card);
        Color Pick(uint light, uint night) => Color.FromArgb(0xff000000 | (dark ? night : light));
        if (selected) return (Pick(0x116b49, 0x7de1b8), Pick(0xdcf5e9, 0x183e32),
            Pick(0x77c7a3, 0x387c61), Color.FromRgb(19, 129, 87), Color.White);
        if (available) return (Pick(0x885900, 0xffdc6f), Pick(0xfff2be, 0x45391e),
            Pick(0xe6ba32, 0xab8637), Color.FromRgb(255, 207, 53), Color.FromRgb(75, 50, 0));
        return (Pick(0x636e80, 0xb7c0ce), Pick(0xedf0f4, 0x343b46),
            Pick(0xcbd3de, 0x596372), Pick(0x687488, 0x495465), Color.White);
    }

    // Shared with notification-area rendering, including the 0%, 20/21 and 40/41 boundaries.
    internal static Color Level(int? percent, string theme) => new BatteryColors(theme).Level(percent);

    internal Color Level(int? percent)
    {
        if (percent is not (>= 0 and <= 100)) return Track;
        if (contrast) return SystemColor(13);
        return Color.FromArgb(percent <= 20 ? 0xffbe3541u : percent <= 40 ? 0xff9d6410u : 0xff187b56u);
    }

    internal Color TrayForeground(int? percent)
    {
        if (percent is >= 0 and <= 100) return contrast ? SystemColor(14) : Color.White;
        return Track.R * .299 + Track.G * .587 + Track.B * .114 > 170
            ? Color.FromRgb(30, 40, 58) : Color.White;
    }

    private static bool IsSystemDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }

    private static Color SystemColor(int index)
    {
        uint rgb = GetSysColor(index);
        return new Color((byte)rgb, (byte)(rgb >> 8), (byte)(rgb >> 16));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrast { public uint Size, Flags; public IntPtr Scheme; }
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint size, ref HighContrast value, uint flags);
    [DllImport("user32.dll")]
    private static extern uint GetSysColor(int index);
}
