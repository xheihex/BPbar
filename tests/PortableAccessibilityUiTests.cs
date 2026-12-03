// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal static partial class PortableUiTests
{
    private static void RunPanelAccessibilityChecks(Action<bool, string> check) => PortableWindow.CheckPanelAccessibility(check);
}

internal sealed partial class PortableWindow
{
    internal static void CheckPanelAccessibility(Action<bool, string> check)
    {
        var snapshot = new Snapshot
        {
            EarbudAddress = "AABBCCDDEE01",
            KeyboardAddress = "AABBCCDDEE02",
            Values =
            [
                new DeviceValue { Name = "左耳", Connected = false, Percent = 30 },
                new DeviceValue { Name = "右耳", Connected = true, Percent = 81 },
                new DeviceValue { Name = "充电盒", Connected = true, Percent = 100 },
                new DeviceValue { Name = "K380 键盘", Connected = false }
            ]
        };
        string reconnect = null, remove = null;
        var input = new PresentationInput();
        using var window = new PortableWindow(() => { }, group => reconnect = group.Name, group => remove = group.Name,
            _ => null, () => false, _ => null, () => { }, () => { }, input);
        window.Update(new Settings(), DisplayModel.Groups(snapshot), DisplayModel.Groups(snapshot), "12:34:56 更新", true,
            (address, _) => address == snapshot.KeyboardAddress ? ReconnectStatus.Failed : ReconnectStatus.Idle);
        window.ShowPanelAt(new Point(100, 100), asPreview: false);
        SendMessage(window.host, PanelPrepareFrame, unchecked((nuint)window.panelRequest), 0);
        SendMessage(window.host, Timer, PanelRevealTimer, 0);

        var card = ReadAccessibleControl(window.cardSummaries[0]);
        check(card.Name == "HUAWEI FreeClip，已连接，左耳 未连接，右耳 81%，充电盒 100%" && card.Role == 0x29 &&
            (card.State & 0x40) != 0 && (card.State & (0x8000 | 0x10000 | 0x100000)) == 0,
            "panel device card exposes live readings with a read-only, nonfocusable accessibility role");
        var keyboard = ReadAccessibleControl(window.cardSummaries[1]);
        var updated = ReadAccessibleControl(window.updateSummary);
        check(keyboard.Name == "Logitech K380，连接失败，电量 未连接" && updated.Name == "12:34:56 更新",
            "panel accessibility includes reconnect feedback and update timestamp");
        var reconnectControl = ReadAccessibleControl(window.reconnectButtons[1]);
        var removeControl = ReadAccessibleControl(window.removeButtons[1]);
        check(reconnectControl.Name == "重新连接 Logitech K380" && removeControl.Name == "删除 Logitech K380" &&
            reconnectControl.Role == 0x2B && removeControl.Role == 0x2B,
            "native panel action buttons expose device-specific names and a button role");
        window.OnPanelCommand(FirstDeviceAction + 2);
        window.OnPanelCommand(FirstDeviceAction + 3);
        check(reconnect == "Logitech K380" && remove == "Logitech K380", "device-specific accessibility labels preserve native action routing");
        nint panelDc = GetDC(window.panel);
        bool panelPaintsUnderSummary = PanelPointIsVisible(panelDc,
            window.panelViewport.Left + Px(CardInset, window.panelDpi) + 2, window.panelViewport.Top + 2);
        ReleaseDC(window.panel, panelDc);
        check(SendMessage(window.cardSummaries[0], 0x0084, 0, 0) == -1 && SummaryPrintIsTransparent(window.cardSummaries[0]) && panelPaintsUnderSummary,
            "accessible labels pass clicks through and leave the parent rendering intact");

        window.LayoutPanel(new MonitorInfo { Monitor = new Rect(0, 0, 760, 220), Work = new Rect(0, 0, 760, 220) }, 96);
        check(IsWindowVisible(window.cardSummaries[0]) && !IsWindowVisible(window.cardSummaries[1]),
            "panel accessibility omits device cards outside the scroll viewport");
        window.ScrollPanel(window.MaximumPanelScroll);
        check(IsWindowVisible(window.cardSummaries[1]), "scrolling the panel exposes the newly visible device card to accessibility");

        window.Update(new Settings(), [], [], "12:34:56 更新", true, (_, _) => ReconnectStatus.Idle);
        window.ShowError("无法打开程序文件夹");
        check(!IsWindowVisible(window.cardSummaries[0]) && !IsWindowVisible(window.cardSummaries[1]) &&
            ReadAccessibleControl(window.emptySummary).Name == "没有已连接的设备" &&
            ReadAccessibleControl(window.errorSummary).Name == "无法打开程序文件夹",
            "panel accessibility updates from device cards to empty and error messages");
    }

    private static bool SummaryPrintIsTransparent(nint label)
    {
        nint reference = GetDC(label);
        nint dc = CreateCompatibleDC(reference);
        nint bitmap = CreateCompatibleBitmap(reference, 8, 8);
        nint previous = SelectObject(dc, bitmap);
        try
        {
            uint background = NativeDrawing.ColorRef(0x128929);
            NativeDrawing.Fill(dc, new Rect(0, 0, 8, 8), background);
            SendMessage(label, 0x0318, unchecked((nuint)dc), 0x00000004);
            return GetPanelTestPixel(dc, 3, 3) == background;
        }
        finally
        {
            SelectObject(dc, previous);
            DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(label, reference);
        }
    }

    private static unsafe (string Name, int Role, int State) ReadAccessibleControl(nint control)
    {
        var iid = new Guid("618736e0-3c3d-11cf-810c-00aa00389b71"); // IAccessible
        if (AccessiblePanelObjectFromWindow(control, unchecked((uint)-4), in iid, out nint accessible) < 0 || accessible == 0)
            return default;

        nint name = 0;
        var child = new AccessibleVariant { Type = 3 }; // VT_I4, CHILDID_SELF (0)
        try
        {
            nint* methods = *(nint**)accessible;
            var getName = (delegate* unmanaged[Stdcall]<nint, AccessibleVariant, nint*, int>)methods[10];
            var getRole = (delegate* unmanaged[Stdcall]<nint, AccessibleVariant, AccessibleVariant*, int>)methods[13];
            var getState = (delegate* unmanaged[Stdcall]<nint, AccessibleVariant, AccessibleVariant*, int>)methods[14];
            if (getName(accessible, child, &name) < 0 || getRole(accessible, child, &child) < 0) return default;
            var self = new AccessibleVariant { Type = 3 };
            AccessibleVariant state;
            if (getState(accessible, self, &state) < 0) return default;
            return (Marshal.PtrToStringBSTR(name), child.Integer, state.Integer);
        }
        finally
        {
            if (name != 0) Marshal.FreeBSTR(name);
            Marshal.Release(accessible);
        }
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct AccessibleVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public int Integer;
    }

    [DllImport("gdi32.dll", EntryPoint = "GetPixel", ExactSpelling = true)]
    private static extern uint GetPanelTestPixel(nint device, int x, int y);

    [DllImport("gdi32.dll", EntryPoint = "PtVisible", ExactSpelling = true)]
    private static extern bool PanelPointIsVisible(nint device, int x, int y);

    [DllImport("oleacc.dll", EntryPoint = "AccessibleObjectFromWindow", ExactSpelling = true)]
    private static extern int AccessiblePanelObjectFromWindow(nint window, uint objectId, in Guid iid, out nint accessible);
}
