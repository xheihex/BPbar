// SPDX-License-Identifier: MIT
using System;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal sealed unsafe partial class NativeTray(nint window) : IDisposable
{
    internal const uint Callback = App + 2;
    private const uint Add = 0, Modify = 1, Delete = 2, SetShellFocus = 3, SetVersion = 4;
    private const uint LeftRelease = 0x0202, RightRelease = 0x0205, Select = 0x0400, KeySelect = 0x0401;
    private readonly bool[] added = new bool[2];
    private readonly bool[] version4 = new bool[2];
    private readonly IconContent[] displayed = new IconContent[2];
    private readonly record struct IconContent(string Letter, int? Percent, bool Connected, bool Dark, string Tip);
    internal readonly record struct TrayNotification(uint Message, Point Anchor, uint IconId);

    public void Render(IReadOnlyList<DeviceGroup> groups, IReadOnlyList<DeviceGroup> cachedGroups,
        Settings settings, Palette palette, bool waiting)
    {
        string details = String.Join(" / ", cachedGroups.Select(g => g.Name + " " +
            (g.TrayPercent.HasValue ? DisplayModel.Percent(g.TrayPercent) : "未连接")));
        int count = settings.SeparateIcons ? Math.Max(1, groups.Count) : 1;
        for (int i = 0; i < added.Length; i++)
        {
            if (i >= count) { Remove(i); continue; }
            DeviceGroup group = settings.SeparateIcons && i < groups.Count ? groups[i] : null;
            int? percent = group == null ? DisplayModel.Minimum(cachedGroups.Select(item => item.TrayPercent)) : group.TrayPercent;
            bool connected = group == null ? cachedGroups.Any(item => item.Connected) : group.Connected;
            string summary = percent.HasValue ? "最低 " + DisplayModel.Percent(percent) : "未连接";
            string tip = waiting ? "BPbar · 正在读取" : group != null ? "BPbar · " + DisplayModel.Tooltip(group) :
                "BPbar · " + summary + (details.Length == 0 ? "" : "\n" + details);
            var content = new IconContent(group?.Letter ?? "B", percent, connected, palette.Dark, tip);
            if (!added[i] || displayed[i] != content) Set(i, content, palette);
        }
    }

    public void Reset()
    {
        Array.Clear(added);
        Array.Clear(version4);
    }

    public TrayNotification Notification(nuint wParam, nint lParam)
    {
        int packedId = High(lParam);
        bool packed = packedId > 0 && packedId <= version4.Length && version4[packedId - 1];
        uint iconId = packed ? (uint)packedId : (uint)wParam;
        uint message = packed ? (uint)Low(lParam) : (uint)lParam;
        if (iconId == 0 || iconId > added.Length || !added[iconId - 1] ||
            message is not (LeftRelease or RightRelease or Select or KeySelect or ContextMenu)) return default;

        // The Shell leaves wParam undefined for WM_CONTEXTMENU. The actual icon
        // rectangle also keeps keyboard actions on the notification area's monitor.
        bool hasPoint;
        Point point;
        if (packed && message != ContextMenu)
        {
            point = UnpackPoint((nint)wParam);
            hasPoint = true;
        }
        else hasPoint = GetCursorPos(out point);

        var identifier = new NotifyIconIdentifier { Size = (uint)sizeof(NotifyIconIdentifier), Window = window, Id = iconId };
        if (GetIconRectangle(in identifier, out Rect bounds) == 0 && bounds.Width > 0 && bounds.Height > 0 &&
            (message == KeySelect || !hasPoint || !bounds.Contains(point)))
            point = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);

        return new TrayNotification(message, point, iconId);
    }

    internal void RestoreFocus(uint iconId)
    {
        if (iconId == 0 || iconId > added.Length || !added[iconId - 1]) return;
        var data = Data((int)iconId - 1);
        ShellNotifyIcon(SetShellFocus, ref data);
    }

    private NotifyData Data(int index) => new() { Size = (uint)sizeof(NotifyData), Window = window, Id = (uint)(index + 1) };

    private void Set(int index, IconContent content, Palette palette)
    {
        nint icon = MakeIcon(content, palette);
        if (icon == 0) return;
        try
        {
            var data = Data(index);
            data.Flags = 1 | 2 | 4 | 0x80;
            data.Callback = Callback;
            data.Icon = icon;
            int tipLength = Math.Min(127, content.Tip.Length);
            if (tipLength < content.Tip.Length && char.IsHighSurrogate(content.Tip[tipLength - 1])) tipLength--;
            for (int n = 0; n < tipLength; n++) data.Tip[n] = content.Tip[n];
            if (added[index] && !ShellNotifyIcon(Modify, ref data)) added[index] = false;
            if (!added[index] && ShellNotifyIcon(Add, ref data))
            {
                added[index] = true;
                data.Version = 4;
                version4[index] = ShellNotifyIcon(SetVersion, ref data);
            }
            if (added[index]) displayed[index] = content;
        }
        finally { DestroyIcon(icon); }
    }

    private void Remove(int index)
    {
        if (!added[index]) return;
        var data = Data(index);
        ShellNotifyIcon(Delete, ref data);
        added[index] = false;
        version4[index] = false;
    }

    private static nint MakeIcon(IconContent content, Palette palette)
    {
        const int size = 32;
        var bitmapInfo = new BitmapInfo { Size = (uint)sizeof(BitmapInfo), Width = size, Height = -size, Planes = 1, BitCount = 32 };
        nint dc = CreateCompatibleDC(0);
        if (dc == 0) return 0;
        nint color = CreateDIBSection(dc, in bitmapInfo, 0, out uint* pixels, 0, 0);
        byte* clearMask = stackalloc byte[size * 4];
        new Span<byte>(clearMask, size * 4).Clear();
        nint mask = CreateBitmap(size, size, 1, 1, clearMask);
        nint font = NativeDrawing.Font(content.Percent == 100 ? 16 : 21, true);
        try
        {
            if (color == 0 || mask == 0 || pixels == null || font == 0) return 0;
            nint old = SelectObject(dc, color);
            try
            {
                NativeDrawing.Fill(dc, new Rect(0, 0, size, size), NativeDrawing.ColorRef(palette.Level(content.Percent, content.Connected)));
                NativeDrawing.Fill(dc, new Rect(0, 0, size, 4), NativeDrawing.ColorRef(Palette.TrayAccent(content.Letter)));
                string label = content.Connected && content.Percent.HasValue ? content.Percent.Value.ToString(CultureInfo.InvariantCulture) : "—";
                uint foreground = NativeDrawing.ColorRef(content.Connected || palette.Dark ? 0xFFFFFF : 0x3A4352);
                NativeDrawing.Text(dc, font, label, new Rect(0, 4, size, size), foreground, AlignCenter | AlignMiddle | SingleLine);
                GdiFlush();
                for (int i = 0; i < size * size; i++) pixels[i] |= 0xFF000000;
            }
            finally { SelectObject(dc, old); }
            var info = new IconInfo { Icon = 1, Color = color, Mask = mask };
            return CreateIconIndirect(in info);
        }
        finally
        {
            if (font != 0) DeleteObject(font);
            if (mask != 0) DeleteObject(mask);
            if (color != 0) DeleteObject(color);
            DeleteDC(dc);
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < added.Length; i++) Remove(i);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        public fixed char Tip[128];
        public uint State, StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char Title[64];
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public Guid Guid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int Horizontal, Vertical;
        public uint Colors, ImportantColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int Icon;
        public uint HotspotX, HotspotY;
        public nint Mask, Color;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)] private static extern bool ShellNotifyIcon(uint message, ref NotifyData data);
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect", ExactSpelling = true)] private static extern int GetIconRectangle(in NotifyIconIdentifier identifier, out Rect bounds);
    [DllImport("user32.dll")] private static extern nint CreateIconIndirect(in IconInfo info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bits, void* data);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, in BitmapInfo bitmapInfo, uint usage, out uint* data, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
