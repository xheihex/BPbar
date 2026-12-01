// SPDX-License-Identifier: MIT
using Microsoft.UI.Xaml.Controls;

namespace BPbar.WinUI;

public sealed partial class BatteryReading : UserControl
{
    public BatteryReading() => InitializeComponent();

    public string Label
    {
        get => Caption.Text;
        set => Caption.Text = value;
    }

    internal void Update(DeviceValue value, bool pending) => UpdateValue(value, pending, Reading, Meter);

    internal static void UpdateValue(DeviceValue value, bool pending, TextBlock reading, ProgressBar meter)
    {
        bool available = !pending && DisplayModel.HasLiveBattery(value);
        reading.Text = pending ? "—" : DisplayModel.BatteryText(value);
        reading.Style = UiTheme.Style(available || pending ? "BatteryValue" : "UnavailableBatteryValue");

        int percent = available ? value.Percent.Value : 0;
        meter.ShowError = available && percent <= 20;
        meter.ShowPaused = available && percent > 20 && percent <= 40;
        meter.Value = percent;
    }
}
