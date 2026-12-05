// SPDX-License-Identifier: MIT
using System;
using Aprillz.MewUI;
using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;

namespace BPbar.MewUI;

// ComboBox normally commits on arrow navigation. Keep focus and the applied value
// separate while a BPbar preference list is open.
internal sealed class PreferenceChoice : ComboBox
{
    private const double RowHeight = 36, Inset = 5;
    private readonly string[] options;
    private readonly Button[] buttons;
    private readonly Border[] markers;
    private BatteryColors colors;
    private Border surface;

    internal PreferenceChoice(string name, string[] options, int selected)
    {
        this.options = options;
        buttons = new Button[options.Length];
        markers = new Border[options.Length];
        this.Items(options).Width(196).Height(RowHeight).CornerRadius(6)
            .FontSize(13).Padding(16, 0).ChangeOnWheel(false);
        SelectedIndex = selected;
        AutomationProperties.SetName(this, name);
    }

    internal void ApplyTheme(BatteryColors next)
    {
        colors = next;
        Foreground = colors.Text;
        if (surface != null) SyncPopupContent(surface);
    }

    protected override UIElement CreatePopupContent()
    {
        var list = new StackPanel();
        for (int i = 0; i < options.Length; i++)
        {
            int index = i;
            var text = new Label().Text(options[i]).FontSize(13).Column(1).CenterVertical();
            markers[i] = new Border().Width(3).Height(16).BorderThickness(0).CornerRadius(2).Center();
            buttons[i] = new Button().Height(RowHeight).CornerRadius(6).StyleName("flat-button")
                .Padding(0).Content(new Grid().Columns("11,*").Children(markers[i], text))
                .OnClick(() => Commit(index)).OnKeyDown(e => Navigate(index, e));
            AutomationProperties.SetName(buttons[i], options[i]);
            list.Add(buttons[i]);
        }
        surface = new Border().CornerRadius(10).Padding(Inset - 1).BorderThickness(1).Child(list);
        return surface;
    }

    protected override void SyncPopupContent(UIElement popup)
    {
        if (surface == null || colors == null) return;
        surface.Background = colors.Card;
        surface.BorderBrush = colors.Outline;
        for (int i = 0; i < buttons.Length; i++)
        {
            markers[i].Background = i == SelectedIndex ? colors.Accent : Color.Transparent;
            buttons[i].Foreground = colors.Text;
            if (i == SelectedIndex) buttons[i].Background = colors.Selected;
            else buttons[i].ClearLocalValue(BackgroundProperty);
        }
    }

    protected override Rect CalculatePopupBounds(Window window, UIElement popup)
    {
        Point anchor = TranslatePoint(new Point(0, 0), window);
        double height = options.Length * RowHeight + 2 * Inset;
        double top = Math.Clamp(anchor.Y - Inset - SelectedIndex * RowHeight,
            0, Math.Max(0, window.ClientSize.Height - height));
        return new Rect(anchor.X, top, Bounds.Width, height);
    }

    protected override UIElement GetPopupFocusTarget(UIElement popup) => buttons[SelectedIndex];

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Up or Key.Down && !IsDropDownOpen)
        {
            IsDropDownOpen = true;
            e.Handled = true;
        }
        else base.OnKeyDown(e);
    }

    private void Navigate(int index, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down: buttons[Math.Min(options.Length - 1, index + 1)].Focus(); break;
            case Key.Up: buttons[Math.Max(0, index - 1)].Focus(); break;
            case Key.Home: buttons[0].Focus(); break;
            case Key.End: buttons[^1].Focus(); break;
            case Key.Enter: Commit(index); break;
            case Key.Escape: IsDropDownOpen = false; Focus(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Commit(int index)
    {
        IsDropDownOpen = false;
        Focus();
        SelectedIndex = index;
    }
}
