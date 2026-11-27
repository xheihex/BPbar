// SPDX-License-Identifier: MIT
// UI regression checks use only windows owned by this test process. They never
// query Bluetooth, alter app/settings.json, or inject input into another app.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BPbar;

internal static class WpfUiTests
{
    private static Action<bool,string> check;
    private static string output;
    private static readonly double[] scales={1,1.25,1.5,2};

    public static void Run(string directory,Action<bool,string> assertion)
    {
        check=assertion; output=directory;
        if(Application.Current==null) new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        foreach(string mode in new[] { "Light","Dark" })
        {
            TestPanel(mode);
            TestSettings(mode);
            TestMenu(mode);
        }
        TestSettingsError();
        TestMenuDispatch();
        check(!Application.Current.Windows.Cast<Window>().Any(w=>w.IsVisible),"UI tests leave no visible or unnamed test windows behind");
        File.WriteAllText(Path.Combine(output,"render-scope.txt"),
            "WPF preview images render the same DIP layout at 100%, 125%, 150% and 200% target DPI.\r\n"+
            "These are deterministic render checks, not a claim that the Windows monitor scale was changed.\r\n"+
            "Selected/focused rows exercise the same full-width background used by hover; actual pointer and keyboard interaction is separately checked in the desktop app.\r\n");
    }

    private static Snapshot Sample(bool rightOnly)
    {
        return new Snapshot { CheckedUtc=new DateTime(2026,11,27,0,0,0,DateTimeKind.Utc),Values=new[] {
            new DeviceValue { Name="左耳",Percent=rightOnly ? (int?)null : 85,Connected=!rightOnly,Status=rightOnly ? "未连接" : "已连接" },
            new DeviceValue { Name="右耳",Percent=81,Connected=true,Status="已连接" },
            new DeviceValue { Name="充电盒",Percent=100,Connected=true,Status="最近报告值" },
            new DeviceValue { Name="K380 键盘",Percent=90,Connected=true,Status="已连接" }
        }};
    }

