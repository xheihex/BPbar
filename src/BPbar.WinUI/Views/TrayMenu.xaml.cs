// SPDX-License-Identifier: MIT
using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace BPbar.WinUI;

public sealed partial class TrayMenu : UserControl
{
    private Action pendingCommand;

    internal TrayMenu(Action showPanel, Action refresh, Action settings, Action openFolder, Action exit)
    {
        InitializeComponent();
        Bind(PanelItem, showPanel);
        Bind(RefreshItem, refresh);
        Bind(SettingsItem, settings);
        Bind(FolderItem, openFolder);
        Bind(ExitItem, exit);
        Flyout.Closed += (_, _) => DispatchCommand();
    }

    internal MenuFlyout Flyout => Actions;
    internal bool CanRefresh { set => RefreshItem.IsEnabled = value; }

    private void Bind(MenuFlyoutItem item, Action command)
    {
        item.Click += (_, _) =>
        {
            pendingCommand = command;
            if (Flyout.IsOpen) Flyout.Hide();
            else DispatchCommand();
        };
    }

    private void DispatchCommand()
    {
        Action command = pendingCommand;
        pendingCommand = null;
        if (command != null) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => command());
    }
}
