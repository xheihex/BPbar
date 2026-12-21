// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;

namespace BPbar.MewUI;

internal sealed class BatteryView
{
    private readonly StackPanel cards = new StackPanel().Spacing(12);
    private readonly Dictionary<string, BatteryCard> entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Label empty = new Label().Text("没有已连接的设备").Height(64).CenterHorizontal();
    private readonly Label updated = new Label().FontSize(11).Right();
    private readonly Button refreshButton;
    private readonly Grid layout, footer;
    private readonly Action<DeviceGroup> reconnect, remove;
    private readonly Action<DeviceGroup, AudioFlow> switchAudio;

    internal Border Root { get; }
    internal double PreferredHeight { get; private set; }
    internal event Action SizeChanged;

    internal BatteryView(Action refresh, Action settings, Action<DeviceGroup> reconnect, Action<DeviceGroup> remove,
        Action<DeviceGroup, AudioFlow> switchAudio)
    {
        this.reconnect = reconnect;
        this.remove = remove;
        this.switchAudio = switchAudio;
        refreshButton = ActionButton("立即刷新", refresh);
        footer = new Grid().Columns("*,Auto").Height(54).Children(
            ActionButton("设置", settings).Left().Bottom(),
            new StackPanel().Spacing(3).Right().Bottom().Column(1).Children(updated, refreshButton));
        var body = new Grid().Children(cards, empty);
        var scroll = new ScrollViewer().Padding(0).BorderThickness(0)
            .Scroll(ScrollMode.Auto, ScrollMode.Disabled).Content(body);
        scroll.ScrollChanged += () =>
        {
            // Both arranged sizes are already rounded to physical pixels. Auto forgives
            // one pixel of overflow, but the last pixel of a device card must be reachable.
            scroll.VerticalScroll = scroll.ExtentHeight > scroll.ViewportHeight ? ScrollMode.Visible : ScrollMode.Auto;
        };
        layout = new Grid().Rows("*,Auto").Spacing(12).Children(
            scroll, footer.Row(1));
        Root = new Border().CornerRadius(10).BorderThickness(1).Padding(19).Child(layout);
        Root.FontFamily = "Microsoft YaHei UI";
        UpdateHeight();
    }

    internal static Button ActionButton(string text, Action click) =>
        new Button().Content(text, accessKey: false).OnClick(click).Height(32).MinWidth(0)
            .FontSize(13).Padding(12, 2).CornerRadius(6);

