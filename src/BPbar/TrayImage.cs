using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
namespace BPbar {
    internal static class TrayImage
    {
        [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
        public static Bitmap Draw(string letter, int? percent, bool connected, Color accent, Palette palette)
        {
            Bitmap bitmap=new Bitmap(32,32);
            using (Graphics g=Graphics.FromImage(bitmap))
            using (Font numberFont=new Font("Segoe UI",percent==100 ? 17.5f : 22f,FontStyle.Bold,GraphicsUnit.Pixel))
            using (StringFormat format=new StringFormat(StringFormat.GenericTypographic) { Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap })
            using (Brush bg=new SolidBrush(palette.Level(percent,connected)))
            using (Brush identity=new SolidBrush(accent))
            using (Brush fg=new SolidBrush(connected || percent.HasValue ? Color.White : (palette.Dark ? Color.White : Color.FromArgb(58,67,82))))
            {
                g.SmoothingMode=SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                g.FillRectangle(bg,0,0,32,32); g.FillRectangle(identity,0,0,32,4);
                g.DrawString(percent.HasValue && connected ? percent.ToString() : "—",numberFont,fg,new RectangleF(-2,4,36,28),format);
            }
            return bitmap;
        }

        public static Icon Create(string letter, int? percent, bool connected, Color accent, Palette palette)
        {
            using (Bitmap bitmap=Draw(letter,percent,connected,accent,palette))
            {
                IntPtr handle=bitmap.GetHicon();
                try { return (Icon)Icon.FromHandle(handle).Clone(); } finally { DestroyIcon(handle); }
            }
        }
    }
}
