// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal static class NativeRoundedDrawing
{
    private static readonly Lazy<nuint> startup = new(Start);

    internal static bool TryDraw(nint dc, Rect rect, int diameter, uint fill, uint outline)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return true;
        if (startup.Value == 0) return false;
        int size = Math.Min(diameter, Math.Min(rect.Width - 1, rect.Height - 1));
        if (size < 2 || GdipCreateFromHDC(dc, out nint graphics) != 0) return false;

        nint path = 0, brush = 0, pen = 0;
        try
        {
            if (GdipSetSmoothingMode(graphics, 4) != 0 || GdipCreatePath(0, out path) != 0 ||
                GdipCreateSolidFill(ToArgb(fill), out brush) != 0) return false;

            int right = rect.Right - 1 - size;
            int bottom = rect.Bottom - 1 - size;
            if (GdipAddPathArcI(path, rect.Left, rect.Top, size, size, 180, 90) != 0 ||
                GdipAddPathArcI(path, right, rect.Top, size, size, 270, 90) != 0 ||
                GdipAddPathArcI(path, right, bottom, size, size, 0, 90) != 0 ||
                GdipAddPathArcI(path, rect.Left, bottom, size, size, 90, 90) != 0 ||
                GdipClosePathFigure(path) != 0 || GdipFillPath(graphics, brush, path) != 0) return false;

            if (outline == fill) return true;
            return GdipCreatePen1(ToArgb(outline), 1, 2, out pen) == 0 && GdipDrawPath(graphics, pen, path) == 0;
        }
        finally
        {
            if (pen != 0) GdipDeletePen(pen);
            if (brush != 0) GdipDeleteBrush(brush);
            if (path != 0) GdipDeletePath(path);
            GdipDeleteGraphics(graphics);
        }
    }

    private static uint ToArgb(uint colorRef) => 0xFF000000u | ((colorRef & 0xFF) << 16) | (colorRef & 0xFF00) | (colorRef >> 16);

    private static nuint Start()
    {
        var input = new StartupInput { Version = 1, SuppressExternalCodecs = 1 };
        if (GdiplusStartup(out nuint token, in input, 0) != 0) return 0;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => GdiplusShutdown(token);
        return token;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInput
    {
        public uint Version;
        public nint DebugCallback;
        public int SuppressBackgroundThread, SuppressExternalCodecs;
    }

    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdiplusStartup(out nuint token, in StartupInput input, nint output);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern void GdiplusShutdown(nuint token);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipCreateFromHDC(nint dc, out nint graphics);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipDeleteGraphics(nint graphics);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipSetSmoothingMode(nint graphics, int smoothingMode);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipCreatePath(int fillMode, out nint path);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipDeletePath(nint path);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipAddPathArcI(nint path, int x, int y, int width, int height, float start, float sweep);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipClosePathFigure(nint path);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipCreateSolidFill(uint argb, out nint brush);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipDeleteBrush(nint brush);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipCreatePen1(uint argb, float width, int unit, out nint pen);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipDeletePen(nint pen);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipFillPath(nint graphics, nint brush, nint path);
    [DllImport("gdiplus.dll", ExactSpelling = true)] private static extern int GdipDrawPath(nint graphics, nint pen, nint path);
}
