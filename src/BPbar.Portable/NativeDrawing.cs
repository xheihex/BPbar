// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal static class NativeDrawing
{
    internal static uint ColorRef(Color color) => (uint)(color.R | (color.G << 8) | (color.B << 16));
    internal static uint ColorRef(int rgb) => (uint)(((rgb & 0xff) << 16) | (rgb & 0xff00) | (rgb >> 16));
    internal static nint Font(int pixels, bool bold) => Font(pixels, bold ? 700 : 400, "Segoe UI");

    internal static nint Font(int pixels, int weight, string family) => CreateFont(-pixels, 0, 0, 0, weight,
        0, 0, 0, 1, 0, 0, 4, 0, family);

    internal static void Fill(nint dc, Rect bounds, uint color)
    {
        nint brush = CreateSolidBrush(color);
        try { FillRect(dc, in bounds, brush); }
        finally { DeleteObject(brush); }
    }

    internal static void Rounded(nint dc, Rect bounds, int diameter, uint fill, uint outline)
    {
        if (NativeRoundedDrawing.TryDraw(dc, bounds, diameter, fill, outline)) return;
        nint brush = CreateSolidBrush(fill);
        nint pen = CreatePen(0, 1, outline);
        nint oldBrush = SelectObject(dc, brush), oldPen = SelectObject(dc, pen);
        try { RoundRect(dc, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, diameter, diameter); }
        finally
        {
            SelectObject(dc, oldPen);
            SelectObject(dc, oldBrush);
            DeleteObject(pen);
            DeleteObject(brush);
        }
    }

    internal static void Text(nint dc, nint font, string text, Rect bounds, uint color, uint flags = SingleLine | AlignMiddle)
    {
        if (String.IsNullOrEmpty(text)) return;
        nint oldFont = SelectObject(dc, font);
        try
        {
            SetBkMode(dc, 1);
            SetTextColor(dc, color);
            DrawText(dc, text, text.Length, ref bounds, flags | NoPrefix | EndEllipsis);
        }
        finally { SelectObject(dc, oldFont); }
    }

    internal static void BufferedPaint(nint window, Action<nint, Rect> render)
    {
        nint target = BeginPaint(window, out PaintInfo paint);
        try
        {
            if (target == 0 || !GetClientRect(window, out Rect bounds) || bounds.Width <= 0 || bounds.Height <= 0) return;
            nint buffer = CreateCompatibleDC(target);
            nint bitmap = CreateCompatibleBitmap(target, bounds.Width, bounds.Height);
            if (buffer == 0 || bitmap == 0)
            {
                if (bitmap != 0) DeleteObject(bitmap);
                if (buffer != 0) DeleteDC(buffer);
                render(target, bounds);
                return;
            }

            nint pastBitmap = SelectObject(buffer, bitmap);
            try
            {
                render(buffer, bounds);
                BitBlt(target, 0, 0, bounds.Width, bounds.Height, buffer, 0, 0, 0x00CC0020);
            }
            finally
            {
                SelectObject(buffer, pastBitmap);
                DeleteObject(bitmap);
                DeleteDC(buffer);
            }
        }
        finally { EndPaint(window, in paint); }
    }
}

internal readonly struct SurfaceColors
{
    public readonly bool HighContrast;
    public readonly uint Window, Card, Field, Outline, PanelOutline, Text, Secondary, Button, Hover, Pressed, Track, Error, Accent;
    public readonly uint Battery, BatteryPaused, BatteryError, ChoiceField, ChoicePopup, ChoiceSelection, ChoiceIndicator;
    public readonly uint HoverText, DisabledText;

    public SurfaceColors(bool dark) : this(dark, ReadHighContrast()) { }

    internal SurfaceColors(bool dark, bool highContrast)
    {
        HighContrast = highContrast;
        if (highContrast)
        {
            Window = Card = Field = ChoiceField = ChoicePopup = GetSysColor(5); // COLOR_WINDOW
            Outline = PanelOutline = Text = Secondary = Battery = BatteryPaused = Error = GetSysColor(8); // COLOR_WINDOWTEXT
            Hover = Pressed = GetSysColor(13); // COLOR_HIGHLIGHT
            HoverText = GetSysColor(14); // COLOR_HIGHLIGHTTEXT
            Button = ChoiceSelection = GetSysColor(15); // COLOR_BTNFACE
            DisabledText = Track = GetSysColor(17); // COLOR_GRAYTEXT
            Accent = ChoiceIndicator = BatteryError = GetSysColor(26); // COLOR_HOTLIGHT
            return;
        }

        Window = NativeDrawing.ColorRef(dark ? 0x171A20 : 0xF4F7FB);
        Card = NativeDrawing.ColorRef(dark ? 0x22262E : 0xFFFFFF);
        Field = NativeDrawing.ColorRef(dark ? 0x1B2028 : 0xF1F5FA);
        Outline = NativeDrawing.ColorRef(dark ? 0x3A404C : 0xDBE2EC);
        PanelOutline = NativeDrawing.ColorRef(dark ? 0x515F73 : 0xA2B1C4);
        Text = NativeDrawing.ColorRef(dark ? 0xEFF2F8 : 0x1E283A);
        Secondary = NativeDrawing.ColorRef(dark ? 0x969EAD : 0x526077);
        Button = NativeDrawing.ColorRef(dark ? 0x2E3542 : 0xE9EFF8);
        Hover = NativeDrawing.ColorRef(dark ? 0x303A49 : 0xDFE8F4);
        Pressed = NativeDrawing.ColorRef(dark ? 0x3B485C : 0xD2E0F2);
        Track = NativeDrawing.ColorRef(dark ? 0x3C424F : 0xE5EBF2);
        Error = NativeDrawing.ColorRef(dark ? 0xEF7782 : 0x9F2636);
        Accent = NativeDrawing.ColorRef(dark ? 0x4191F6 : 0x2564AC);
        Battery = NativeDrawing.ColorRef(dark ? 0x48B893 : 0x187B56);
        BatteryPaused = NativeDrawing.ColorRef(dark ? 0xF1B858 : 0x9D6410);
        BatteryError = NativeDrawing.ColorRef(dark ? 0xEF7782 : 0xBE3541);
        ChoiceField = NativeDrawing.ColorRef(dark ? 0x2D343F : 0xF1F5FA);
        ChoicePopup = NativeDrawing.ColorRef(dark ? 0x272D36 : 0xF8FAFD);
        ChoiceSelection = NativeDrawing.ColorRef(dark ? 0x323B48 : 0xE9F0F8);
        ChoiceIndicator = NativeDrawing.ColorRef(dark ? 0x6DCDDE : 0x08758B);
        HoverText = Text;
        DisabledText = Secondary;
    }

    private static bool ReadHighContrast()
    {
        var settings = new HighContrastSetting { Size = (uint)Marshal.SizeOf<HighContrastSetting>() };
        // SPI_GETHIGHCONTRAST; read-only so an explicit BPbar theme still respects the system accessibility mode.
        return SystemParametersInfo(0x0042, settings.Size, ref settings, 0) && (settings.Flags & 1) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrastSetting
    {
        public uint Size, Flags;
        public nint Scheme;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, ref HighContrastSetting value, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetSysColor(int index);
}