    private static void TestPanel(string mode)
    {
        var panel=new BatteryPopup(()=>{},()=>{});
        try
        {
            panel.UpdateValues(Sample(true),false,new Settings { Theme=mode });
            ShowForTest(panel);
            check(!panel.ShowInTaskbar && panel.WindowStyle==WindowStyle.None,"battery "+mode+" panel is a taskbar-free flyout");
            var source=(System.Windows.Interop.HwndSource)PresentationSource.FromVisual(panel);
            check(panel.AllowsTransparency && source.CompositionTarget.BackgroundColor.A==0,
                "battery "+mode+" host leaves the area outside the rounded surface transparent");
            var cards=Find<StackPanel>(panel,"DeviceList");
            check(cards.Children.Count==2,"battery "+mode+" panel has exactly two device cards");
            string[] text=Descendants(panel).OfType<TextBlock>().Select(x=>x.Text).ToArray();
            check(text.Count(x=>x=="已连接")==2 && text.Count(x=>x=="未连接")==1 && text.Contains("81%") && text.Contains("100%"),"battery "+mode+" panel marks the group online and only the disconnected ear offline");
            SaveScales((FrameworkElement)panel.Content,"panel-right-only-"+mode.ToLowerInvariant());
            var offline=Sample(true); foreach(var value in offline.Values) { value.Connected=false; value.Percent=null; }
            panel.UpdateValues(offline,false,new Settings { Theme=mode,HideDisconnected=true }); Pump();
            check(cards.Children.Count==0 || cards.Children.Cast<UIElement>().All(x=>x.Visibility!=Visibility.Visible),"battery "+mode+" hidden devices do not leave empty cards");
            Save((FrameworkElement)panel.Content,"panel-empty-"+mode.ToLowerInvariant()+".png",1);
            var context=TrayMenu.Create(); context.Items.Add(new MenuItem { Header="设置" }); panel.ContextMenu=context;
            context.PlacementTarget=panel; context.IsOpen=true; Pump();
            panel.HandleDeactivation();
            check(panel.IsVisible && context.IsOpen,"battery "+mode+" retains its owner while an open menu is closing after deactivation");
            context.IsOpen=false; Pump();
            check(!panel.IsVisible,"battery "+mode+" hides after an outside focus change closes its menu");
            panel.Show(); context.IsOpen=true; Pump();
            panel.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(panel),Environment.TickCount,Key.Escape) { RoutedEvent=Keyboard.PreviewKeyDownEvent }); Pump();
            check(panel.IsVisible && !context.IsOpen,"battery "+mode+" Escape closes the open menu before hiding its panel");
            panel.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(panel),Environment.TickCount,Key.Escape) { RoutedEvent=Keyboard.PreviewKeyDownEvent }); Pump();
            check(!panel.IsVisible,"battery "+mode+" Escape hides the panel after its menu is closed");
        }
        finally { panel.AllowExit=true; panel.Close(); Pump(); }
    }

    private static void TestSettings(string mode)
    {
        bool submitted=false;
        var window=new SettingsWindow(new Settings { Theme=mode },(next,startup)=> {
            submitted=next.HideDisconnected && !next.SeparateIcons && next.PollSeconds==120 && next.Theme==mode; return null;
        },false);
        try
        {
            check(window.ShowInTaskbar && window.WindowStyle!=WindowStyle.None,"settings "+mode+" remains a normal desktop window");
            ShowForTest(window);
            var theme=Find<ComboBox>(window,"ThemeChoice");
            var disconnected=Find<ComboBox>(window,"DisconnectedChoice");
            var icons=Find<ComboBox>(window,"TrayChoice");
            var interval=Find<TextBox>(window,"IntervalInput");
            var error=Find<TextBlock>(window,"ErrorText");
            var save=Find<Button>(window,"SaveButton");
            check(error.Visibility==Visibility.Collapsed && error.ActualHeight<1,"settings "+mode+" has no reserved empty error row");
            check(!Descendants(window).OfType<TextBlock>().Any(x=>x.Name=="ErrorText"),"settings "+mode+" does not attach an empty error control before an error exists");
            check(!Descendants(interval).OfType<ScrollBar>().Any(),"settings "+mode+" single-line input has no unused scrollbar controls");
            var preferences=Find<Border>(window,"PreferencesCard");
            check(preferences.ActualHeight>0 && theme.ActualWidth>200 && interval.ActualWidth>0,"settings "+mode+" uses measured content rows and aligned fields");
            SaveScales((FrameworkElement)window.Content,"settings-"+mode.ToLowerInvariant());
            TestDropdown(theme,mode);
            disconnected.SelectedIndex=1; icons.SelectedIndex=1; interval.Text="120";
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            check(submitted,"settings "+mode+" submits the selected preferences through the existing save contract");
        }
        finally { if(!window.IsDisposed) window.Close(); Pump(); }
    }

    private static void TestDropdown(ComboBox combo,string mode)
    {
        int originalSelection=combo.SelectedIndex;
        combo.IsDropDownOpen=true; Pump(); combo.ApplyTemplate();
        Popup popup=(Popup)combo.Template.FindName("PART_Popup",combo);
        check(popup!=null && popup.IsOpen && popup.Child is FrameworkElement,"theme "+mode+" choice uses the real WPF popup");
        var child=(FrameworkElement)popup.Child; child.UpdateLayout();
        check(!Descendants(child).OfType<ScrollBar>().Any(),"theme "+mode+" fixed choices have no empty scrollbar controls");
        var dropdownBorder=(Border)combo.Template.FindName("DropdownBorder",combo);
        check(dropdownBorder!=null && HasUnclippedSingleShadow(child,dropdownBorder),"theme "+mode+" dropdown reserves space for one complete shadow");
        var items=new List<ComboBoxItem>();
        for(int i=0;i<combo.Items.Count;i++) items.Add((ComboBoxItem)combo.ItemContainerGenerator.ContainerFromIndex(i));
        check(items.All(x=>x!=null),"theme "+mode+" dropdown realizes all option rows");
        var backgrounds=items.Select(x=>(Border)x.Template.FindName("RowBackground",x)).ToArray();
        check(backgrounds.All(x=>x!=null) && items.Zip(backgrounds,(item,bg)=>Math.Abs(item.ActualWidth-bg.ActualWidth)<1).All(x=>x),"theme "+mode+" row highlight spans the complete option container");
        double widest=items.Max(x=>x.ActualWidth),narrowest=items.Min(x=>x.ActualWidth);
        check(widest-narrowest<1 && widest>=combo.ActualWidth-18,"theme "+mode+" short and long options have the same full width");
        var presenters=items.Select(x=>(FrameworkElement)x.Template.FindName("ContentPresenter",x)).ToArray();
        check(AlignedLeft(items.Cast<FrameworkElement>().ToArray(),presenters),"theme "+mode+" selected and unselected option labels share one text column");
        check(items.All(x=>x.Template.FindName("CheckMark",x)!=null),"theme "+mode+" checkmarks occupy a separate template column");
        var option=items[0];
        var hit=option.InputHitTest(new Point(option.ActualWidth-5,option.ActualHeight/2)) as DependencyObject;
        check(hit!=null && IsWithin(hit,option),"theme "+mode+" far-right option area participates in the row hit target");
        SaveScales(child,"dropdown-selected-"+mode.ToLowerInvariant(),true);
        combo.IsDropDownOpen=false; combo.SelectedIndex=originalSelection; Pump();
    }

    private static void TestMenu(string mode)
    {
        var menu=TrayMenu.Create();
        menu.Items.Add(new MenuItem { Header="显示电量面板" });
        menu.Items.Add(new MenuItem { Header="立即刷新",IsEnabled=false });
        menu.Items.Add(new MenuItem { Header="设置" });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header="打开程序文件夹" });
        menu.Items.Add(new MenuItem { Header="退出" });
        try
        {
            TrayMenu.Apply(menu,Palette.For(mode));
            menu.Placement=PlacementMode.AbsolutePoint; menu.HorizontalOffset=-10000; menu.VerticalOffset=-10000;
            menu.IsOpen=true; Pump(); menu.UpdateLayout();
            var items=menu.Items.OfType<MenuItem>().ToArray();
            var menuSurface=(Border)menu.Template.FindName("MenuSurface",menu);
            check(!menu.HasDropShadow && menuSurface!=null && HasUnclippedSingleShadow(menu,menuSurface),"tray "+mode+" uses one shadow with unclipped outer space");
            var backgrounds=items.Select(x=>(Border)x.Template.FindName("RowBackground",x)).ToArray();
            check(backgrounds.All(x=>x!=null) && items.Zip(backgrounds,(item,bg)=>Math.Abs(item.ActualWidth-bg.ActualWidth)<1).All(x=>x),"tray "+mode+" backgrounds stretch across complete menu rows");
            check(items.Max(x=>x.ActualWidth)-items.Min(x=>x.ActualWidth)<1 && items.Min(x=>x.ActualWidth)>=menu.ActualWidth-40,"tray "+mode+" command rows fill the menu independently of text length");
            var presenters=items.Select(x=>(FrameworkElement)x.Template.FindName("HeaderPresenter",x)).ToArray();
            check(AlignedLeft(items.Cast<FrameworkElement>().ToArray(),presenters),"tray "+mode+" command text has a shared horizontal origin");
            check(items.All(x=>x.ActualHeight>=34),"tray "+mode+" rows retain a complete minimum hit height");
            var separator=menu.Items.OfType<Separator>().Single();
            var separatorLine=Descendants(separator).OfType<Border>().FirstOrDefault(x=>x.Name=="SeparatorLine");
            var borderBrush=(SolidColorBrush)menu.FindResource("BorderBrush");
            var lineBrush=separatorLine==null ? null : separatorLine.Background as SolidColorBrush;
            double scale=VisualTreeHelper.GetDpi(separator).DpiScaleY;
            // Layout rounding may turn one DIP into two pixels at 150% scale.
            check(separatorLine!=null && lineBrush!=null && lineBrush.Color==borderBrush.Color && separatorLine.ActualHeight*scale<=Math.Ceiling(scale)+0.01,
                "tray "+mode+" separator uses the intended one-DIP theme line without a native white band");
            SaveScales(menu,"tray-menu-"+mode.ToLowerInvariant(),true);
        }
        finally { menu.IsOpen=false; Pump(); }
    }

    private static void TestMenuDispatch()
    {
        var menu=TrayMenu.Create(); bool called=false,closedBeforeAction=false;
        var command=TrayMenu.AddCommand(menu,"打开面板",()=> { called=true; closedBeforeAction=!menu.IsOpen; });
        menu.Placement=PlacementMode.AbsolutePoint; menu.HorizontalOffset=-10000; menu.VerticalOffset=-10000;
        menu.IsOpen=true; Pump();
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        check(!called && !menu.IsOpen,"menu closes before scheduling a command that changes window focus");
        Pump();
        check(called && closedBeforeAction,"window commands run after menu focus restoration instead of immediately hiding the new flyout");
    }

    private static void TestSettingsError()
    {
        int saves=0;
        var window=new SettingsWindow(new Settings { Theme="Dark" },(next,startup)=> { saves++; return "测试：保存失败"; },false);
        try
        {
            ShowForTest(window);
            var error=Find<TextBlock>(window,"ErrorText");
            var interval=Find<TextBox>(window,"IntervalInput");
            var save=Find<Button>(window,"SaveButton");
            double before=((FrameworkElement)window.Content).ActualHeight;
            interval.Text=""; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            check(saves==0 && error.Visibility==Visibility.Visible && !String.IsNullOrWhiteSpace(error.Text),"invalid refresh input blocks persistence and exposes one meaningful error");
            check(((FrameworkElement)window.Content).ActualHeight>before,"error message participates in natural layout instead of covering other controls");
            interval.Text="3601"; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            check(saves==0,"refresh value above the supported limit cannot be saved");
            interval.Text="60"; save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            check(saves==1 && window.IsVisible && error.Text.Contains("保存失败"),"persistence failure keeps the settings window open with the returned error");
            Save((FrameworkElement)window.Content,"settings-save-error.png",1);
            Find<Button>(window,"CancelButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            check(saves==1 && !window.IsVisible,"cancel closes the draft without an extra save");
        }
        finally { if(!window.IsDisposed) window.Close(); Pump(); }
    }

    private static bool AlignedLeft(FrameworkElement[] rows,FrameworkElement[] text)
    {
        if(text.Any(x=>x==null)) return false;
        double[] left=rows.Select((row,i)=>text[i].TranslatePoint(new Point(0,0),row).X).ToArray();
        return left.Max()-left.Min()<1 && left.Min()>=12;
    }

    private static bool HasUnclippedSingleShadow(FrameworkElement root,Border surface)
    {
        var shadow=surface.Effect as DropShadowEffect;
        if(shadow==null || Descendants(root).OfType<UIElement>().Count(x=>x.Effect is DropShadowEffect)!=1) return false;
        double space=shadow.BlurRadius/2+Math.Abs(shadow.ShadowDepth);
        return surface.Margin.Left>=space && surface.Margin.Right>=space && surface.Margin.Top>=space && surface.Margin.Bottom>=space;
    }

    private static bool IsWithin(DependencyObject target,DependencyObject ancestor)
    {
        for(DependencyObject current=target;current!=null;current=VisualTreeHelper.GetParent(current)) if(current==ancestor) return true;
        return false;
    }

    private static T Find<T>(DependencyObject root,string name) where T:FrameworkElement
    {
        T found=Descendants(root).OfType<T>().FirstOrDefault(x=>x.Name==name);
        var settings=root as SettingsWindow;
        if(found==null && settings!=null) found=settings.FindPart(name) as T;
        if(found==null) throw new InvalidOperationException("UI contract element missing: "+name);
        return found;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        int count=VisualTreeHelper.GetChildrenCount(root);
        for(int i=0;i<count;i++) foreach(var child in Descendants(VisualTreeHelper.GetChild(root,i))) yield return child;
    }

    private static void ShowForTest(Window window)
    {
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=-10000; window.Top=-10000; window.ShowActivated=false;
        window.ShowInTaskbar=false; window.Show(); Pump();
    }

    private static void SaveScales(FrameworkElement element,string name,bool shadow=false)
    {
        foreach(double scale in scales)
        {
            var bitmap=Save(element,name+"-"+((int)(scale*100))+".png",scale);
            if(shadow && scale==1) check(MaxEdgeAlpha(bitmap)<=8,name+" shadow fades before the outer image edge instead of being visibly clipped");
        }
    }

    private static RenderTargetBitmap Save(FrameworkElement element,string file,double scale)
    {
        element.UpdateLayout();
        int width=Math.Max(1,(int)Math.Ceiling(element.ActualWidth*scale));
        int height=Math.Max(1,(int)Math.Ceiling(element.ActualHeight*scale));
        var bitmap=new RenderTargetBitmap(width,height,96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create(Path.Combine(output,file))) encoder.Save(stream);
        Console.WriteLine("RENDER: "+file+" ("+width+"x"+height+", "+(96*scale)+" DPI)");
        return bitmap;
    }

    private static byte MaxEdgeAlpha(BitmapSource bitmap)
    {
        int width=bitmap.PixelWidth,height=bitmap.PixelHeight,stride=width*4;
        byte[] pixels=new byte[stride*height]; bitmap.CopyPixels(pixels,stride,0);
        byte max=0;
        for(int x=0;x<width;x++) { max=Math.Max(max,pixels[x*4+3]); max=Math.Max(max,pixels[(height-1)*stride+x*4+3]); }
        for(int y=0;y<height;y++) { max=Math.Max(max,pixels[y*stride+3]); max=Math.Max(max,pixels[y*stride+(width-1)*4+3]); }
        return max;
    }

    private static void Pump()
    { Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{})); }
}
