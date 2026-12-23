// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using Aprillz.MewUI;
using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;

namespace BPbar.MewUI;

internal sealed class SettingsView
{
    private static readonly string[] Themes = { "System", "Light", "Dark" };
    // Octicons mark-github-16, copyright GitHub Inc., MIT. Matches docs/ui-design/prototype.svg.
    private const string GitHubMark = "M6.766 11.328c-2.063-.25-3.516-1.734-3.516-3.656 0-.781.281-1.625.75-2.188-.203-.515-.172-1.609.063-2.062.625-.078 1.468.25 1.968.703.594-.187 1.219-.281 1.985-.281.765 0 1.39.094 1.953.265.484-.437 1.344-.765 1.969-.687.218.422.25 1.515.046 2.047.5.593.766 1.39.766 2.203 0 1.922-1.453 3.375-3.547 3.64.531.344.89 1.094.89 1.954v1.625c0 .468.391.734.86.547C13.781 14.359 16 11.53 16 8.03 16 3.61 12.406 0 7.984 0 3.563 0 0 3.61 0 8.031a7.88 7.88 0 0 0 5.172 7.422c.422.156.828-.125.828-.547v-1.25c-.219.094-.5.156-.75.156-1.031 0-1.64-.562-2.078-1.609-.172-.422-.36-.672-.719-.719-.187-.015-.25-.093-.25-.187 0-.188.313-.328.625-.328.453 0 .844.281 1.25.86.313.452.64.655 1.031.655s.641-.14 1-.5c.266-.265.47-.5.657-.656";
    private readonly PathShape mark = new PathShape().Data(GitHubMark).Size(16).CenterVertical();
    private readonly TextBlock repoName = new TextBlock().Inlines(new Run("xheihex/BPbar").Underline()).CenterVertical();
    private readonly Button repoButton;
    private readonly Func<Settings, string> applySettings;
    private readonly Func<bool, string> applyStartup;
    private readonly DispatcherTimer delay = new(TimeSpan.FromMilliseconds(250));
    private readonly ToggleSwitch startup = new();
    private readonly PreferenceChoice theme, offline, tray;
    private readonly TextBox interval = new TextBox().FontFamily("Segoe UI").Height(36).Padding(8, 2);
    private readonly TextBox hotkey = new TextBox().FontFamily("Segoe UI").Height(36).Padding(8, 2);
    private readonly Label hotkeyHint = new Label().Text("输入键名，如 Ctrl+Alt+B").FontSize(12);
    private readonly Label error = new Label().FontSize(12).TextWrapping(TextWrapping.Wrap);
    private readonly List<Border> dividers = new();
    private readonly List<Label> rowLabels = new();
    private readonly Border card;
    private Settings current;
    private bool startupEnabled, applying, invalid;
    private string lastError, hotkeyError;
    internal static WindowSize ClientSize => WindowSize.FitContentHeight(520, 436);
    internal Border Root { get; }
    internal bool IsChoiceOpen => theme.IsDropDownOpen || offline.IsDropDownOpen || tray.IsDropDownOpen;

