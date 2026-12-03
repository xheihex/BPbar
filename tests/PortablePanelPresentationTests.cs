// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using BPbar.WinUI;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal static partial class PortableUiTests
{
    private static void RunPanelPresentationChecks(Action<bool, string> check) => PortableWindow.CheckPanelPresentation(check);
}

internal sealed partial class PortableWindow
{
    internal static void CheckPanelPresentation(Action<bool, string> check)
    {
        const string address = "AABBCCDDEE02";
        Point anchor = new(100, 100);
        var input = new PresentationInput();
        var feedback = new ReconnectFeedback();
        int shown = 0, hidden = 0;
        using var window = new PortableWindow(() => { }, _ => { }, _ => { }, _ => null,
            () => false, _ => null, () => { }, () => { }, input);
        window.groups = DisplayModel.Groups(new Snapshot
        {
            EarbudAddress = "AABBCCDDEE01",
            KeyboardAddress = address,
            Values =
            [
                new DeviceValue { Name = "左耳", Connected = true, Percent = 74 },
                new DeviceValue { Name = "右耳", Connected = true, Percent = 81 },
                new DeviceValue { Name = "充电盒", Connected = true, Percent = 100 },
                new DeviceValue { Name = "K380 键盘", Connected = false }
            ]
        });
        window.panelStatus = "12:34:56 更新";
        window.reconnectStatus = feedback.GetDisplayStatus;
        window.PanelVisibilityChanged += visible =>
        {
            feedback.SetPanelVisible(visible);
            if (visible) shown++;
            else hidden++;
        };
        feedback.SetStatus(address, ReconnectStatus.Failed);

        SendMessage(window.host, Timer, PanelWarmUpTimer, 0);
        check(!window.PanelSessionActive && !window.TestPanelExposed() && !input.Listening &&
            window.panelCards.Length == 2 && window.panelPlacement.Width > 0 && shown == 0,
            "portable warm-up prepares layout while hidden and leaves outside input idle");
        check(feedback.GetDisplayStatus(address, true) == ReconnectStatus.Failed && !window.panelCards[1].Failed,
            "portable warm-up leaves reconnect failure for a real opening");

        window.ShowPanelAt(anchor, asPreview: false);
        int canceledByPress = window.panelRequest;
        check(window.panelPreparing && !window.TestPanelExposed() && input.Listening && shown == 0,
            "portable preparing starts listening before exposing the panel");
        DispatchPrepare(canceledByPress);
        string firstFrameMode = window.panelCloaked ? "DWM cloak" : "hidden fallback";
        check(window.panelPreparing && !window.TestPanelExposed() && window.panelCards[1].Failed && shown == 0 &&
            (!window.panelCloaked || window.stagedPanelFrameVersion == window.panelFrameVersion),
            "portable first frame is staged without exposure (" + firstFrameMode + "), including the pending reconnect message");
        input.Press(701);
        DispatchReveal();
        check(!window.PanelSessionActive && !window.TestPanelExposed() && !input.Listening && shown == 0 && hidden == 0 &&
            feedback.GetDisplayStatus(address, true) == ReconnectStatus.Failed,
            "portable outside press cancels prepared frame without consuming reconnect failure");

        window.ShowPanelAt(anchor, asPreview: false);
        DispatchPrepare(window.panelRequest);
        input.MoveForeground(702);
        DispatchReveal();
        check(!window.PanelSessionActive && !window.TestPanelExposed() && !input.Listening && shown == 0,
            "portable foreground switch cancels prepared frame before reveal");

        window.ShowPanelAt(anchor, asPreview: false);
        int closedRequest = window.panelRequest;
        DispatchPrepare(closedRequest);
        SendMessage(window.panel, Win32.Close, 0, 0);
        SendMessage(window.host, PanelRevealFrame, unchecked((nuint)closedRequest), 0);
        check(!window.PanelSessionActive && !window.TestPanelExposed() && !input.Listening && shown == 0,
            "portable closing a preparing panel invalidates the outstanding reveal");

        window.ShowPanelAt(anchor, asPreview: false);
        int replaced = window.panelRequest;
        window.ShowPanelAt(anchor, asPreview: false);
        int active = window.panelRequest;
        DispatchPrepare(replaced);
        SendMessage(window.host, PanelRevealFrame, unchecked((nuint)replaced), 0);
        check(window.panelPreparing && !window.TestPanelExposed() && shown == 0,
            "portable repeated request ignores displaced prepare and reveal callbacks");

        DispatchPrepare(active);
        int frameVersion = window.panelFrameVersion;
        window.panelStatus = "12:34:57 更新";
        window.LayoutPanel();
        bool preparedUnderCloak = window.panelCloaked;
        DispatchReveal();
        check(window.IsPanelVisible && window.TestPanelExposed() && shown == 1 && window.panelFrameVersion != frameVersion &&
            (!preparedUnderCloak || window.stagedPanelFrameVersion == window.panelFrameVersion) &&
            window.panelCards[1].Failed && feedback.GetDisplayStatus(address) == ReconnectStatus.Failed,
            "portable reveal uses latest layout and consumes the failure only when visible");
        window.LayoutPanel();
        check(window.panelCards[1].Failed, "portable same opening retains reconnect failure on repaint");
        window.HidePanel();

        window.ShowPanelAt(anchor, asPreview: false);
        DispatchPrepare(window.panelRequest);
        DispatchReveal();
        check(window.IsPanelVisible && window.TestPanelExposed() && shown == 2 && hidden == 1 && !window.panelCards[1].Failed,
            "portable next opening starts normally and omits the previously displayed failure");
        feedback.SetStatus(address, ReconnectStatus.Failed);
        window.LayoutPanel();
        check(window.panelCards[1].Failed, "portable a new failure becomes visible in the active opening");

        window.HidePanel();
        window.MakeSettingsWindow();
        ShowAppWindow(window.settingsWindow, ShowWithoutActivation);
        input.MoveForeground(window.settingsWindow);
        feedback.SetStatus(address, ReconnectStatus.Failed);
        window.ShowPanelAt(anchor, asPreview: true);
        DispatchPrepare(window.panelRequest);
        check(window.panelPreparing && window.preview && !window.TestPanelExposed() && window.panelCards[1].Failed,
            "portable settings preview stages pending failure without exposing or activating the panel");
        DispatchReveal();
        check(window.IsPanelVisible && window.preview && window.TestPanelExposed() &&
            input.Foreground == window.settingsWindow && window.panelCards[1].Failed,
            "portable settings preview reveals and counts as one opening with settings retaining focus");
        window.HidePanel();

        void DispatchPrepare(int request) => SendMessage(window.host, PanelPrepareFrame, unchecked((nuint)request), 0);
        void DispatchReveal() => SendMessage(window.host, Timer, PanelRevealTimer, 0);
    }

    private bool TestPanelExposed() => IsWindowVisible(panel) &&
        (DwmGetWindowAttribute(panel, 14, out uint cloaked, sizeof(uint)) < 0 || cloaked == 0);

    private sealed class PresentationInput : IPanelInputMonitor
    {
        private Action foregroundChanged;
        private Action<nint> pointerPressed;
        public nint Foreground { get; private set; } = 700;
        public bool Listening => foregroundChanged != null;

        public bool IsOwnedBy(nint target, nint owner) => owner != 0 && target == owner;

        public void Start(Action foreground, Action<nint> press)
        {
            foregroundChanged = foreground;
            pointerPressed = press;
        }

        public void Stop()
        {
            foregroundChanged = null;
            pointerPressed = null;
        }

        public void MoveForeground(nint next)
        {
            Foreground = next;
            foregroundChanged?.Invoke();
        }

        public void Press(nint target) => pointerPressed?.Invoke(target);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out uint value, uint size);
}
