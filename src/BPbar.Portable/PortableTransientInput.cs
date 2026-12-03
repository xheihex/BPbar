// SPDX-License-Identifier: MIT
using BPbar.WinUI;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal sealed partial class PortableWindow
{
    private bool displayLayoutQueued;

    private void BeginPanelTracking()
    {
        outsidePanelPress = false;
        RefreshTransientTracking();
    }

    private void EndPanelTracking()
    {
        outsidePanelPress = false;
        panelKeyboardFocus = false;
        if (menuOpen && menuOwner == panel) HideMenu(restoreOwner: false);
        RefreshTransientTracking();
    }

    private void UpdateTransientFocusCues(in Message message)
    {
        bool keyboard = message.Id is KeyDown or 0x0104; // WM_SYSKEYDOWN
        if (!keyboard && message.Id is not (0x0201 or 0x0204 or 0x0207 or 0x020B)) return;

        if (menuOpen && OwnsForeground(menuWindow, message.Window))
        {
            if (!keyboard && menuKeyboardFocus)
            {
                menuKeyboardFocus = false;
                foreach (nint row in menuControls) InvalidateRect(row, 0, false);
            }
            return;
        }
        if (!panelVisible || panelKeyboardFocus == keyboard || !OwnsForeground(panel, message.Window)) return;
        panelKeyboardFocus = keyboard;
        nint focus = GetFocus();
        if (IsChild(panel, focus)) InvalidateRect(focus, 0, false);
    }

    private void RefreshTransientTracking()
    {
        if (!menuOpen) outsideMenuPress = false;
        bool needed = !closing && (PanelSessionActive || menuOpen);
        if (needed != trackingInput)
        {
            trackingInput = needed;
            if (needed)
            {
                leftDown = GetAsyncKeyState(1) < 0;
                rightDown = GetAsyncKeyState(2) < 0;
                transientInput.Start(QueueInputCheck, OnTransientPointerPressed);
            }
            else
            {
                transientInput.Stop();
                outsidePanelPress = outsideMenuPress = false;
            }
        }

        // Refresh menu hover and keep dismissal functional if a Windows hook is unavailable.
        bool useTimer = needed && (menuOpen || (transientInput is PanelInputMonitor monitor &&
            (!monitor.IsWatchingForeground || !monitor.IsWatchingPointer)));
        if (useTimer) SetTimer(host, PreviewTimer, 60, 0);
        else KillTimer(host, PreviewTimer);
    }

    private void PollTransientInput()
    {
        if (!trackingInput) return;
        if (transientInput is PanelInputMonitor monitor && !monitor.IsWatchingPointer)
        {
            bool left = GetAsyncKeyState(1) < 0, right = GetAsyncKeyState(2) < 0;
            bool pressed = (left && !leftDown) || (right && !rightDown);
            (leftDown, rightDown) = (left, right);
            if (pressed && GetCursorPos(out Point cursor)) OnTransientPointerPressed(WindowFromPoint(cursor));
        }
        CheckForeground();
    }

    private void OnTransientPointerPressed(nint target)
    {
        if (!trackingInput || closing) return;
        bool panelInput = (panelVisible && OwnsForeground(panel, target)) || (preview && OwnsForeground(settingsWindow, target));
        if (menuOpen)
        {
            if (OwnsForeground(menuWindow, target)) return;
            outsideMenuPress = true;
            if (menuOwner == panel && !panelInput) outsidePanelPress = true;
        }
        else if (PanelSessionActive && !panelInput) outsidePanelPress = true;

        if (outsideMenuPress || outsidePanelPress) QueueInputCheck();
    }

    private void QueueInputCheck()
    {
        if (inputCheckQueued || closing) return;
        inputCheckQueued = true;
        Post(() =>
        {
            inputCheckQueued = false;
            CheckForeground();
        });
    }

    private void CheckForeground()
    {
        if (closing) return;
        nint foreground = transientInput.Foreground;
        if (outsideMenuPress)
        {
            outsideMenuPress = false;
            bool keepPanel = !outsidePanelPress && menuOwner == panel;
            HideMenu(restoreOwner: keepPanel);
            foreground = transientInput.Foreground;
        }
        if (menuOpen)
        {
            TrackMenu(foreground);
            if (menuOpen) return;
            foreground = transientInput.Foreground;
        }

        bool settingsActive = OwnsForeground(settingsWindow, foreground) && IsWindowVisible(settingsWindow) && !IsIconic(settingsWindow);
        bool settingsActivated = settingsActive && !settingsWasActive;
        settingsWasActive = settingsActive;
        if (PanelSessionActive)
        {
            bool panelActive = panelVisible && OwnsForeground(panel, foreground);
            bool focusMovedAway = preview ? !settingsActive : foreground != 0 && foreground != openingForeground;
            if (outsidePanelPress || (!panelActive && focusMovedAway))
            {
                HidePanel();
            }
            else if (panelActive)
            {
                preview = false;
                openingForeground = foreground;
            }
        }

        // Reopening on activation is deliberate. Repeated foreground checks while the
        // settings window stays active must not restart a canceled preview.
        if (settingsActivated && !PanelSessionActive && TryGetSettingsAnchor(out Point anchor))
            ShowPanelAt(anchor, asPreview: true);
    }

    private bool TryGetSettingsAnchor(out Point anchor)
    {
        anchor = default;
        if (!GetWindowRect(settingsWindow, out Rect bounds)) return false;
        anchor = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
        return true;
    }

    private void ReanchorSettingsPreview()
    {
        if (!preview || !PanelSessionActive || IsIconic(settingsWindow) || !TryGetSettingsAnchor(out Point anchor)) return;
        if (MonitorFromPoint(panelAnchor, 2) == MonitorFromPoint(anchor, 2)) return;
        panelAnchor = anchor;
        LayoutPanel();
    }

    private void QueueDisplayLayout()
    {
        if (displayLayoutQueued || closing) return;
        displayLayoutQueued = true;
        Post(() =>
        {
            displayLayoutQueued = false;
            HideMenu();
            if (settingsWindow != 0 && IsWindowVisible(settingsWindow) && !IsIconic(settingsWindow) &&
                GetWindowRect(settingsWindow, out Rect frame)) ResizeSettings(frame);
            if (!PanelSessionActive) return;
            if (preview && TryGetSettingsAnchor(out Point anchor)) panelAnchor = anchor;
            LayoutPanel();
        });
    }

    private static bool OwnsForeground(nint window, nint target)
    {
        if (window == 0 || target == 0) return false;
        if (window == target || IsChild(window, target)) return true;

        // Walk each owner. GA_ROOTOWNER jumps straight to the hidden desktop host,
        // which would incorrectly exclude a popup owned by the settings window.
        for (nint owner = GetAncestor(target, 2); owner != 0; owner = GetWindow(owner, 4))
            if (owner == window) return true;
        return false;
    }
}
