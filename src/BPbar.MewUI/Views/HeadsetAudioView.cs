// SPDX-License-Identifier: MIT
using System;
using Aprillz.MewUI;
using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;

namespace BPbar.MewUI;

internal readonly record struct AudioCardState(HeadsetAudio Audio, bool Busy = false,
    AudioFlow Direction = default, bool Working = false, AudioChange? Feedback = null);

// One column per direction. Color indicates endpoint state, the badge indicates the available action.
internal sealed class HeadsetAudioView
{
    private const string MicPath = "M8.5 5.5a3.5 3.5 0 0 1 7 0v6a3.5 3.5 0 0 1 -7 0z M5 11a7 7 0 0 0 14 0 M12 18v4 M9 22h6";
    private const string AudioPath = "M3 9h4l5-5v16l-5-5H3z M16 8q4 4 0 8 M19 5q7 7 0 14";
    private readonly AudioFlow flow;
    private readonly Label caption = new Label().FontSize(11).CenterHorizontal().CenterVertical();
    private readonly PathShape icon;
    private readonly TextBlock symbol = new TextBlock().FontFamily("Segoe UI Symbol").FontSize(11)
        .CenterHorizontal().CenterVertical().Margin(0, 0, 0, 4);
    private readonly Border badge;
    private readonly Button button;
    private readonly TextBlock tooltip = new();
    internal Grid Root { get; }

    internal HeadsetAudioView(AudioFlow flow, bool multi, Action click)
    {
        this.flow = flow;
        bool mic = flow == AudioFlow.Input;
        caption.Text = mic ? "麦克风" : "音频";
        icon = new PathShape { StrokeThickness = 1.8, Viewbox = new Rect(0, 0, 24, 24), Stretch = Stretch.Uniform }
            .Data(mic ? MicPath : AudioPath).Size(22).CenterHorizontal().CenterVertical().Margin(0, 0, 7, 0);
        badge = new Border().Size(16).CornerRadius(8).BorderThickness(0).Padding(0)
            .Right().Bottom().Margin(0, 0, 3, 3).Child(symbol);
        button = new Button().Padding(0).MinWidth(0).MinHeight(0).CornerRadius(7).BorderThickness(1)
            .Content(new Grid().Children(icon, badge)).OnClick(click);
        button.ToolTip = tooltip;
        Root = new Grid().Rows("18,*").Spacing(multi ? 4 : 0).Children(caption, button.Row(1));
    }

    internal void Update(DeviceGroup group, AudioCardState state, BatteryColors colors)
    {
        var channel = state.Audio.Channel(flow);
        bool online = group.ComputerConnected != false && state.Audio.BluetoothConnected == true;
        bool available = online && channel.Available == true;
        bool selected = available && channel.Selection == DefaultSelection.Default;
        bool canSelect = online && state.Audio.CanSwitch(flow);
        bool refresh = flow == AudioFlow.Input && !available;
        bool working = state.Working && state.Direction == flow;
        var feedback = state.Direction == flow ? state.Feedback : null;
        string direction = flow == AudioFlow.Input ? "输入" : "输出";

        var palette = colors.Audio(available && channel.Selection != DefaultSelection.Unknown, selected);
        caption.Foreground = palette.Ink;
        icon.Stroke = palette.Ink;
        button.Background = palette.Tint;
        button.BorderBrush = palette.Edge;
        badge.Background = palette.Badge;
        symbol.Foreground = palette.Symbol;
        button.IsEnabled = !state.Busy && (canSelect || refresh);

        (string mark, string description) = (working, feedback) switch
        {
            (true, _) => ("…", refresh ? "正在检查端点" : "正在切换默认" + direction),
            (_, AudioChange.CheckSettings) => ("!", "切换失败，请检查 Windows 声音设置"),
            (_, AudioChange.Restored) => ("!", "切换失败，已恢复原设置"),
            (_, AudioChange.Unchanged) => ("!", "切换失败，原设置未变"),
            (_, AudioChange.Blocked) when canSelect => ("!", "设备状态已变化，请重试"),
            _ when selected => ("✓", "已是默认" + direction),
            _ when canSelect => ("→", (channel.Selection == DefaultSelection.Partial ? "部分默认" : "可用") +
                "，点击设为默认" + direction),
            _ when available => ("?", channel.Ambiguous ? "存在多个可用端点，无法唯一选择" : "可用，默认状态未知"),
            _ when channel.Available == null || state.Audio.BluetoothConnected == null => ("?", "状态未知"),
            _ when !online => ("−", "蓝牙未连接"),
            _ when refresh => ("↻", "暂不可用"),
            _ => ("−", "暂不可用")
        };
        if (refresh && !working) description += "，点击仅刷新状态";
        symbol.Text = mark;
        tooltip.Text = caption.Text + " · " + description;
        AutomationProperties.SetName(button, group.Name + "，" + tooltip.Text);
    }
}
