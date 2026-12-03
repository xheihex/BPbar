// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;
using static BPbar.Portable.Win32;

namespace BPbar.Portable;

internal sealed partial class PortableWindow
{
    private const uint PanelPrepareFrame = App + 3, PanelRevealFrame = App + 4;
    private const nuint PanelWarmUpTimer = 3, PanelRevealTimer = 4;
    private const uint PanelCloakAttribute = 13, PanelTransitionsDisabled = 3;
    private const uint InvalidateAndPaintAll = 0x0001 | 0x0080 | 0x0100;
    private const uint PreserveWindowPosition = NoMove | NoSize | NoZOrder | NoActivate;
    private const uint ShowPanelWindow = 0x0040, HideStagedWindow = 0x0080;

    private bool panelPreparing, panelCloaked;
    private int panelRequest, readyPanelRequest;
    private int panelFrameVersion, stagedPanelFrameVersion;

    private bool PanelSessionActive => panelVisible || panelPreparing;

    private void ConfigurePanelPresentation()
    {
        int disabled = 1;
        DwmSetWindowAttribute(panel, 2, ref disabled, sizeof(int)); // DWMNCRP_DISABLED
        DwmSetWindowAttribute(panel, PanelTransitionsDisabled, ref disabled, sizeof(int));
        DwmSetWindowAttribute(panel, 33, ref disabled, sizeof(int)); // DWMWCP_DONOTROUND; the GDI region sets the shape.
        int noBorder = -2;
        DwmSetWindowAttribute(panel, 34, ref noBorder, sizeof(int)); // DWMWA_COLOR_NONE
    }

    private void QueuePanelWarmUp() => SetTimer(host, PanelWarmUpTimer, 100, 0);

    private void WarmUpPanel()
    {
        KillTimer(host, PanelWarmUpTimer);
        if (closing || PanelSessionActive) return;
        GetCursorPos(out panelAnchor);
        LayoutPanel();
        if (!SetPanelCloak(true)) return;
        try
        {
            ShowPanelWithoutFocus();
            PaintStagedPanel();
        }
        finally { HidePanelWindow(); }
    }

    private void ShowPanelAt(Point anchor, bool asPreview)
    {
        if (closing) return;
        KillTimer(host, PanelWarmUpTimer);
        KillTimer(host, PanelRevealTimer);
        panelAnchor = anchor;
        preview = asPreview;
        openingForeground = transientInput.Foreground;

        if (panelVisible)
        {
            BeginPanelTracking();
            LayoutPanel();
            if (!asPreview) FocusPanel();
            return;
        }

        panelPreparing = true;
        int request = ++panelRequest;
        BeginPanelTracking();
        LayoutPanel();
        if (!PostMessage(host, PanelPrepareFrame, unchecked((nuint)request), 0)) PreparePanelFrame(request);
    }

    private void PreparePanelFrame(int request)
    {
        if (!IsCurrentPanelRequest(request)) return;
        if (SetPanelCloak(true))
        {
            ShowPanelWithoutFocus();
            PaintStagedPanel();
        }
        if (!IsCurrentPanelRequest(request)) return;

        readyPanelRequest = request;
        // Let the message loop handle queued focus changes and outside presses before revealing.
        if (SetTimer(host, PanelRevealTimer, 1, 0) == 0 &&
            !PostMessage(host, PanelRevealFrame, unchecked((nuint)request), 0))
            RevealPanelFrame(request);
    }

    private void RevealPanelOnTimer()
    {
        KillTimer(host, PanelRevealTimer);
        RevealPanelFrame(readyPanelRequest);
    }

    private void RevealPanelFrame(int request)
    {
        if (!IsCurrentPanelRequest(request) || readyPanelRequest != request) return;
        CheckForeground();
        if (!IsCurrentPanelRequest(request)) return;

        if (panelCloaked)
        {
            if (stagedPanelFrameVersion != panelFrameVersion)
            {
                PaintStagedPanel();
                CheckForeground();
                if (!IsCurrentPanelRequest(request)) return;
            }
            if (!SetPanelCloak(false))
            {
                HidePanel();
                return;
            }
        }
        else
        {
            // Systems without cloaking still receive a synchronous parent-and-child paint on show.
            ShowPanelWithoutFocus();
            RedrawPanelWindow();
        }

        if (!IsCurrentPanelRequest(request) || !IsWindowVisible(panel))
        {
            if (IsCurrentPanelRequest(request)) HidePanel();
            return;
        }
        panelPreparing = false;
        panelVisible = true;
        PanelVisibilityChanged?.Invoke(true);
        if (panelVisible && !preview) FocusPanel();
    }

    private bool IsCurrentPanelRequest(int request) => !closing && panelPreparing && request == panelRequest;

    private void MarkPanelFrameDirty() => panelFrameVersion++;

    // SetWindowPos also preserves focus when the launcher supplied a startup show state.
    private void ShowPanelWithoutFocus() => SetWindowPos(panel, 0, 0, 0, 0, 0, PreserveWindowPosition | ShowPanelWindow);

    private bool RedrawPanelWindow() => RedrawWindow(panel, 0, 0, InvalidateAndPaintAll);

    private void PaintStagedPanel()
    {
        int version = panelFrameVersion;
        if (!IsWindowVisible(panel) || !RedrawPanelWindow()) return;
        GdiFlush();
        stagedPanelFrameVersion = version;
    }

    private bool SetPanelCloak(bool hideFromDesktop)
    {
        if (panelCloaked == hideFromDesktop) return true;
        int cloak = hideFromDesktop ? 1 : 0;
        if (DwmSetWindowAttribute(panel, PanelCloakAttribute, ref cloak, sizeof(int)) < 0) return false;
        panelCloaked = hideFromDesktop;
        return true;
    }

    private void FocusPanel()
    {
        SetForegroundWindow(panel);
        if (GetForegroundWindow() == panel) SetFocus(panel);
    }

    private void HidePanel()
    {
        if (!PanelSessionActive) return;
        bool wasVisible = panelVisible;
        panelVisible = panelPreparing = false;
        panelRequest++;
        KillTimer(host, PanelRevealTimer);
        EndPanelTracking();
        preview = false;
        panelError = "";
        panelScrollOffset = 0;
        HidePanelWindow();
        if (wasVisible) PanelVisibilityChanged?.Invoke(false);
    }

    private void HidePanelWindow()
    {
        if (IsWindowVisible(panel)) SetWindowPos(panel, 0, 0, 0, 0, 0, PreserveWindowPosition | HideStagedWindow);
        SetPanelCloak(false);
    }

    [DllImport("user32.dll")] private static extern bool RedrawWindow(nint window, nint rect, nint region, uint flags);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
