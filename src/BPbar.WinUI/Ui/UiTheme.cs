// SPDX-License-Identifier: MIT
using Microsoft.UI.Xaml;

namespace BPbar.WinUI;

internal static class UiTheme
{
    public static ElementTheme For(string theme) => theme switch
    {
        "Light" => ElementTheme.Light,
        "Dark" => ElementTheme.Dark,
        _ => ElementTheme.Default
    };

    public static Style Style(string key) => (Style)Application.Current.Resources[key];
}
