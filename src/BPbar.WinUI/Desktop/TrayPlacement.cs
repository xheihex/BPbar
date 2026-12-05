// SPDX-License-Identifier: MIT
using System;
using System.Drawing;

namespace BPbar
{
    internal static class TrayPlacement
    {
        public static int MaxPanelHeight(int displayHeight, int availableHeight) =>
            Math.Max(1, (int)Math.Min(availableHeight, (long)displayHeight * 2 / 3));

        public static Point Origin(Rectangle bounds, Rectangle work, int width, int height, int margin)
        {
            int x = work.Left > bounds.Left ? work.Left + margin : work.Right - width - margin;
            int y = work.Top > bounds.Top ? work.Top + margin : work.Bottom - height - margin;
            return new Point(Math.Max(work.Left, Math.Min(x, work.Right - width)),
                             Math.Max(work.Top, Math.Min(y, work.Bottom - height)));
        }
    }
}
