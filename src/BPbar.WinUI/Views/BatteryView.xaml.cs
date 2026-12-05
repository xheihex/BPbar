// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BPbar.WinUI;

public sealed partial class BatteryView : UserControl
{
    private readonly Action refresh, settings;
    private readonly Action<DeviceGroup> reconnect, remove;

    internal BatteryView(Action refresh, Action settings, Action<DeviceGroup> reconnect, Action<DeviceGroup> remove)
    {
        this.refresh = refresh;
        this.settings = settings;
        this.reconnect = reconnect;
        this.remove = remove;
        InitializeComponent();
    }

    internal event Action ContentHeightChanged;

    internal void Update(Snapshot snapshot, bool refreshing, Settings preferences, Func<string, ReconnectStatus> reconnectStatus)
    {
        var cached = DisplayModel.PanelOrder(DisplayModel.CachedGroups(snapshot, preferences));
        var visible = DisplayModel.VisibleGroups(snapshot, preferences).Select(g => g.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
        while (Cards.Children.Count > cached.Length) Cards.Children.RemoveAt(Cards.Children.Count - 1);
        for (int i = 0; i < cached.Length; ++i)
        {
            if (i == Cards.Children.Count)
            {
                var card = new DeviceCard();
                card.Configure(reconnect, remove);
                Cards.Children.Add(card);
            }
            var group = cached[i];
            ((DeviceCard)Cards.Children[i]).Update(visible.Contains(group.Address) ? group : null,
                snapshot == null, refreshing, reconnectStatus(group.Address));
        }
        Cards.Visibility = visible.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RefreshButton.IsEnabled = !refreshing;
        RefreshButton.Content = refreshing ? "正在读取…" : "立即刷新";
        UpdatedText.Text = snapshot == null ? "等待首次读取" : snapshot.CheckedUtc.ToLocalTime().ToString("HH:mm:ss") + " 更新";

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
