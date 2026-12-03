// SPDX-License-Identifier: MIT
using System;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal sealed partial class PortableWindow
{
    private const string MenuClassName = "BPbar.Portable.Menu";
    private const string MenuTitle = "BPbar 菜单";
    private const int FirstMenuControl = 201, MenuWidth = 284, MenuHeight = 196, MenuShadowSpace = 12;
    private static readonly string[] menuLabels = ["显示电量面板", "立即刷新", "设置", "打开程序文件夹", "退出"];
    private static readonly int[] menuRowTops = [4, 40, 76, 116, 156];
    private readonly nint[] menuControls = new nint[menuLabels.Length];
    private nint menuWindow, menuFont, menuOwner, menuOpeningForeground;
    private int menuDpi = 96, menuHover = -1;
    private Point menuAnchor;
    private uint menuTrayIconId;
    private bool menuRegistered, menuKeyboardFocus;

    private void ShowMenu(nint owner, Point cursor, uint trayIconId = 0)
    {
        if (menuOpen) return;
        if (menuWindow == 0)
        {
            RegisterClass(MenuClassName, windowProcedure, 0x00020000); // CS_DROPSHADOW
            menuRegistered = true;
            menuWindow = MakeWindow(ToolWindow | ControlParent, MenuClassName, MenuTitle, Popup, host, 0, instance);
            for (int i = 0; i < menuControls.Length; i++)
                menuControls[i] = MakeControl(menuWindow, FirstMenuControl + i, "Button", menuLabels[i], OwnerDrawButton | TabStop);
        }

        menuAnchor = cursor;
        menuOwner = owner;
        menuTrayIconId = trayIconId;
        menuOpeningForeground = GetForegroundWindow();
        menuHover = -1;
        menuKeyboardFocus = false;
        var (monitor, dpi) = MonitorAt(cursor);
        if (menuFont == 0 || menuDpi != dpi)
        {
            if (menuFont != 0) DeleteObject(menuFont);
            menuDpi = dpi;
            menuFont = NativeDrawing.Font(Px(13, dpi), 400, "Microsoft YaHei UI");
        }

        Rect area = MenuBounds(cursor, monitor.Work, dpi);
        SetWindowPos(menuWindow, -1, area.Left, area.Top, area.Width, area.Height, NoActivate);
        nint clip = CreateRoundRectRgn(0, 0, area.Width, area.Height, Px(20, dpi), Px(20, dpi));
        if (clip != 0 && SetWindowRgn(menuWindow, clip, false) == 0) DeleteObject(clip);
        int inset = Px(5, dpi);
        for (int i = 0; i < menuControls.Length; i++)
        {
            int rowTop = MenuY(menuRowTops[i], area.Height, dpi);
            int rowHeight = Math.Max(1, MenuY(menuRowTops[i] + 36, area.Height, dpi) - rowTop);
            MoveWindow(menuControls[i], inset, rowTop, Math.Max(1, area.Width - inset * 2), rowHeight, false);
        }

        menuOpen = true;
        UpdateMenuRefresh();
        ShowAppWindow(menuWindow, ShowNormal);
        SetForegroundWindow(menuWindow);
        if (GetForegroundWindow() == menuWindow) SetFocus(menuWindow);
        InvalidateRect(menuWindow, 0, false);
        UpdateWindow(menuWindow);
        RefreshTransientTracking();
    }

    private static Rect MenuBounds(Point cursor, Rect work, int dpi)
    {
        int width = Math.Min(Px(MenuWidth, dpi), Math.Max(1, work.Width));
        int height = Math.Min(Px(MenuHeight, dpi), Math.Max(1, work.Height));
        int shadow = Px(MenuShadowSpace, dpi);
        int marginX = Math.Min(shadow, Math.Max(0, (work.Width - width) / 2));
        int marginY = Math.Min(shadow, Math.Max(0, (work.Height - height) / 2));
        int rightEdge = work.Right - marginX, bottomEdge = work.Bottom - marginY;
        int left = cursor.X + width <= rightEdge ? cursor.X : cursor.X - width;
        int top = cursor.Y + height <= bottomEdge ? cursor.Y : cursor.Y - height;
        int minimumX = work.Left + marginX, minimumY = work.Top + marginY;
        left = Math.Clamp(left, minimumX, Math.Max(minimumX, rightEdge - width));
        top = Math.Clamp(top, minimumY, Math.Max(minimumY, bottomEdge - height));
        return new Rect(left, top, left + width, top + height);
    }

    private static int MenuY(int dip, int height, int dpi) => height < Px(MenuHeight, dpi)
        ? (dip * height + MenuHeight / 2) / MenuHeight
        : Px(dip, dpi);

    private void UpdateMenuRefresh()
    {
        if (menuWindow == 0) return;
        nint control = menuControls[1];
        bool moveFocus = menuOpen && !canRefresh && GetFocus() == control;
        EnableWindow(control, canRefresh);
        InvalidateRect(control, 0, false);
        if (moveFocus) FocusMenuControl(2);
    }

    private void PaintMenu(nint dc, Rect bounds)
    {
        NativeDrawing.Fill(dc, bounds, colors.Outline);
        int border = Px(1, menuDpi);
        var inner = new Rect(border, border, bounds.Right - border, bounds.Bottom - border);
        NativeDrawing.Rounded(dc, inner, Px(20, menuDpi) - border * 2, colors.Card, colors.Card);
        int inset = Px(5, menuDpi);
        foreach (int separator in new[] { 114, 154 })
        {
            int top = MenuY(separator, bounds.Height, menuDpi);
            NativeDrawing.Fill(dc, new Rect(inset, top, bounds.Right - inset, top + border), colors.Outline);
        }
    }

    private void PaintMenuControl(DrawItemInfo item)
    {
        int index = (int)item.Id - FirstMenuControl;
        if ((uint)index >= menuControls.Length) return;
        bool enabled = index != 1 || canRefresh;
        bool pressed = enabled && (item.State & 1) != 0;
        bool hover = enabled && index == menuHover;
        bool focused = enabled && menuKeyboardFocus && (item.State & 16) != 0;
        NativeDrawing.Fill(item.Dc, item.Area, colors.Card);
        if (pressed || hover)
        {
            uint fill = pressed ? colors.Pressed : colors.Hover;
            NativeDrawing.Rounded(item.Dc, item.Area, Px(12, menuDpi), fill, fill);
        }
        var label = item.Area;
        label.Left += Px(11, menuDpi);
        label.Right -= Px(10, menuDpi);
        uint text = !enabled ? colors.DisabledText : pressed || hover ? colors.HoverText : colors.Text;
        NativeDrawing.Text(item.Dc, menuFont, menuLabels[index], label, text);
        if (focused)
        {
            var focus = new Rect(item.Area.Left + 2, item.Area.Top + 2, item.Area.Right - 2, item.Area.Bottom - 2);
            DrawFocusRect(item.Dc, in focus);
        }
    }

    private bool HandleMenuKey(Message message)
    {
        if (!menuOpen || message.Id != KeyDown ||
            (!OwnsForeground(menuWindow, message.Window) && !OwnsForeground(menuOwner, message.Window))) return false;

        int index = Array.IndexOf(menuControls, GetFocus());
        switch (message.WParam)
        {
            case Escape: HideMenu(); return true;
            case Enter: RunMenuCommand(index < 0 ? 0 : index); return true;
            case 32 when index >= 0: RunMenuCommand(index); return true;
            case 0x24: FocusMenuControl(0); return true;
            case 0x23: FocusMenuControl(menuControls.Length - 1); return true;
            case 38 or 40 or 9: // Up/Down and Tab cycle through only available commands.
                int step = message.WParam == 38 || (message.WParam == 9 && GetAsyncKeyState(16) < 0) ? -1 : 1;
                if (index < 0) index = step == 1 ? menuControls.Length - 1 : 0;
                do { index = (index + step + menuControls.Length) % menuControls.Length; }
                while (index == 1 && !canRefresh);
                FocusMenuControl(index);
                return true;
            default: return false;
        }
    }

    private void FocusMenuControl(int index)
    {
        menuKeyboardFocus = true;
        SetFocus(menuControls[index]);
        InvalidateRect(menuControls[index], 0, false);
    }

    private void TrackMenu(nint foreground)
    {
        bool active = OwnsForeground(menuWindow, foreground);
        if (active) menuOpeningForeground = foreground;
        if (!active && foreground != 0 && foreground != menuOpeningForeground)
        {
            bool panelMenu = menuOwner == panel;
            HideMenu(restoreOwner: false);
            if (panelMenu && !OwnsForeground(panel, foreground)) HidePanel();
            return;
        }

        int hover = GetCursorPos(out Point cursor) ? Array.IndexOf(menuControls, WindowFromPoint(cursor)) : -1;
        if (menuHover == hover) return;
        if (menuHover >= 0) InvalidateRect(menuControls[menuHover], 0, false);
        menuHover = hover;
        if (menuHover >= 0) InvalidateRect(menuControls[menuHover], 0, false);
    }

    private void HideMenu(bool restoreOwner = true)
    {
        if (!menuOpen) return;
        menuOpen = false;
        bool restorePanel = restoreOwner && menuOwner == panel && panelVisible;
        uint restoreTrayIcon = restoreOwner ? menuTrayIconId : 0;
        menuTrayIconId = 0;
        if (restorePanel) openingForeground = panel;
        ShowWindow(menuWindow, Hide);
        RefreshTransientTracking();
        if (restorePanel)
        {
            SetForegroundWindow(panel);
            openingForeground = GetForegroundWindow();
            if (openingForeground == panel) SetFocus(panel);
        }
        else if (restoreTrayIcon != 0) tray.RestoreFocus(restoreTrayIcon);
    }

    private void RunMenuCommand(int index)
    {
        if (!menuOpen || (uint)index >= menuControls.Length || (index == 1 && !canRefresh)) return;
        HideMenu(restoreOwner: index == 1);
        switch (index)
        {
            case 0: ShowPanelAt(menuAnchor, asPreview: false); break;
            case 1: refresh(); break;
            case 2: ShowSettings(); break;
            case 3: openFolder(); break;
            case 4: exit(); break;
        }
    }

    private void DisposeMenu()
    {
        if (menuWindow != 0) DestroyWindow(menuWindow);
        if (menuFont != 0) DeleteObject(menuFont);
        if (menuRegistered) UnregisterClass(MenuClassName, instance);
    }
}
