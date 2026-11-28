// SPDX-License-Identifier: MIT
using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using VirtualKey = Windows.System.VirtualKey;

namespace BPbar.WinUI;

public sealed partial class SettingsView : UserControl
{
    private static readonly string[] Themes = { "System", "Light", "Dark" };

    private readonly Func<Settings, string> applySettings;
    private readonly Func<bool, string> applyStartup;
    private readonly DispatcherQueueTimer intervalEdit;
    private Settings current;
    private bool startupEnabled, applying, invalidInterval;
    private string applyError;

    internal SettingsView(Settings settings, Func<Settings, string> applySettings, bool startupEnabled, Func<bool, string> applyStartup)
    {
        current = settings;
        this.applySettings = applySettings;
        this.startupEnabled = startupEnabled;
        this.applyStartup = applyStartup;
        InitializeComponent();

        SetChoices();
        StartupToggle.IsOn = startupEnabled;
        IntervalInput.Text = current.PollSeconds.ToString();
        ThemeChoice.SelectionChanged += (_, _) => ApplyChoices();
        DisconnectedChoice.SelectionChanged += (_, _) => ApplyChoices();
        TrayChoice.SelectionChanged += (_, _) => ApplyChoices();
        StartupToggle.Toggled += (_, _) => ApplyStartup();
        IntervalLess.Click += (_, _) => Step(-1);
        IntervalMore.Click += (_, _) => Step(1);

        intervalEdit = DispatcherQueue.CreateTimer();
        intervalEdit.Interval = TimeSpan.FromMilliseconds(250);
        intervalEdit.IsRepeating = false;
        intervalEdit.Tick += (_, _) => ApplyInterval();
        IntervalInput.TextChanged += (_, _) => ScheduleIntervalEdit();
        IntervalInput.LostFocus += (_, _) => FlushIntervalEdit();
        IntervalInput.PreviewKeyDown += OnIntervalKey;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape || ThemeChoice.IsDropDownOpen || DisconnectedChoice.IsDropDownOpen || TrayChoice.IsDropDownOpen)
                return;
            e.Handled = true;
            CloseRequested?.Invoke();
        };
    }

    internal event Action<string> ThemeChanged;
    internal event Action ErrorSizeChanged;
    internal event Action CloseRequested;

    private void SetChoices()
    {
        ThemeChoice.SelectedIndex = Math.Max(0, Array.IndexOf(Themes, current.Theme));
        DisconnectedChoice.SelectedIndex = current.HideDisconnected ? 1 : 0;
        TrayChoice.SelectedIndex = current.SeparateIcons ? 0 : 1;
    }

    private void ApplyChoices()
    {
        if (applying || ThemeChoice.SelectedIndex < 0 || DisconnectedChoice.SelectedIndex < 0 || TrayChoice.SelectedIndex < 0) return;
        Settings next = current.Copy();
        next.Theme = Themes[ThemeChoice.SelectedIndex];
        next.HideDisconnected = DisconnectedChoice.SelectedIndex == 1;
        next.SeparateIcons = TrayChoice.SelectedIndex == 0;
        ApplyPreferences(next);
    }

    private void ApplyStartup()
    {
        bool enabled = StartupToggle.IsOn;
        if (applying || startupEnabled == enabled) return;
        applying = true;
        try
        {
            applyError = applyStartup(enabled);
            if (applyError == null) startupEnabled = enabled;
            else StartupToggle.IsOn = startupEnabled;
        }
        finally
        {
            applying = false;
            UpdateError();
        }
    }

    private void ApplyPreferences(Settings next)
    {
        if (current.HasSamePreferences(next)) return;
        applying = true;
        try
        {
            applyError = applySettings(next);
            if (applyError != null)
            {
                SetChoices();
                if (next.PollSeconds != current.PollSeconds) IntervalInput.Text = current.PollSeconds.ToString();
                return;
            }

            bool themeChanged = next.Theme != current.Theme;
            current = next;
            if (themeChanged) ThemeChanged?.Invoke(next.Theme);
        }
        finally
        {
            applying = false;
            UpdateError();
        }
    }

    private void ScheduleIntervalEdit()
    {
        if (applying || (!invalidInterval && !intervalEdit.IsRunning && IntervalInput.Text == current.PollSeconds.ToString())) return;
        intervalEdit.Stop();
        intervalEdit.Start();
    }

    private void OnIntervalKey(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Up: Step(1); break;
            case VirtualKey.Down: Step(-1); break;
            case VirtualKey.Enter: FlushIntervalEdit(); break;
            default: return;
        }
        e.Handled = true;
    }

    private bool TryReadInterval(out int seconds) => Int32.TryParse(IntervalInput.Text, out seconds)
        && seconds >= Settings.MinPollSeconds && seconds <= Settings.MaxPollSeconds;

    internal void FlushIntervalEdit()
    {
        if (intervalEdit.IsRunning || IntervalInput.Text != current.PollSeconds.ToString()) ApplyInterval();
    }

    private void ApplyInterval()
    {
        intervalEdit.Stop();
        if (applying) return;
        invalidInterval = !TryReadInterval(out int seconds);
        if (invalidInterval || seconds == current.PollSeconds)
        {
            UpdateError();
            return;
        }

        Settings next = current.Copy();
        next.PollSeconds = seconds;
        ApplyPreferences(next);
    }

    private void Step(int direction)
    {
        if (applying) return;
        if (!TryReadInterval(out int value)) value = current.PollSeconds;
        IntervalInput.Text = Math.Clamp(value + direction, Settings.MinPollSeconds, Settings.MaxPollSeconds).ToString();
        ApplyInterval();
    }

    private void UpdateError()
    {
        string message = applyError ?? (invalidInterval
            ? $"请输入 {Settings.MinPollSeconds}–{Settings.MaxPollSeconds} 之间的刷新秒数" : null);
        bool visible = message != null;
        if (ErrorBar.Message == (message ?? "") && ErrorBar.IsOpen == visible) return;
        ErrorBar.Message = message ?? "";
        ErrorBar.IsOpen = visible;
        ErrorBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ErrorSizeChanged?.Invoke();
    }
}
