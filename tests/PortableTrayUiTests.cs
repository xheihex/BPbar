// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal static partial class PortableUiTests
{
    private static void RunTrayChecks(Action<bool, string> check)
    {
        NativeTray.CheckIconsAndCallbacks(check);
        PortableWindow.CheckMenuGeometry(check);
    }
}

internal sealed unsafe partial class NativeTray
{
    internal static void CheckIconsAndCallbacks(Action<bool, string> check)
    {
        Palette palette = Palette.For("Dark");
        int[] levels = [0, 20, 21, 40, 41, 100];
        uint[] backgrounds = [0xBE3541, 0xBE3541, 0x9D6410, 0x9D6410, 0x187B56, 0x187B56];
        uint[][] rendered = levels.Select(percent => ReadIcon("F", percent, true, palette)).ToArray();
        check(rendered.Select((pixels, i) => (pixels[31 * 32 + 1] & 0xFFFFFF) == backgrounds[i]).All(matches => matches),
            "tray icon colors cover the 0, 20/21, 40/41 and 100 thresholds");
        check(Glyphs(rendered[0]) == 1 && Glyphs(rendered[^1]) == 3, "0 and 100 fit in the rendered tray icon");
        uint[] keyboard = ReadIcon("K", null, false, palette);
        check((rendered[0][1] & 0xFFFFFF) == (uint)(Palette.TrayAccent("F").ToArgb() & 0xFFFFFF) &&
            (keyboard[1] & 0xFFFFFF) == (uint)(Palette.TrayAccent("K").ToArgb() & 0xFFFFFF) &&
            (keyboard[31 * 32 + 1] & 0xFFFFFF) == (uint)(palette.Level(null, false).ToArgb() & 0xFFFFFF) && Glyphs(keyboard) == 1,
            "each device has a distinct stripe and the disconnected icon has a neutral dash");

        using var tray = new NativeTray(0);
        tray.added[1] = tray.version4[1] = true;
        nuint point = unchecked((ushort)-1350) | (unchecked((uint)(ushort)-10) << 16);
        nint notification = (nint)((2u << 16) | KeySelect);
        TrayNotification key = tray.Notification(point, notification);
        check(key.IconId == 2 && key.Message == KeySelect && key.Anchor.X == -1350 && key.Anchor.Y == -10,
            "tray keyboard notification retains its icon and signed work-area coordinates");
        tray.Reset();
        check(tray.Notification(point, notification).Message == 0, "Explorer reset drops stale tray callbacks");

        static int Glyphs(uint[] pixels)
        {
            bool previous = false;
            int count = 0;
            for (int x = 0; x < 32; x++)
            {
                bool ink = false;
                for (int y = 4; y < 30 && !ink; y++)
                {
                    uint color = pixels[y * 32 + x];
                    ink = (color & 0xFF) > 205 && ((color >> 8) & 0xFF) > 205 && ((color >> 16) & 0xFF) > 205;
                }
                if (ink && !previous) count++;
                previous = ink;
            }
            return count;
        }
    }

    private static uint[] ReadIcon(string device, int? percent, bool connected, Palette palette)
    {
        nint icon = MakeIcon(new IconContent(device, percent, connected, palette.Dark, ""), palette);
        if (icon == 0) throw new InvalidOperationException("Could not render tray icon.");
        try
        {
            if (!ReadIconBitmaps(icon, out IconInfo info)) throw new InvalidOperationException("Could not copy tray icon.");
            nint dc = CreateCompatibleDC(0);
            try
            {
                var pixels = new uint[32 * 32];
                var format = new BitmapInfo { Size = (uint)sizeof(BitmapInfo), Width = 32, Height = -32, Planes = 1, BitCount = 32 };
                fixed (uint* output = pixels)
                    if (ReadIconPixels(dc, info.Color, 0, 32, output, ref format, 0) != 32)
                        throw new InvalidOperationException("Could not read tray icon pixels.");
                return pixels;
            }
            finally
            {
                DeleteDC(dc);
                DeleteObject(info.Color);
                DeleteObject(info.Mask);
            }
        }
        finally { DestroyIcon(icon); }
    }

    [DllImport("user32.dll", EntryPoint = "GetIconInfo")] private static extern bool ReadIconBitmaps(nint icon, out IconInfo info);
    [DllImport("gdi32.dll", EntryPoint = "GetDIBits")]
    private static extern int ReadIconPixels(nint dc, nint bitmap, uint first, uint rows, uint* output, ref BitmapInfo format, uint mode);
}

internal sealed partial class PortableWindow
{
    internal static void CheckMenuGeometry(Action<bool, string> check)
    {
        var work = new Rect(-1800, -140, -100, 990);
        var anchor = new Point(work.Right - 1, work.Bottom - 1);
        bool scalesFit = new[] { 96, 120, 144, 192 }.All(dpi =>
        {
            Rect menu = MenuBounds(anchor, work, dpi);
            int shadow = Px(MenuShadowSpace, dpi);
            return menu.Width == Px(MenuWidth, dpi) && menu.Height == Px(MenuHeight, dpi) &&
                menu.Left >= work.Left + shadow && menu.Top >= work.Top + shadow &&
                menu.Right <= work.Right - shadow && menu.Bottom <= work.Bottom - shadow;
        });
        check(scalesFit, "menu fits the work area and reserves shadow insets at all four scales");
        Rect shortWork = new(0, 0, 520, 340);
        Rect shortMenu = MenuBounds(new Point(519, 339), shortWork, 192);
        check(shortMenu.Width == 520 && shortMenu.Height == 340 &&
            MenuY(menuRowTops[^1] + 36, shortMenu.Height, 192) < shortMenu.Height,
            "short work area keeps all five menu commands inside the popup");
    }
}