    internal void Update(DeviceGroup[] visibleGroups, DateTime? checkedUtc, bool refreshing,
        string theme, Func<string, ReconnectStatus> status, bool animate, Func<string, AudioCardState> audio)
    {
        var colors = new BatteryColors(theme);
        Root.Background = colors.Surface;
        Root.BorderBrush = colors.Frame;
        Root.Foreground = colors.Text;
        updated.Foreground = empty.Foreground = colors.Muted;
        updated.Text = checkedUtc?.ToLocalTime().ToString("HH:mm:ss' 更新'") ?? "等待首次读取";
        ((TextBlock)refreshButton.Content).Text = refreshing ? "正在读取…" : "立即刷新";
        refreshButton.IsEnabled = !refreshing;
        var retained = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in visibleGroups)
        {
            string key = CardKey(group);
            retained.Add(key);
            if (entries.TryGetValue(key, out var card) &&
                (card.Count != group.Values.Length || card.HasAudio != group.IsHeadset))
                RemoveCard(key, card);
            bool existing = entries.TryGetValue(key, out card);
            if (!existing)
            {
                card = new BatteryCard(group.Values.Length, group.IsHeadset, reconnect, remove, switchAudio);
                entries.Add(key, card);
            }
            card.Update(group, refreshing, status(group.Address), colors, existing && animate,
                group.IsHeadset ? audio(group.Address) : default);
        }
        foreach (var pair in entries.Where(item => !retained.Contains(item.Key)).ToArray())
        {
            if (animate) pair.Value.FadeOut(() =>
            {
                RemoveCard(pair.Key, pair.Value);
                UpdateHeight();
            });
            else RemoveCard(pair.Key, pair.Value);
        }
        // Fading cards retain their place until they release their height.
        var ordered = DisplayModel.PanelOrder(entries.Values.Select(card => card.Group).ToArray());
        for (int position = 0; position < ordered.Length; position++)
        {
            var root = entries[CardKey(ordered[position])].Root;
            if (position == cards.Count || cards[position] != root) cards.Insert(position, root);
        }
        UpdateHeight();
    }

    private static string CardKey(DeviceGroup group) => string.IsNullOrEmpty(group.Address) ? group.Name : group.Address;

    private void RemoveCard(string key, BatteryCard card)
    {
        if (!entries.TryGetValue(key, out var current) || current != card) return;
        card.StopAnimations();
        cards.Remove(card.Root);
        entries.Remove(key);
    }

    internal int PreferredHeightPixels(double scale)
    {
        // MewUI rounds each child's explicit height before StackPanel sums them.
        // Rounding the total just once can clip the last card on a fractional-DPI monitor.
        int body = entries.Count == 0 ? LayoutRounding.RoundToPixelInt(empty.Height, scale)
            : entries.Values.Sum(card => LayoutRounding.RoundToPixelInt(card.Root.Height, scale))
                + LayoutRounding.RoundToPixelInt((entries.Count - 1) * cards.Spacing, scale);
        return body + LayoutRounding.RoundToPixelInt(footer.Height, scale)
            + LayoutRounding.RoundToPixelInt(Root.Padding.VerticalThickness + Root.BorderThickness * 2 + layout.Spacing, scale);
    }

    private void UpdateHeight()
    {
        empty.IsVisible = entries.Count == 0;
        double height = PreferredHeightPixels(1);
        if (height == PreferredHeight) return;
        PreferredHeight = height;
        SizeChanged?.Invoke();
    }
}

internal sealed class BatteryCard
{
    private readonly TextBlock name = new TextBlock().FontSize(14).SemiBold().CenterVertical()
        .TextTrimming(TextTrimming.CharacterEllipsis);
    private readonly Label failure = new Label().Text("连接失败").FontSize(11).CenterVertical();
    private readonly Button reconnect, remove;
    private readonly HeadsetAudioView microphone, output;
    private readonly Reading[] readings;
    private readonly AnimationClock fade;
    internal DeviceGroup Group { get; private set; }
    internal Border Root { get; }
    internal int Count => readings.Length;
    internal bool HasAudio => microphone != null;

    internal BatteryCard(int count, bool headset, Action<DeviceGroup> reconnect, Action<DeviceGroup> remove,
        Action<DeviceGroup, AudioFlow> switchAudio)
    {
        bool multi = count > 1;
        static Button HeaderButton(string text, Action click) =>
            BatteryView.ActionButton(text, click).FontSize(11).Padding(6, 1).Width(66).Height(28);
        this.reconnect = HeaderButton("重新连接", () => reconnect(Group));
        this.remove = HeaderButton("删除", () => remove(Group));
        var header = new Grid().Columns("*,Auto").Spacing(6).Children(name,
            new StackPanel().Horizontal().Spacing(headset ? 8 : 4).CenterVertical().Column(1)
                .Children(failure, this.reconnect, this.remove));
        var columns = new UniformGrid().Rows(1).Spacing(headset ? 8 : 12);
        readings = Enumerable.Range(0, count).Select(_ => new Reading(multi, headset)).ToArray();
        foreach (var reading in readings) columns.Add(reading.Root);
        var content = new Grid().Rows("28,*").Spacing(3).Children(header);
        if (headset)
        {
            microphone = new HeadsetAudioView(AudioFlow.Input, multi, () => switchAudio(Group, AudioFlow.Input));
            output = new HeadsetAudioView(AudioFlow.Output, multi, () => switchAudio(Group, AudioFlow.Output));
            content.Add(new Grid().Columns("*,66,66").Spacing(8).Row(1)
                .Children(columns, microphone.Root.Column(1), output.Root.Column(2)));
        }
        else content.Add(columns.Row(1));
        Root = new Border().Height(multi ? 120 : 97)
            .Padding(14, 9).CornerRadius(10).BorderThickness(1).Child(content);
        fade = new AnimationClock(TimeSpan.FromMilliseconds(160)).AttachTo(Root);
        fade.TickCallback = t => Root.Opacity = 1 - t;
    }

