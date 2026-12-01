// SPDX-License-Identifier: MIT
// UI regression checks use only windows owned by this test process. They never
// query Bluetooth, alter app/settings.json, or inject input into another app.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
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
            TestReconnect(mode);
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
            var panelButtons=new[] { Find<Button>(panel,"SettingsButton"),Find<Button>(panel,"RefreshButton") };
            check(panelButtons.All(UsesKeyboardOnlyFocusVisual),"battery "+mode+" buttons use a keyboard-only focus cue");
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

    private static void TestReconnect(string mode)
    {
        const string earbuds="001122334455", keyboard="112233445566";
        string clicked=null;
        var panel=new BatteryPopup(()=>{},()=>{},g=>{},g=>clicked=g.Address);
        var settings=new Settings { Theme=mode };
        var feedback=new ReconnectFeedback();
        panel.IsVisibleChanged+=(s,e)=>feedback.SetPanelVisible((bool)e.NewValue);
        Func<string,ReconnectStatus> state=feedback.GetDisplayStatus;
        var offline=Sample(true);
        offline.EarbudAddress=earbuds; offline.KeyboardAddress=keyboard;
        foreach(var value in offline.Values) { value.Connected=false; value.Percent=null; }
        try
        {
            panel.UpdateValues(offline,false,settings,state);
            ShowForTest(panel);
            var cards=Find<StackPanel>(panel,"DeviceList");
            var earbudCard=cards.Children[0]; var keyboardCard=cards.Children[1];
            var reconnect=Descendants(earbudCard).OfType<Button>().Single(b=>Equals(b.Content,"重新连接"));
            check(reconnect.IsEnabled && Descendants(keyboardCard).OfType<Button>().Any(b=>Equals(b.Content,"重新连接")),
                "reconnect "+mode+" exposes an action on each addressed offline device");
            reconnect.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(clicked==earbuds,"reconnect "+mode+" dispatches to the clicked card's Bluetooth address");

            feedback.SetStatus(earbuds,ReconnectStatus.Connecting);
            panel.UpdateValues(offline,true,settings,state); Pump();
            earbudCard=cards.Children[0]; keyboardCard=cards.Children[1];
            check(Descendants(earbudCard).OfType<TextBlock>().Any(t=>t.Text=="连接中…")
                && Descendants(earbudCard).OfType<Button>().All(b=>!b.IsEnabled)
                && Descendants(keyboardCard).OfType<Button>().Single(b=>Equals(b.Content,"重新连接")).IsEnabled,
                "reconnect "+mode+" shows progress and blocks duplicate actions for the selected device only");

            feedback.SetStatus(keyboard,ReconnectStatus.Failed);
            panel.UpdateValues(offline,false,settings,state); Pump();
            keyboardCard=cards.Children[1];
            var failure=Descendants(keyboardCard).OfType<TextBlock>().Single(t=>t.Text=="连接失败");
            check(Equals(failure.Foreground,panel.FindResource("DangerBrush"))
                && Descendants(keyboardCard).OfType<Button>().Single(b=>Equals(b.Content,"重新连接")).IsEnabled,
                "reconnect "+mode+" displays the themed failure state and allows retry");
            SaveScales(panel.View,"panel-reconnect-"+mode.ToLowerInvariant());

            panel.Hide();
            feedback.SetStatus(earbuds,ReconnectStatus.Failed);
            feedback.SetPanelVisible(true);
            panel.UpdateValues(offline,false,settings,state);
            panel.Show(); Pump();
            earbudCard=cards.Children[0]; keyboardCard=cards.Children[1];
            check(Descendants(earbudCard).OfType<TextBlock>().Any(t=>t.Text=="连接失败")
                && AutomationProperties.GetName(keyboardCard).StartsWith("Logitech K380 · 未连接",StringComparison.Ordinal),
                "reconnect "+mode+" reopening shows the failure received while hidden and restores the already-shown card");

            feedback.SetStatus(earbuds,ReconnectStatus.Connected);
            panel.UpdateValues(offline,true,settings,state); Pump();
            earbudCard=cards.Children[0];
            check(Descendants(earbudCard).OfType<TextBlock>().Any(t=>t.Text=="已连接") && !Descendants(earbudCard).OfType<Button>().Any(),
                "reconnect "+mode+" shows success while the battery refresh is still running");

            var singleEar=Sample(true); singleEar.EarbudAddress=earbuds;
            feedback.Remove(earbuds);
            feedback.Remove(keyboard);
            panel.UpdateValues(singleEar,false,settings,state); Pump();
            check(!Descendants(cards).OfType<Button>().Any(b=>Equals(b.Content,"重新连接")),
                "reconnect "+mode+" excludes a connected single-ear pair");
            panel.UpdateValues(offline,false,new Settings { Theme=mode,HideDisconnected=true },state);
            check(cards.Children.Count==0,"reconnect "+mode+" follows the hidden disconnected setting");
        }
        finally { panel.AllowExit=true; panel.Close(); Pump(); }
    }

    private static void TestSettings(string mode)
    {
        var changes=new List<Settings>();
        var startupChanges=new List<bool>();
        var window=new SettingsWindow(new Settings { Theme=mode },next=> { changes.Add(next); return null; },false,
            enabled=> { startupChanges.Add(enabled); return null; });
        try
        {
            check(window.ShowInTaskbar && window.WindowStyle!=WindowStyle.None,"settings "+mode+" remains a normal desktop window");
            ShowForTest(window);
            var theme=Find<ComboBox>(window,"ThemeChoice");
            var disconnected=Find<ComboBox>(window,"DisconnectedChoice");
            var icons=Find<ComboBox>(window,"TrayChoice");
            var startup=Find<CheckBox>(window,"StartupToggle");
            var interval=Find<TextBox>(window,"IntervalInput");
            var error=Find<TextBlock>(window,"ErrorText");
            var more=Find<Button>(window,"IntervalMore");
            var less=Find<Button>(window,"IntervalLess");
            check(new Control[] { startup,theme,disconnected,icons,interval,less,more }.All(UsesKeyboardOnlyFocusVisual),
                "settings "+mode+" controls keep their normal border on focus and provide a keyboard-only focus cue");
            check(window.FindPart("SaveButton")==null && window.FindPart("CancelButton")==null,
                "settings "+mode+" has neither a save nor a cancel button");
            check(changes.Count==0 && startupChanges.Count==0,"settings "+mode+" opens without persisting loaded values");
            check(error.Visibility==Visibility.Collapsed && error.ActualHeight<1,"settings "+mode+" has no reserved empty error row");
            check(!Descendants(window).OfType<TextBlock>().Any(x=>x.Name=="ErrorText"),"settings "+mode+" does not attach an empty error control before an error exists");
            check(!Descendants(interval).OfType<ScrollBar>().Any(),"settings "+mode+" single-line input has no unused scrollbar controls");
            var preferences=Find<Border>(window,"PreferencesCard");
            check(preferences.ActualHeight>0 && theme.ActualWidth>200 && interval.ActualWidth>0,"settings "+mode+" uses measured content rows and aligned fields");
            SaveScales((FrameworkElement)window.Content,"settings-"+mode.ToLowerInvariant());
            TestDropdown(theme,mode);
            string nextTheme=mode=="Dark" ? "Light" : "Dark";
            theme.SelectedIndex=mode=="Dark" ? 1 : 2;
            check(changes.Count==1 && changes.Last().Theme==nextTheme && (bool)window.FindResource("IsDarkTheme")==(nextTheme=="Dark"),
                "settings "+mode+" applies the new theme at selection time");
            disconnected.SelectedIndex=1;
            check(changes.Count==2 && changes.Last().HideDisconnected && changes.Last().Theme==nextTheme,
                "settings "+mode+" applies hidden devices immediately without changing the selected theme");
            icons.SelectedIndex=1;
            check(changes.Count==3 && !changes.Last().SeparateIcons && changes.Last().HideDisconnected,
                "settings "+mode+" applies the selected tray mode immediately");

            startup.IsChecked=true; startup.IsChecked=false; startup.IsChecked=true; startup.IsChecked=true;
            check(startupChanges.SequenceEqual(new[] { true,false,true }) && changes.Count==3,
                "settings "+mode+" applies rapid startup changes in order and ignores repeated values");
            theme.RaiseEvent(new SelectionChangedEventArgs(Selector.SelectionChangedEvent,new object[0],new object[0]));
            check(changes.Count==3,"settings "+mode+" skips another save for the same preferences");

            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(changes.Skip(3).Select(next=>next.PollSeconds).SequenceEqual(new[] { 61,62 }) && window.IsVisible,
                "settings "+mode+" applies each valid step immediately and keeps the window open");
        }
        finally { if(!window.IsDisposed) window.Close(); Pump(); }
    }

    private static void TestDropdown(ComboBox combo,string mode)
    {
        int originalSelection=combo.SelectedIndex;
        combo.IsDropDownOpen=true; Pump(); combo.ApplyTemplate();
        Popup popup=(Popup)combo.Template.FindName("PART_Popup",combo);
        check(popup!=null && popup.IsOpen && popup.Child is FrameworkElement,"theme "+mode+" choice uses the real WPF popup");
        var fieldBorder=(Border)combo.Template.FindName("FieldBorder",combo);
        check(Equals(fieldBorder.BorderBrush,combo.BorderBrush),"theme "+mode+" keeps the default field border while its dropdown is open");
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

    private static bool UsesKeyboardOnlyFocusVisual(Control control)
    {
        control.ApplyTemplate();
        return control.Focusable && control.FocusVisualStyle!=null
            && !control.Template.Triggers.OfType<Trigger>().Any(trigger=>
                (trigger.Property==UIElement.IsKeyboardFocusedProperty || trigger.Property==UIElement.IsKeyboardFocusWithinProperty)
                && trigger.Setters.OfType<Setter>().Any(setter=>setter.Property==Border.BorderBrushProperty));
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
        int attempts=0, startupAttempts=0;
        var applied=new List<Settings>();
        var window=new SettingsWindow(new Settings { Theme="Dark" },next=>
        {
            attempts++;
            if(next.Theme=="Light" || next.PollSeconds==61) return "测试应用失败";
            applied.Add(next);
            return null;
        },false,enabled=> { startupAttempts++; return "无法更新登录后启动"; });
        try
        {
            ShowForTest(window);
            var error=Find<TextBlock>(window,"ErrorText");
            var interval=Find<TextBox>(window,"IntervalInput");
            var theme=Find<ComboBox>(window,"ThemeChoice");
            var startup=Find<CheckBox>(window,"StartupToggle");
            double before=((FrameworkElement)window.Content).ActualHeight;
            interval.Text=""; EnterInterval(interval); Pump();
            check(attempts==0 && error.Visibility==Visibility.Visible && !String.IsNullOrWhiteSpace(error.Text),"invalid refresh input blocks persistence and exposes one meaningful error");
            check(((FrameworkElement)window.Content).ActualHeight>before,"error message participates in natural layout instead of covering other controls");
            interval.Text="3601"; EnterInterval(interval);
            check(attempts==0,"refresh value above the supported limit cannot be applied");
            Find<ComboBox>(window,"DisconnectedChoice").SelectedIndex=1;
            check(applied.Count==1 && applied.Last().HideDisconnected && applied.Last().PollSeconds==60,
                "invalid interval text does not block changes to another preference");

            theme.SelectedIndex=1; Pump();
            check(attempts==2 && theme.SelectedIndex==2 && (bool)window.FindResource("IsDarkTheme") && window.IsVisible
                && error.Text=="测试应用失败","a write error restores the previously applied theme without a second write");
            startup.IsChecked=true;
            check(startupAttempts==1 && startup.IsChecked==false && error.Text=="无法更新登录后启动",
                "failed startup changes restore the switch without triggering it again");
            interval.Text="61"; EnterInterval(interval); Pump();
            check(attempts==3 && interval.Text=="60" && error.Text=="测试应用失败",
                "failed numeric changes restore the previous valid value");
            Save((FrameworkElement)window.Content,"settings-save-error.png",1);

            interval.Text="3"; interval.Text="36"; interval.Text="360"; interval.Text="3600";
            check(attempts==3,"typing queues one interval update without applying partial values");
            var frame=new DispatcherFrame();
            var wait=new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval=TimeSpan.FromMilliseconds(500) };
            wait.Tick+=(s,e)=> { wait.Stop(); frame.Continue=false; };
            wait.Start(); Dispatcher.PushFrame(frame);
            check(attempts==4 && applied.Last().PollSeconds==3600 && error.Visibility==Visibility.Collapsed,
                "only the final interval is applied automatically after typing pauses");
            var more=Find<Button>(window,"IntervalMore");
            for(int i=0;i<4;i++) more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(attempts==4 && interval.Text=="3600","rapid clicks at the interval limit are no-ops");
            interval.Text="120";
            window.Close(); Pump();
            check(attempts==5 && applied.Last().PollSeconds==120 && window.IsDisposed,
                "closing the settings window flushes a valid pending interval");
        }
        finally { if(!window.IsDisposed) window.Close(); Pump(); }
    }

    private static void EnterInterval(TextBox interval)
    {
        interval.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(interval),Environment.TickCount,Key.Enter)
            { RoutedEvent=Keyboard.PreviewKeyDownEvent });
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
