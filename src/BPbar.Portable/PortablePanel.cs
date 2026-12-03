// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal sealed partial class PortableWindow
{
    private const int PanelSettings = 100, PanelRefresh = 101, PanelErrorClose = 102, FirstDeviceAction = 110;
    private const uint OwnerDrawButton = 0x0B;
    private const int PanelWidth = 416, PanelInset = 20, CardInset = 16, CardSpacing = 12, PanelCorner = 20;
    private const int CardHeader = 19, DeviceButtonHeight = 28, DeviceButtonGap = 4;
    private const string ReconnectCaption = "重新连接", RemoveCaption = "删除";
    private const int ReconnectWidth = 62, RemoveWidth = 40, CardStatusGap = 8;
    private const int CaptionHeight = 14, ReadingHeight = 36, LargeReadingHeight = 37, ReadingGap = 4;
    private const int MeterHeight = 4, MeterGap = 16, KeyboardValueWidth = 94;
    private const int FooterGap = 16, FooterLabelHeight = 15, FooterLabelGap = 6, FooterButtonHeight = 36;
    private const int FooterHeight = FooterLabelHeight + FooterLabelGap + FooterButtonHeight;
    private const int SettingsButtonWidth = 64, RefreshButtonWidth = 96, PanelScrollWidth = 12;
    private const uint MeasureText = 0x0400, WordBreak = 0x0010;
    private const int EmptyMessageHeight = 82, ErrorIconInset = 12, ErrorTextInset = 36, ErrorCloseWidth = 28;

    private static readonly string[] EarbudCaptions = ["左耳", "右耳", "充电盒"];
    private readonly nint[] reconnectButtons = new nint[2], removeButtons = new nint[2];
    private nint panelFont, panelNumberFont, panelTitleFont, panelSmall, panelRefresh, panelSettings, closePanelError, panelScrollbar;
    private int panelDpi = 96, panelPlacementDpi, panelScrollOffset, panelContentHeight;
    private Rect panelPlacement, panelViewport;

    private bool PanelPending => panelStatus == "等待首次读取";

    private void MakePanelControls()
    {
        // Match the reading order of the XAML controls when tabbing through the panel.
        for (int i = 0; i < reconnectButtons.Length; i++)
        {
            cardSummaries[i] = MakePanelSummary(FirstCardSummary + i);
            reconnectButtons[i] = MakeControl(panel, FirstDeviceAction + i * 2, "Button", ReconnectCaption, OwnerDrawButton | TabStop);
            removeButtons[i] = MakeControl(panel, FirstDeviceAction + i * 2 + 1, "Button", RemoveCaption, OwnerDrawButton | TabStop);
        }
        emptySummary = MakePanelSummary(PanelEmptySummary);
        errorSummary = MakePanelSummary(PanelErrorSummary);
        closePanelError = MakeControl(panel, PanelErrorClose, "Button", "关闭错误", OwnerDrawButton | TabStop);
        updateSummary = MakePanelSummary(PanelUpdateSummary);
        panelSettings = MakeControl(panel, PanelSettings, "Button", "设置", OwnerDrawButton | TabStop);
        panelRefresh = MakeControl(panel, PanelRefresh, "Button", "立即刷新", OwnerDrawButton | TabStop);
        panelScrollbar = MakeControl(panel, 0, "ScrollBar", "", 1);
    }

    private void SetPanelFonts(int dpi)
    {
        if (panelFont != 0 && panelDpi == dpi) return;
        DisposePanelFonts();
        panelDpi = dpi;
        panelFont = NativeDrawing.Font(Px(13, dpi), 400, "Microsoft YaHei UI");
        panelNumberFont = NativeDrawing.Font(Px(28, dpi), 700, "Segoe UI");
        // GDI maps YaHei weight 600 to Bold. Segoe UI Semibold matches the reference's Latin device title widths.
        panelTitleFont = NativeDrawing.Font(Px(14, dpi), 400, "Segoe UI Semibold");
        panelSmall = NativeDrawing.Font(Px(11, dpi), 400, "Microsoft YaHei UI");
    }

    private void DisposePanelFonts()
    {
        foreach (nint font in new[] { panelFont, panelNumberFont, panelTitleFont, panelSmall })
            if (font != 0) DeleteObject(font);
    }

    private readonly record struct CardLayout(DeviceGroup Group, string Status, bool Failed, bool Connecting, bool ShowActions,
        bool Earbuds, int Height, int HeaderHeight);

    private CardLayout MeasureCard(DeviceGroup group)
    {
        ReconnectStatus state = reconnectStatus(group.Address, panelPreparing);
        bool connecting = state == ReconnectStatus.Connecting;
        bool connected = group.HasComputerLink || state == ReconnectStatus.Connected;
        bool failed = !connected && state == ReconnectStatus.Failed;
        string status = connecting ? "连接中…" : failed ? "连接失败" :
            connected ? "已连接" : PanelPending ? "正在读取" : group.ConnectionText;
        bool actions = !PanelPending && (!connected || connecting) && group.Address.Length != 0;
        bool earbuds = group.Letter == "F";
        int valueHeight = ReadingHeight;
        foreach (DeviceValue value in group.Values)
        {
            if (!UsesLargeReading(value)) continue;
            valueHeight = LargeReadingHeight;
            break;
        }
        int header = actions ? DeviceButtonHeight : CardHeader;
        int readings = earbuds ? CaptionHeight + 2 * ReadingGap + valueHeight + MeterHeight : valueHeight;
        return new CardLayout(group, status, failed, connecting, actions, earbuds, 2 * CardInset + header + CardSpacing + readings, header);
    }

    private bool UsesLargeReading(DeviceValue value) => PanelPending || DisplayModel.HasLiveBattery(value);

    private CardLayout[] panelCards = Array.Empty<CardLayout>();
    private int panelErrorHeight;

    private int MeasurePanelContent(int width)
    {
        int dpi = panelDpi;
        int total = panelCards.Length == 0 ? Px(EmptyMessageHeight, dpi) : 0;
        for (int i = 0; i < panelCards.Length; i++)
            total += Px(panelCards[i].Height, dpi) + (i == 0 ? 0 : Px(CardSpacing, dpi));
        panelErrorHeight = panelError.Length == 0 ? 0 : MeasurePanelError(width);
        return total + (panelErrorHeight == 0 ? 0 : Px(CardSpacing, dpi) + panelErrorHeight);
    }

    private int MeasurePanelError(int width)
    {
        int inset = Px(ErrorTextInset + ErrorCloseWidth + ErrorIconInset, panelDpi);
        nint dc = GetDC(panel);
        if (dc == 0) return Px(44, panelDpi);
        nint oldFont = SelectObject(dc, panelFont);
        try
        {
            var text = new Rect(0, 0, Math.Max(1, width - inset), 0);
            DrawText(dc, panelError, panelError.Length, ref text, NoPrefix | WordBreak | MeasureText);
            return Math.Max(Px(44, panelDpi), text.Height + Px(20, panelDpi));
        }
        finally
        {
            SelectObject(dc, oldFont);
            ReleaseDC(panel, dc);
        }
    }

    private void LayoutPanel()
    {
        (MonitorInfo info, int dpi) = MonitorAt(panelAnchor);
        LayoutPanel(info, dpi);
    }

    private void LayoutPanel(MonitorInfo info, int dpi)
    {
        SetPanelFonts(dpi);
        int margin = Px(12, dpi), inset = Px(PanelInset, dpi);
        int width = Math.Min(Px(PanelWidth, dpi), Math.Max(1, info.Work.Width - margin * 2));
        int maximumHeight = Math.Max(1, info.Work.Height - margin * 2);
        int surround = Px(2 * PanelInset + FooterGap + FooterHeight, dpi);
        panelCards = new CardLayout[groups.Count];
        for (int i = 0; i < groups.Count; i++) panelCards[i] = MeasureCard(groups[i]);
        panelContentHeight = MeasurePanelContent(width - 2 * inset);
        int height = Math.Min(surround + panelContentHeight, maximumHeight);
        bool overflow = surround + panelContentHeight > height;
        int scrollbar = overflow ? Px(PanelScrollWidth, dpi) : 0;
        if (overflow && panelErrorHeight != 0) panelContentHeight = MeasurePanelContent(width - 2 * inset - scrollbar);

        var origin = TrayPlacement.Origin(
            System.Drawing.Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom),
            System.Drawing.Rectangle.FromLTRB(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom),
            width, height, margin);
        var next = new Rect(origin.X, origin.Y, origin.X + width, origin.Y + height);
        if (panelPlacementDpi != dpi || !panelPlacement.Equals(next) ||
            !GetWindowRect(panel, out Rect current) || !current.Equals(next))
        {
            panelPlacement = next;
            panelPlacementDpi = dpi;
            SetWindowPos(panel, -1, origin.X, origin.Y, width, height, NoActivate);
            int diameter = Px(PanelCorner, dpi);
            nint region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
            if (region != 0 && SetWindowRgn(panel, region, true) == 0) DeleteObject(region);
        }

        panelViewport = new Rect(inset, inset, width - inset - scrollbar,
            Math.Max(inset, height - Px(PanelInset + FooterGap + FooterHeight, dpi)));
        panelScrollOffset = Math.Clamp(panelScrollOffset, 0, MaximumPanelScroll);
        ShowWindow(panelScrollbar, overflow ? ShowWithoutActivation : Hide);
        if (overflow)
        {
            MoveWindow(panelScrollbar, panelViewport.Right, panelViewport.Top, scrollbar, panelViewport.Height, true);
            var scroll = new ScrollInfo
            {
                Size = (uint)Marshal.SizeOf<ScrollInfo>(), Mask = 7,
                Maximum = panelContentHeight - 1, Page = (uint)panelViewport.Height, Position = panelScrollOffset
            };
            SetScrollInfo(panelScrollbar, 2, ref scroll, true);
        }

        PlacePanelContentControls();
        int buttonTop = height - Px(PanelInset + FooterButtonHeight, dpi);
        MoveWindow(panelSettings, inset, buttonTop, Px(SettingsButtonWidth, dpi), Px(FooterButtonHeight, dpi), true);
        int refreshWidth = Px(RefreshButtonWidth, dpi);
        MoveWindow(panelRefresh, width - inset - refreshWidth, buttonTop, refreshWidth, Px(FooterButtonHeight, dpi), true);
        int footerTop = height - Px(PanelInset + FooterHeight, dpi);
        PlacePanelSummary(updateSummary, panelStatus, new Rect(width - inset - refreshWidth, footerTop,
            width - inset, footerTop + Px(FooterLabelHeight, dpi)));
        SetWindowText(panelRefresh, canRefresh ? "立即刷新" : "正在读取…");
        EnableWindow(panelRefresh, canRefresh);
        MarkPanelFrameDirty();
        InvalidateRect(panel, 0, false);
    }

    private int MaximumPanelScroll => Math.Max(0, panelContentHeight - panelViewport.Height);

    private void ScrollPanelWheel(int delta) => ScrollPanel(panelScrollOffset - delta * Px(48, panelDpi) / 120);

    private void ScrollPanelBar(int action, int position)
    {
        int line = Px(24, panelDpi);
        int next = action switch
        {
            0 => panelScrollOffset - line,
            1 => panelScrollOffset + line,
            2 => panelScrollOffset - panelViewport.Height,
            3 => panelScrollOffset + panelViewport.Height,
            4 or 5 => position,
            6 => 0,
            7 => MaximumPanelScroll,
            _ => panelScrollOffset
        };
        ScrollPanel(next);
    }

    private void ScrollPanel(int position)
    {
        int next = Math.Clamp(position, 0, MaximumPanelScroll);
        if (next == panelScrollOffset) return;
        panelScrollOffset = next;
        PlacePanelContentControls();
        InvalidateRect(panel, 0, false);
        var scroll = new ScrollInfo { Size = (uint)Marshal.SizeOf<ScrollInfo>(), Mask = 4, Position = next };
        SetScrollInfo(panelScrollbar, 2, ref scroll, true);
    }

    private void PlacePanelContentControls()
    {
        int dpi = panelDpi;
        int top = panelViewport.Top - panelScrollOffset;
        int right = panelViewport.Right - Px(CardInset, dpi);
        for (int i = 0; i < reconnectButtons.Length; i++)
        {
            if (i >= panelCards.Length)
            {
                ShowWindow(cardSummaries[i], Hide);
                ShowWindow(reconnectButtons[i], Hide);
                ShowWindow(removeButtons[i], Hide);
                continue;
            }
            CardLayout card = panelCards[i];
            int bottom = top + Px(card.Height, dpi);
            int actionTop = top + Px(CardInset, dpi);
            int actionBottom = actionTop + Px(DeviceButtonHeight, dpi);
            bool show = card.ShowActions && actionTop >= panelViewport.Top && actionBottom <= panelViewport.Bottom;
            if (show)
            {
                int removeLeft = right - Px(RemoveWidth, dpi);
                int reconnectLeft = right - Px(RemoveWidth + DeviceButtonGap + ReconnectWidth, dpi);
                MoveWindow(reconnectButtons[i], reconnectLeft, actionTop, Px(ReconnectWidth, dpi), Px(DeviceButtonHeight, dpi), true);
                MoveWindow(removeButtons[i], removeLeft, actionTop, Px(RemoveWidth, dpi), Px(DeviceButtonHeight, dpi), true);
                SetPanelAccessibleName(reconnectButtons[i], ReconnectCaption + " " + card.Group.Name);
                SetPanelAccessibleName(removeButtons[i], RemoveCaption + " " + card.Group.Name);
                EnableWindow(reconnectButtons[i], !card.Connecting);
                EnableWindow(removeButtons[i], !card.Connecting && canRefresh);
            }
            int summaryRight = card.ShowActions ? right - Px(ReconnectWidth + RemoveWidth + 2 * DeviceButtonGap, dpi) : right;
            PlacePanelSummary(cardSummaries[i], CardSummary(card), ClipPanelSummary(top, bottom, summaryRight));
            ShowWindow(reconnectButtons[i], show ? ShowWithoutActivation : Hide);
            ShowWindow(removeButtons[i], show ? ShowWithoutActivation : Hide);
            top = bottom + Px(CardSpacing, dpi);
        }

        if (panelCards.Length == 0)
        {
            int emptyBottom = top + Px(EmptyMessageHeight, dpi);
            PlacePanelSummary(emptySummary, NoConnectedDevices, ClipPanelSummary(top, emptyBottom, right));
            top = emptyBottom + Px(CardSpacing, dpi);
        }
        else ShowWindow(emptySummary, Hide);
        if (panelErrorHeight != 0)
            PlacePanelSummary(errorSummary, panelError, ClipPanelSummary(top, top + panelErrorHeight, right - Px(ErrorCloseWidth, dpi)));
        else ShowWindow(errorSummary, Hide);
        int closeTop = top + Px(7, dpi);
        int closeSize = Px(ErrorCloseWidth, dpi);
        bool showClose = panelErrorHeight != 0 && closeTop >= panelViewport.Top && closeTop + closeSize <= panelViewport.Bottom;
        if (showClose)
            MoveWindow(closePanelError, panelViewport.Right - closeSize - Px(8, dpi), closeTop, closeSize, closeSize, true);
        ShowWindow(closePanelError, showClose ? ShowWithoutActivation : Hide);
    }

    private void PaintPanel(nint dc, Rect bounds)
    {
        int dpi = panelDpi;
        NativeDrawing.Fill(dc, bounds, colors.Window);
        NativeDrawing.Rounded(dc, bounds, Px(PanelCorner, dpi), colors.Window, colors.PanelOutline);
        int saved = SaveDC(dc);
        if (saved != 0)
        {
            try
            {
                IntersectClipRect(dc, panelViewport.Left, panelViewport.Top, panelViewport.Right, panelViewport.Bottom);
                PaintPanelContent(dc);
            }
            finally { RestoreDC(dc, saved); }
        }

        int footerTop = bounds.Bottom - Px(PanelInset + FooterHeight, dpi), right = bounds.Right - Px(PanelInset, dpi);
        NativeDrawing.Text(dc, panelSmall, panelStatus,
            new Rect(right - Px(RefreshButtonWidth, dpi), footerTop, right, footerTop + Px(FooterLabelHeight, dpi)),
            colors.Secondary, AlignCenter | AlignMiddle | SingleLine);
    }

    private void PaintPanelContent(nint dc)
    {
        int dpi = panelDpi;
        int top = panelViewport.Top - panelScrollOffset;
        int left = panelViewport.Left, right = panelViewport.Right;
        if (panelCards.Length == 0)
        {
            var message = new Rect(left, top, right, top + Px(EmptyMessageHeight, dpi));
            NativeDrawing.Text(dc, panelFont, NoConnectedDevices, message, colors.Secondary,
                AlignCenter | AlignMiddle | SingleLine);
            top = message.Bottom + Px(CardSpacing, dpi);
        }
        foreach (CardLayout card in panelCards)
        {
            int bottom = top + Px(card.Height, dpi);
            DrawCard(dc, card, new Rect(left, top, right, bottom));
            top = bottom + Px(CardSpacing, dpi);
        }
        if (panelErrorHeight != 0) PaintPanelError(dc, new Rect(left, top, right, top + panelErrorHeight));
    }

    private void PaintPanelError(nint dc, Rect bounds)
    {
        int dpi = panelDpi;
        NativeDrawing.Rounded(dc, bounds, Px(16, dpi), colors.Card, colors.Outline);
        var icon = new Rect(bounds.Left + Px(ErrorIconInset, dpi), bounds.Top + Px(12, dpi),
            bounds.Left + Px(ErrorIconInset + 16, dpi), bounds.Top + Px(28, dpi));
        NativeDrawing.Rounded(dc, icon, icon.Height, colors.Error, colors.Error);
        NativeDrawing.Text(dc, panelSmall, "!", icon, colors.Card, AlignCenter | AlignMiddle | SingleLine);
        var message = new Rect(bounds.Left + Px(ErrorTextInset, dpi), bounds.Top + Px(10, dpi),
            bounds.Right - Px(ErrorCloseWidth + ErrorIconInset, dpi), bounds.Bottom - Px(10, dpi));
        nint oldFont = SelectObject(dc, panelFont);
        try
        {
            SetBkMode(dc, 1);
            SetTextColor(dc, colors.Text);
            DrawText(dc, panelError, panelError.Length, ref message, NoPrefix | WordBreak);
        }
        finally { SelectObject(dc, oldFont); }
    }

    private void DrawCard(nint dc, CardLayout card, Rect bounds)
    {
        int dpi = panelDpi;
        NativeDrawing.Rounded(dc, bounds, Px(PanelCorner, dpi), colors.Card, colors.Outline);
        int left = bounds.Left + Px(CardInset, dpi), right = bounds.Right - Px(CardInset, dpi);
        int headerTop = bounds.Top + Px(CardInset, dpi), headerBottom = headerTop + Px(card.HeaderHeight, dpi);
        int statusRight = card.ShowActions ? right - Px(ReconnectWidth + RemoveWidth + DeviceButtonGap + CardStatusGap, dpi) : right;
        int statusWidth = Px(card.Failed || card.Connecting || PanelPending ? 46 : 34, dpi);
        NativeDrawing.Text(dc, panelTitleFont, card.Group.Name,
            new Rect(left, headerTop, statusRight - statusWidth - Px(CardStatusGap, dpi), headerBottom), colors.Text);
        NativeDrawing.Text(dc, panelSmall, card.Status, new Rect(statusRight - statusWidth, headerTop, statusRight, headerBottom),
            card.Failed ? colors.Error : colors.Secondary, AlignRight | AlignMiddle | SingleLine);

        int readingsTop = bounds.Top + Px(CardInset + card.HeaderHeight + CardSpacing, dpi);
        int gap = Px(MeterGap, dpi);
        if (card.Earbuds)
        {
            int availableWidth = Math.Max(0, right - left - 2 * gap);
            for (int i = 0; i < card.Group.Values.Length; i++)
            {
                int columnLeft = left + i * gap + i * availableWidth / 3;
                int columnRight = left + i * gap + (i + 1) * availableWidth / 3;
                DrawEarbudReading(dc, EarbudCaptions[i], card.Group.Values[i], columnLeft, columnRight, readingsTop);
            }
        }
        else
        {
            DeviceValue value = card.Group.Values[0];
            int height = Px(UsesLargeReading(value) ? LargeReadingHeight : ReadingHeight, dpi);
            int meterTop = readingsTop + (height - Px(MeterHeight, dpi)) / 2;
            int valueRight = left + Px(KeyboardValueWidth, dpi);
            DrawReadingValue(dc, value, new Rect(left, readingsTop, valueRight, readingsTop + height));
            DrawBatteryMeter(dc, value, new Rect(valueRight + gap, meterTop, right, meterTop + Px(MeterHeight, dpi)));
        }
    }

    private void DrawEarbudReading(nint dc, string caption, DeviceValue value, int left, int right, int top)
    {
        int dpi = panelDpi, valueTop = top + Px(CaptionHeight + ReadingGap, dpi);
        int valueHeight = UsesLargeReading(value) ? LargeReadingHeight : ReadingHeight;
        int meterTop = top + Px(CaptionHeight + 2 * ReadingGap + valueHeight, dpi);
        NativeDrawing.Text(dc, panelSmall, caption, new Rect(left, top, right, top + Px(CaptionHeight, dpi)), colors.Secondary);
        DrawReadingValue(dc, value, new Rect(left, valueTop, right, valueTop + Px(valueHeight, dpi)));
        DrawBatteryMeter(dc, value, new Rect(left, meterTop, right, meterTop + Px(MeterHeight, dpi)));
    }

    private void DrawReadingValue(nint dc, DeviceValue value, Rect bounds)
    {
        bool large = UsesLargeReading(value);
        NativeDrawing.Text(dc, large ? panelNumberFont : panelFont,
            PanelPending ? "—" : DisplayModel.BatteryText(value), bounds, large ? colors.Text : colors.Secondary);
    }

    private void DrawBatteryMeter(nint dc, DeviceValue value, Rect bounds)
    {
        if (bounds.Width <= 0) return;
        NativeDrawing.Rounded(dc, bounds, bounds.Height, colors.Track, colors.Track);
        if (PanelPending || !DisplayModel.HasLiveBattery(value) || value.Percent is not int percent || percent == 0) return;
        int right = bounds.Left + Math.Max(1, (bounds.Width * percent + 50) / 100);
        uint battery = percent <= 20 ? colors.BatteryError : percent <= 40 ? colors.BatteryPaused : colors.Battery;
        NativeDrawing.Rounded(dc, new Rect(bounds.Left, bounds.Top, right, bounds.Bottom), Math.Min(bounds.Height, right - bounds.Left), battery, battery);
    }

    private void PaintPanelButton(DrawItemInfo item)
    {
        bool onCard = item.Id >= FirstDeviceAction || item.Id == PanelErrorClose;
        bool selected = (item.State & 1) != 0, disabled = (item.State & 4) != 0, hovered = (item.State & 0x40) != 0;
        NativeDrawing.Fill(item.Dc, item.Area, onCard ? colors.Card : colors.Window);
        if (item.Id != PanelErrorClose || selected || hovered)
            NativeDrawing.Rounded(item.Dc, item.Area, Px(12, panelDpi),
                selected ? colors.Pressed : hovered ? colors.Hover : colors.Button, colors.Outline);
        string text = item.Id switch
        {
            PanelErrorClose => "×",
            >= FirstDeviceAction => (item.Id - FirstDeviceAction) % 2 == 0 ? ReconnectCaption : RemoveCaption,
            _ => ControlText(item.Window)
        };
        uint textColor = disabled ? colors.DisabledText : selected || hovered ? colors.HoverText : colors.Text;
        NativeDrawing.Text(item.Dc, item.Id >= FirstDeviceAction ? panelSmall : panelFont, text, item.Area,
            textColor, AlignMiddle | AlignCenter | SingleLine);
        if (panelKeyboardFocus && (item.State & 16) != 0)
        {
            int inset = Px(4, panelDpi);
            var focus = new Rect(item.Area.Left + inset, item.Area.Top + inset, item.Area.Right - inset, item.Area.Bottom - inset);
            DrawFocusRect(item.Dc, in focus);
        }
    }

    private void OnPanelCommand(int id)
    {
        if (id == PanelSettings) { ShowSettings(); return; }
        if (id == PanelRefresh) { if (canRefresh) refresh(); return; }
        if (id == PanelErrorClose) { ShowError(""); return; }
        int button = id - FirstDeviceAction;
        int index = button / 2;
        if (button < 0 || index >= groups.Count) return;
        CardLayout card = MeasureCard(groups[index]);
        if (!card.ShowActions || card.Connecting) return;
        if (button % 2 == 0) reconnect(card.Group);
        else if (canRefresh) remove(card.Group);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScrollInfo
    {
        public uint Size, Mask;
        public int Minimum, Maximum;
        public uint Page;
        public int Position, TrackPosition;
    }

    [DllImport("user32.dll")] private static extern int SetScrollInfo(nint window, int bar, ref ScrollInfo info, bool redraw);
    [DllImport("gdi32.dll")] private static extern int SaveDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool RestoreDC(nint dc, int saved);
    [DllImport("gdi32.dll")] private static extern int IntersectClipRect(nint dc, int left, int top, int right, int bottom);
}