    internal SettingsView(Settings current, Func<Settings, string> applySettings, bool startupEnabled,
        Func<bool, string> applyStartup, string hotkeyError = null)
    {
        this.current = current;
        this.applySettings = applySettings;
        this.startupEnabled = startupEnabled;
        this.applyStartup = applyStartup;
        this.hotkeyError = hotkeyError;
        theme = new PreferenceChoice("外观主题", new[] { "跟随系统", "浅色（白色）", "深色（黑色）" },
            Math.Max(0, Array.IndexOf(Themes, current.Theme)));
        offline = new PreferenceChoice("断联设备", new[] { "保留并变灰", "隐藏" }, current.HideDisconnected ? 1 : 0);
        tray = new PreferenceChoice("托盘图标", new[] { "一个图标显示最低电量", "每台设备一个图标" }, current.SeparateIcons ? 1 : 0);
        startup.IsChecked = startupEnabled;
        AutomationProperties.SetName(startup, "登录后启动");
        AutomationProperties.SetName(interval, "刷新间隔（秒）");
        interval.Text = current.PollSeconds.ToString(CultureInfo.InvariantCulture);
        var editor = new Grid().Columns("*,32,32,32").Spacing(4).Width(196).Children(
            interval,
            SmallButton("×", "清除刷新间隔", () => { interval.Text = ""; interval.Focus(); }).Column(1),
            SmallButton("−", "减少刷新秒数", () => Step(-1)).Column(2),
            SmallButton("+", "增加刷新秒数", () => Step(1)).Column(3));
        hotkey.Text = current.PanelHotkey;
        hotkey.Placeholder = "未设置";
        AutomationProperties.SetName(hotkey, "面板快捷键");
        var shortcutEditor = new Grid().Columns("*,32").Spacing(4).Width(196).Children(
            hotkey, SmallButton("×", "清除面板快捷键", () => SetHotkey("")).Column(1));
        var rows = new StackPanel();
        AddRow(rows, "登录后启动", startup);
        AddRow(rows, "外观主题", theme);
        AddRow(rows, "断联设备", offline);
        AddRow(rows, "托盘图标", tray);
        AddRow(rows, "刷新间隔（秒）", editor);
        AddRow(rows, "面板快捷键", shortcutEditor, hotkeyHint);
        card = new Border().Padding(15, 0).CornerRadius(10).BorderThickness(1).Child(rows);
        repoButton = new Button().StyleName("flat-button").Padding(9, 4).CenterHorizontal().Height(32)
            .Content(new StackPanel().Horizontal().Spacing(6).Children(mark, repoName)).OnClick(OpenRepository);
        AutomationProperties.SetName(repoButton, "在浏览器中打开 xheihex/BPbar");
        // The 32-DIP link row supplies the space above and below its 16-DIP mark.
        // Only a visible validation message adds another row under the settings card.
        Root = new Border().BorderThickness(0).Padding(20, 20, 20, 0).Child(
            new ScrollViewer().Scroll(ScrollMode.Auto, ScrollMode.Disabled).Padding(0).BorderThickness(0)
                .Content(new StackPanel().Children(card, error.Margin(0, 12, 0, 0), repoButton)));
        Root.FontFamily = "Microsoft YaHei UI";
        UpdateError();
        ApplyTheme(current.Theme);

        delay.Tick += FlushIntervalEdit;
        interval.TextChanged += _ => { if (!applying) { delay.Stop(); delay.Start(); } };
        interval.LostFocus += FlushIntervalEdit;
        interval.KeyDown += e =>
        {
            switch (e.Key)
            {
                case Key.Enter: FlushIntervalEdit(); break;
                case Key.Up: Step(1); break;
                case Key.Down: Step(-1); break;
                default: return;
            }
            e.Handled = true;
        };
        foreach (var choice in new[] { theme, offline, tray })
            choice.SelectionChanged += _ => ApplyChoices();
        startup.CheckedChanged += SetStartup;
        hotkey.KeyDown += HotkeyKeyDown;
        hotkey.LostFocus += FlushHotkeyEdit;
    }

