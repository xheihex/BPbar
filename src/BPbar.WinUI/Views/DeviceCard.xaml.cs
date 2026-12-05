// SPDX-License-Identifier: MIT
using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace BPbar.WinUI;

public sealed partial class DeviceCard : UserControl
{
    private DeviceGroup current;
    private Action<DeviceGroup> reconnect, remove;

    public DeviceCard() => InitializeComponent();

    internal void Configure(Action<DeviceGroup> reconnect, Action<DeviceGroup> remove)
    {
        this.reconnect = reconnect;
        this.remove = remove;
    }

    internal void Update(DeviceGroup group, bool pending, bool refreshing, ReconnectStatus state)
    {
        current = group;
        Visibility = group == null ? Visibility.Collapsed : Visibility.Visible;
        if (group == null) return;

        bool connecting = state == ReconnectStatus.Connecting;
        bool connected = group.HasComputerLink || state == ReconnectStatus.Connected;
        bool failed = !connected && state == ReconnectStatus.Failed;
        DeviceName.Text = group.Name;
        Status.Text = connecting ? "连接中…" : failed ? "连接失败" :
            connected ? "已连接" : pending ? "正在读取" : group.ConnectionText;
        Status.Style = UiTheme.Style(failed ? "ErrorText" : "SecondaryText");
        AutomationProperties.SetName(ReconnectButton, "重新连接 " + group.Name);
        AutomationProperties.SetName(RemoveButton, "删除 " + group.Name + " 的缓存");
        Actions.Visibility = !pending && (group.CanRemove || connecting)
            ? Visibility.Visible : Visibility.Collapsed;
        ReconnectButton.IsEnabled = !connecting;
        RemoveButton.IsEnabled = !connecting && !refreshing;

        bool earbuds = group.Letter == "F";
        EarbudReadings.Visibility = earbuds ? Visibility.Visible : Visibility.Collapsed;
        KeyboardReading.Visibility = earbuds ? Visibility.Collapsed : Visibility.Visible;
        if (earbuds)
        {
            var first = group.ShowsHeadsetBattery ? group.HeadsetBattery : group.Values[0];
            LeftEarbud.Label = first.Name;
            LeftEarbud.Update(first, pending);
            Grid.SetColumnSpan(LeftEarbud, group.ShowsHeadsetBattery ? 2 : 1);
            RightEarbud.Visibility = group.ShowsHeadsetBattery ? Visibility.Collapsed : Visibility.Visible;
            RightEarbud.Update(group.Values[1], pending);
            ChargingCase.Update(group.Values[2], pending);
        }
        else
        {
            BatteryReading.UpdateValue(group.Values[0], pending, KeyboardValue, KeyboardMeter);
        }
    }

    private void OnReconnectClick(object sender, RoutedEventArgs args)
    {
        if (current != null) reconnect?.Invoke(current);
    }

    private void OnRemoveClick(object sender, RoutedEventArgs args)
    {
        if (current != null) remove?.Invoke(current);
    }
}
