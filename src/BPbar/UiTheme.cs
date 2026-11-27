// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace BPbar
{
    internal static class UiTheme
    {
        private const string ResourceName="BPbar.UiTheme.xaml";
        private const string ThemeMarker="BPbar.ThemeInstalled";
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
        public static ResourceDictionary Load()
        {
            using(Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName))
            {
                if(stream==null) throw new InvalidOperationException("Missing embedded UI resource: "+ResourceName);
                var dictionary=(ResourceDictionary)XamlReader.Load(stream);
                dictionary[ThemeMarker]=true;
                return dictionary;
            }
        }
        public static void Apply(FrameworkElement view,string theme) { Apply(view,Palette.For(theme)); }
        public static void Apply(FrameworkElement view,Palette palette)
        {
            if(!view.Resources.MergedDictionaries.Any(d=>d.Contains(ThemeMarker))) view.Resources.MergedDictionaries.Add(Load());
            bool dark=palette.Dark;
            Set(view,"BackgroundBrush",dark ? "#171A20" : "#F4F7FB");
            Set(view,"CardBrush",dark ? "#22262E" : "#FFFFFF");
            Set(view,"InputBrush",dark ? "#1B2028" : "#F6F8FC");
            Set(view,"TextBrush",dark ? "#EFF2F8" : "#1E283A");
            Set(view,"MutedBrush",dark ? "#969EAD" : "#6E798B");
            Set(view,"BorderBrush",dark ? "#3A404C" : "#DBE2EC");
            Set(view,"PanelSurfaceBorderBrush",dark ? "#515F73" : "#B9C4D2");
            Set(view,"HoverBrush",dark ? "#303A49" : "#E9EFF8");
            Set(view,"AccentBrush",dark ? "#4191F6" : "#2568C4");
            Set(view,"AccentHoverBrush",dark ? "#56A0FF" : "#347BDD");
            Set(view,"TrackBrush",dark ? "#3C424F" : "#E5EBF2");
            Set(view,"PositiveBrush",dark ? "#48B893" : "#187B56");
            Set(view,"DangerBrush",dark ? "#EF7782" : "#BE3541");
            view.Resources["IsDarkTheme"]=dark;
            view.UseLayoutRounding=true; view.SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(view,TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(view,TextRenderingMode.ClearType);
            var control=view as Control;
            if(control!=null)
            {
                control.FontFamily=new FontFamily("Microsoft YaHei UI"); control.FontSize=13;
                control.SetResourceReference(Control.ForegroundProperty,"TextBrush");
            }
            else
            {
                TextElement.SetFontFamily(view,new FontFamily("Microsoft YaHei UI"));
                TextElement.SetFontSize(view,13);
            }
            var window=view as Window;
            if(window!=null && !window.AllowsTransparency)
            {
                window.SetResourceReference(Control.BackgroundProperty,"BackgroundBrush");
                if(!window.Resources.Contains("CaptionHookInstalled"))
                {
                    window.Resources["CaptionHookInstalled"]=true;
                    window.SourceInitialized+=(s,e)=>ApplyWindowFrame(window);
                    window.Activated+=(s,e)=>ApplyWindowFrame(window);
                    window.Deactivated+=(s,e)=>ApplyWindowFrame(window);
                }
                ApplyWindowFrame(window);
            }
        }
        public static SolidColorBrush Brush(FrameworkElement view,string key) { return (SolidColorBrush)view.FindResource(key); }
        private static void Set(FrameworkElement view,string key,string hex)
        {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); brush.Freeze(); view.Resources[key]=brush;
        }
        public static void ApplyCaption(Window window,Palette palette) { Apply(window,palette); }
        public static void ApplyWindowFrame(Window window)
        {
            IntPtr handle=new WindowInteropHelper(window).Handle; if(handle==IntPtr.Zero) return;
            try
            {
                int dark=(bool)window.FindResource("IsDarkTheme") ? 1 : 0;
                DwmSetWindowAttribute(handle,20,ref dark,4);
                int caption=ColorRef(Brush(window,"BackgroundBrush").Color),text=ColorRef(Brush(window,"TextBrush").Color),border=ColorRef(Brush(window,"BorderBrush").Color);
                DwmSetWindowAttribute(handle,35,ref caption,4); DwmSetWindowAttribute(handle,36,ref text,4);
                DwmSetWindowAttribute(handle,34,ref border,4);
            }
            catch(DllNotFoundException) { }
            catch(EntryPointNotFoundException) { }
        }
        private static int ColorRef(Color color) { return color.R | color.G<<8 | color.B<<16; }
    }
}
