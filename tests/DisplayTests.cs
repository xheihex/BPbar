// SPDX-License-Identifier: MIT
using System;
using System.Drawing;
using System.IO;
using BPbar;

internal static class DisplayTests
{
    private static int assertions;
    private static void Check(bool condition,string name)
    { if (!condition) throw new Exception("FAIL: "+name); assertions++; Console.WriteLine("PASS: "+name); }

    [STAThread] public static int Main(string[] args)
    {
        try
        {
            var legacy=JsonFiles.Json.Deserialize<Settings>("{\"SeparateIcons\":false,\"PollSeconds\":1}"); legacy.Normalize();
            Check(!legacy.SeparateIcons && legacy.Theme=="System" && !legacy.HideDisconnected && legacy.PollSeconds==15,"existing settings migrate without losing icon preference");
            var palette=Palette.For("Dark");
            Check(palette.Dark && !Palette.For("Light").Dark,"explicit light and dark palettes");
            Check(palette.Level(20,true)!=palette.Level(21,true) && palette.Level(40,true)!=palette.Level(41,true),"background colors change at 20 and 40 percent");
            Check(palette.Level(10,false)==palette.Level(null,true),"unknown and disconnected use a neutral background");

            string directory=args.Length>0 ? args[0] : AppDomain.CurrentDomain.BaseDirectory;
            Directory.CreateDirectory(directory);
            WpfUiTests.Run(directory,Check);
            using(var strip=new Bitmap(288,64))
            using(var g=Graphics.FromImage(strip))
            {
                g.Clear(Color.FromArgb(24,24,24)); int index=0;
                foreach(int? value in new int?[] { 100,60,40,21,20,5,0,null })
                    using(Bitmap icon=TrayImage.Draw("F",value,true,Color.CornflowerBlue,palette)) { g.DrawImageUnscaled(icon,index++*36,16); }
                strip.Save(Path.Combine(directory,"tray-levels.png"));
            }
            using(var atlas=new Bitmap(396,360))
            using(var g=Graphics.FromImage(atlas))
            {
                g.Clear(Color.FromArgb(24,24,24));
                for(int value=0;value<=100;value++)
                    using(Bitmap icon=TrayImage.Draw("F",value,true,Color.CornflowerBlue,palette))
                        g.DrawImageUnscaled(icon,(value%11)*36,(value/11)*36);
                atlas.Save(Path.Combine(directory,"tray-0-100.png"));
            }
            Console.WriteLine("All "+assertions+" display assertions passed."); return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }

}
