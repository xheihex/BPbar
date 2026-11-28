// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BPbar.WinUI;

public sealed partial class BatteryView : UserControl
{
    private readonly Action refresh, settings;

    internal BatteryView(Action refresh, Action settings, Action<DeviceGroup> reconnect, Action<DeviceGroup> remove)
    {
        this.refresh = refresh;
        this.settings = settings;
        InitializeComponent();
        Earbuds.Configure(reconnect, remove);
        Keyboard.Configure(reconnect, remove);
    }

    internal event Action ContentHeightChanged;

    internal void Update(Snapshot snapshot, bool refreshing, Settings preferences, Func<string, ReconnectStatus> reconnectStatus)
    {
        RequestedTheme = UiTheme.For(preferences.Theme);
        DeviceGroup[] groups = DisplayModel.VisibleGroups(snapshot, preferences);
        UpdateCard(Earbuds, groups.FirstOrDefault(group => group.Letter == "F"));
        UpdateCard(Keyboard, groups.FirstOrDefault(group => group.Letter == "K"));
        EmptyState.Visibility = groups.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshButton.IsEnabled = !refreshing;
        RefreshButton.Content = refreshing ? "正在读取…" : "立即刷新";
        UpdatedText.Text = snapshot == null ? "等待首次读取" : snapshot.CheckedUtc.ToLocalTime().ToString("HH:mm:ss") + " 更新";

        void UpdateCard(DeviceCard card, DeviceGroup group)
        {
            card.Update(group, snapshot == null, refreshing, group == null ? ReconnectStatus.Idle : reconnectStatus(group.Address));
        }
    }

    internal void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.Visibility = Visibility.Visible;
        ErrorBar.IsOpen = true;
        ContentHeightChanged?.Invoke();
    }

    private void OnErrorClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        ErrorBar.Visibility = Visibility.Collapsed;
        ContentHeightChanged?.Invoke();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs args) => refresh();
    private void OnSettingsClick(object sender, RoutedEventArgs args) => settings();
}
