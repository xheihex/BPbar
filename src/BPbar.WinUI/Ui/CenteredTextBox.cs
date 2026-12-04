// SPDX-License-Identifier: MIT
using Microsoft.UI.Xaml.Controls;

namespace BPbar.WinUI;

public sealed partial class CenteredTextBox : TextBox
{
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        // The default template leaves the editor stretched regardless of VerticalContentAlignment.
        if (GetTemplateChild("ContentElement") is ScrollViewer editor)
            editor.VerticalAlignment = VerticalContentAlignment;
    }
}