    internal void Update(DeviceGroup next, bool refreshing, ReconnectStatus status, BatteryColors colors, bool animate,
        AudioCardState state)
    {
        fade.Stop();
        Root.Opacity = 1;
        Root.IsHitTestVisible = true;
        bool aggregate = next.ShowsHeadsetBattery;
        bool sameLayout = Group?.ShowsHeadsetBattery == aggregate;
        Group = next;
        microphone?.Update(next, state, colors);
        output?.Update(next, state, colors);
        Root.Background = colors.Card;
        Root.BorderBrush = colors.Outline;
        name.Text = next.Name;
        name.Foreground = next.ConnectionKnown && !next.HasComputerLink ? colors.Muted : colors.Text;
        bool offline = next.CanRemove && status != ReconnectStatus.Connected;
        failure.IsVisible = offline && status == ReconnectStatus.Failed;
        failure.Foreground = colors.Error;
        reconnect.IsVisible = remove.IsVisible = offline;
        reconnect.IsEnabled = remove.IsEnabled = !refreshing && status != ReconnectStatus.Connecting;
        ((TextBlock)reconnect.Content).Text = status == ReconnectStatus.Connecting ? "连接中…" : "重新连接";
        for (int i = 0; i < readings.Length; i++)
        {
            readings[i].Root.IsVisible = !aggregate || i != 1;
            readings[i].Update(aggregate && i == 0 ? next.HeadsetBattery : next.Values[i],
                colors, animate && (i >= 2 || sameLayout));
        }
    }

    internal void FadeOut(Action completed)
    {
        if (fade.IsRunning) return;
        Root.IsHitTestVisible = false;
        fade.CompletedCallback = completed;
        fade.Start();
    }

    internal void StopAnimations()
    {
        fade.Stop();
        foreach (var reading in readings) reading.StopAnimation();
    }

    private sealed class Reading
    {
        private readonly Label caption = new Label().FontSize(11);
        private readonly Label number = new Label().FontFamily("Segoe UI").Bold().CenterVertical();
        private readonly ProgressBar bar = new ProgressBar().Height(4).MinHeight(0).CornerRadius(2)
            .Padding(0).BorderThickness(0);
        private readonly AnimationClock clock;
        private int? target;
        private Color targetColor;
        internal Grid Root { get; }

        private readonly bool compact;

        internal Reading(bool multi, bool headset)
        {
            compact = multi && headset;
            Root = multi
                ? new Grid().Rows("18,*,4").Children(caption, number.Row(1), bar.Row(2))
                : new Grid().Columns("Auto,*").Spacing(16).Children(number, bar.Column(1).CenterVertical());
            clock = new AnimationClock(TimeSpan.FromMilliseconds(180)).AttachTo(bar);
        }

        internal void Update(DeviceValue value, BatteryColors colors, bool animate)
        {
            int? next = DisplayModel.HasLiveBattery(value) ? value.Percent : null;
            caption.Text = value.Name;
            caption.Foreground = colors.Muted;
            number.Text = DisplayModel.BatteryText(value);
            number.FontSize = compact ? next switch { null => 15, 100 => 21, _ => 26 } : next.HasValue ? 28 : 16;
            number.Foreground = next.HasValue ? colors.Text : colors.Muted;
            bar.Background = colors.Track;
            Color color = colors.Level(next);
            if (animate && target == next && targetColor == color) return;
            target = next;
            targetColor = color;
            clock.Stop();
            if (!animate)
            {
                bar.Value = next ?? 0;
                bar.Fill = color;
                return;
            }
            double from = bar.Value, to = next ?? 0;
            var initialColor = bar.Fill;
            clock.TickCallback = progress =>
            {
                bar.Value = from + (to - from) * progress;
                bar.Fill = initialColor.Lerp(color, progress);
            };
            clock.Start();
        }

        internal void StopAnimation() => clock.Stop();
    }
}