    private void HotkeyKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && hotkey.Text != current.PanelHotkey)
            hotkey.Text = current.PanelHotkey;
        else if (e.Key == Key.Enter)
            SetHotkey(hotkey.Text);
        else
        {
            // Leave plain text, selection and clipboard shortcuts to the text editor.
            uint key = e.Key switch
            {
                >= Key.F1 and <= Key.F24 => 0x70 + (uint)(e.Key - Key.F1),
                >= Key.A and <= Key.Z when e.ControlKey && e.AltKey => 'A' + (uint)(e.Key - Key.A),
                >= Key.D0 and <= Key.D9 when e.ControlKey && e.AltKey => '0' + (uint)(e.Key - Key.D0),
                _ => 0
            };
            if (key == 0) return;
            uint modifiers = (e.ControlKey ? PanelShortcut.Control : 0) | (e.AltKey ? PanelShortcut.Alt : 0)
                | (e.ShiftKey ? PanelShortcut.Shift : 0) | (e.MetaKey ? PanelShortcut.Win : 0);
            SetHotkey(new PanelShortcut(modifiers, key).ToString());
        }
        e.Handled = true;
    }

    private void FlushHotkeyEdit()
    {
        if (hotkey.Text != current.PanelHotkey) SetHotkey(hotkey.Text);
    }

    internal void FlushEdits()
    {
        FlushIntervalEdit();
        FlushHotkeyEdit();
    }

    private void SetHotkey(string input)
    {
        if (!PanelShortcut.TryParse(input, out var shortcut))
            hotkeyError = PanelShortcut.FormatHint;
        else
        {
            var next = current.Copy();
            next.PanelHotkey = shortcut.ToString();
            if (next.PanelHotkey != current.PanelHotkey || hotkeyError != null)
            {
                hotkeyError = applySettings(next);
                if (hotkeyError == null) current = next;
            }
        }
        hotkey.Text = current.PanelHotkey;
        hotkey.SelectAll();
        UpdateError();
    }

    private static Button SmallButton(string glyph, string name, Action click)
    {
        var button = BatteryView.ActionButton(glyph, click).Height(36).Padding(0).Width(32);
        AutomationProperties.SetName(button, name);
        return button;
    }

    private void AddRow(StackPanel rows, string name, FrameworkElement editor, Label hint = null)
    {
        var label = new Label().Text(name).FontSize(13).CenterVertical();
        FrameworkElement title = hint == null ? label : new StackPanel().Children(label, hint).CenterVertical();
        var row = new Grid().Height(52).Columns("*,Auto").Spacing(8)
            .Children(title, editor.Column(1).CenterVertical().Right());
        if (rows.Count != 0)
        {
            var divider = new Border().BorderThickness(0).Height(1).Top().ColumnSpan(2);
            dividers.Add(divider);
            row.Add(divider);
        }
        rowLabels.Add(label);
        rows.Add(row);
    }

    internal void ApplyTheme(string value)
    {
        var colors = new BatteryColors(value);
        Root.Background = colors.Surface;
        Root.Foreground = colors.Text;
        card.Background = colors.Card;
        card.BorderBrush = colors.Outline;
        repoButton.Foreground = repoName.Foreground = colors.Text;
        mark.Fill = colors.Text;
        error.Foreground = colors.Error;
        hotkeyHint.Foreground = colors.Muted;
        foreach (var divider in dividers) divider.Background = colors.Outline;
        foreach (var label in rowLabels) label.Foreground = colors.Text;
        foreach (var choice in new[] { theme, offline, tray }) choice.ApplyTheme(colors);
    }

    private void SetStartup(bool enabled)
    {
        if (applying || enabled == startupEnabled) return;
        applying = true;
        try
        {
            lastError = applyStartup(enabled);
            if (lastError == null) startupEnabled = enabled;
            else startup.IsChecked = startupEnabled;
        }
        finally { applying = false; }
        UpdateError();
    }

    private void ApplyChoices()
    {
        if (applying) return;
        var next = current.Copy();
        next.Theme = Themes[theme.SelectedIndex];
        next.HideDisconnected = offline.SelectedIndex == 1;
        next.SeparateIcons = tray.SelectedIndex == 1;
        Apply(next);
    }

    private bool TryRead(out int seconds) => int.TryParse(interval.Text, NumberStyles.None,
        CultureInfo.InvariantCulture, out seconds) && seconds >= Settings.MinPollSeconds && seconds <= Settings.MaxPollSeconds;

    internal void FlushIntervalEdit()
    {
        delay.Stop();
        if (applying) return;
        invalid = !TryRead(out int seconds);
        if (!invalid && current.PollSeconds != seconds)
        {
            var next = current.Copy();
            next.PollSeconds = seconds;
            Apply(next);
        }
        UpdateError();
    }

    private void Step(int offset)
    {
        int basis = TryRead(out int value) ? value : current.PollSeconds;
        interval.Text = Math.Clamp(basis + offset, Settings.MinPollSeconds, Settings.MaxPollSeconds).ToString(CultureInfo.InvariantCulture);
        FlushIntervalEdit();
    }

    private void Apply(Settings next)
    {
        if (current.HasSamePreferences(next)) return;
        applying = true;
        try
        {
            lastError = applySettings(next);
            if (lastError == null)
            {
                bool changed = current.Theme != next.Theme;
                current = next;
                if (changed) ApplyTheme(next.Theme);
            }
            else
            {
                theme.SelectedIndex = Math.Max(0, Array.IndexOf(Themes, current.Theme));
                offline.SelectedIndex = current.HideDisconnected ? 1 : 0;
                tray.SelectedIndex = current.SeparateIcons ? 1 : 0;
                if (next.PollSeconds != current.PollSeconds) interval.Text = current.PollSeconds.ToString(CultureInfo.InvariantCulture);
            }
        }
        finally { applying = false; }
        UpdateError();
    }

    private void OpenRepository()
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/xheihex/BPbar") { UseShellExecute = true }); }
        catch (Exception ex) { lastError = "无法打开仓库链接：" + ex.Message; UpdateError(); }
    }

    private void UpdateError()
    {
        string other = lastError ?? (invalid ? $"请输入 {Settings.MinPollSeconds}–{Settings.MaxPollSeconds} 之间的刷新秒数" : null);
        error.Text = hotkeyError == null ? other ?? "" : other == null ? hotkeyError : hotkeyError + "\n" + other;
        error.IsVisible = error.Text.Length != 0;
    }
}
