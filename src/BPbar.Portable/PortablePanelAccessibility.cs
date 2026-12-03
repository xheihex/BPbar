// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal sealed partial class PortableWindow
{
    private const int FirstCardSummary = 120, PanelEmptySummary = 122, PanelErrorSummary = 123, PanelUpdateSummary = 124;
    private const string NoConnectedDevices = "没有已连接的设备";
    private const uint StaticNoPrefix = 0x0080, ShowWithoutRedraw = 0x0040 | 0x0008 | NoZOrder | NoActivate;
    private static readonly PanelSummaryProcedure panelSummaryProcedure = ProcessPanelSummary;
    private readonly nint[] cardSummaries = new nint[2];
    private nint emptySummary, errorSummary, updateSummary;

    private nint MakePanelSummary(int id)
    {
        // Native STATIC supplies the accessible name and read-only role. The panel
        // continues to paint the text, so the accessibility control is click-through.
        nint label = MakeWindow(0, "Static", "", MenuOrChild | StaticNoPrefix, panel, id, instance);
        nint emptyRegion = CreatePanelSummaryRegion(0, 0, 0, 0);
        if (emptyRegion != 0)
        {
            // Leave the card's pixels in the parent's paint region, even with WS_CLIPCHILDREN.
            if (SetWindowRgn(label, emptyRegion, false) == 0) DeleteObject(emptyRegion);
            else if (SetPanelSummarySubclass(label, panelSummaryProcedure, 1, 0)) return label;
        }
        DestroyWindow(label);
        return 0;
    }

    private static void SetPanelAccessibleName(nint control, string name)
    {
        if (!String.Equals(ControlText(control), name, StringComparison.Ordinal)) SetWindowText(control, name);
    }

    private static void PlacePanelSummary(nint label, string name, Rect bounds)
    {
        if (label == 0) return;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            ShowWindow(label, Hide);
            return;
        }

        SetPanelAccessibleName(label, name);
        SetWindowPos(label, 0, bounds.Left, bounds.Top, bounds.Width, bounds.Height, ShowWithoutRedraw);
    }

    private Rect ClipPanelSummary(int top, int bottom, int right) => new(
        panelViewport.Left + Px(CardInset, panelDpi), Math.Max(top, panelViewport.Top),
        right, Math.Min(bottom, panelViewport.Bottom));

    private string CardSummary(CardLayout card)
    {
        string name = card.Group.Name + "，" + card.Status;
        if (PanelPending) return name;
        DeviceValue[] values = card.Group.Values;
        if (!card.Earbuds) return name + "，电量 " + DisplayModel.BatteryText(values[0]);

        for (int i = 0; i < values.Length; i++)
            name += "，" + EarbudCaptions[i] + " " + DisplayModel.BatteryText(values[i]);
        return name;
    }

    private static nint ProcessPanelSummary(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        switch (message)
        {
            case Paint:
                BeginPaint(window, out PaintInfo paint);
                EndPaint(window, in paint);
                return 0;
            case EraseBackground:
                return 1;
            case 0x0318: // WM_PRINTCLIENT
            case 0x0317: // WM_PRINT
                return 0;
            case 0x0084: // WM_NCHITTEST
                return -1; // HTTRANSPARENT
            case 0x0082: // WM_NCDESTROY
                RemovePanelSummarySubclass(window, panelSummaryProcedure, id);
                break;
        }
        return DefPanelSummarySubclassProc(window, message, wParam, lParam);
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint PanelSummaryProcedure(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("gdi32.dll", EntryPoint = "CreateRectRgn", ExactSpelling = true)]
    private static extern nint CreatePanelSummaryRegion(int left, int top, int right, int bottom);

    [DllImport("comctl32.dll", EntryPoint = "SetWindowSubclass", ExactSpelling = true)]
    private static extern bool SetPanelSummarySubclass(nint window, PanelSummaryProcedure callback, nuint id, nuint data);

    [DllImport("comctl32.dll", EntryPoint = "RemoveWindowSubclass", ExactSpelling = true)]
    private static extern bool RemovePanelSummarySubclass(nint window, PanelSummaryProcedure callback, nuint id);

    [DllImport("comctl32.dll", EntryPoint = "DefSubclassProc", ExactSpelling = true)]
    private static extern nint DefPanelSummarySubclassProc(nint window, uint message, nuint wParam, nint lParam);
}
