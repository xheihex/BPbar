// SPDX-License-Identifier: MIT
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace BPbar
{
    internal static class UiView
    {
        public static FrameworkElement Load(string name)
        {
            using(Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("BPbar.Views."+name+".xaml"))
            {
                if(stream==null) throw new FileNotFoundException("Missing embedded view: "+name);
                return (FrameworkElement)XamlReader.Load(stream);
            }
        }
        public static Brush Brush(System.Drawing.Color color) { return new SolidColorBrush(Color.FromArgb(color.A,color.R,color.G,color.B)); }
    }

    internal static class NativeUi
    {
        internal const int WindowPosChanging=0x0046;
        private const uint NoSize=0x0001, NoMove=0x0002, NoZOrder=0x0004, NoActivate=0x0010, HideWindow=0x0080;
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out NativeRect rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int width,int height,uint flags);
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left,Top,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct WindowPosition
        {
            public IntPtr Window,InsertAfter;
            public int Left,Top,Width,Height;
            public uint Flags;
        }
        public static void PositionAtTray(Window window,System.Windows.Forms.Screen screen)
        {
            IntPtr handle=new WindowInteropHelper(window).Handle; NativeRect rect;
            if(handle==IntPtr.Zero || !GetWindowRect(handle,out rect)) return;
            var origin=TrayOrigin(screen,rect.Right-rect.Left,rect.Bottom-rect.Top);
            if(rect.Left!=origin.X || rect.Top!=origin.Y)
                SetWindowPos(handle,IntPtr.Zero,origin.X,origin.Y,0,0,NoSize|NoZOrder|NoActivate);
        }
        public static void AnchorResize(IntPtr change,System.Windows.Forms.Screen screen)
        {
            if(change==IntPtr.Zero) return;
            var position=(WindowPosition)Marshal.PtrToStructure(change,typeof(WindowPosition));
            if((position.Flags&(NoSize|HideWindow))!=0 || position.Width<=0 || position.Height<=0) return;

            // WPF normally keeps the top-left fixed when sizing to content. Move and resize together.
            var origin=TrayOrigin(screen,position.Width,position.Height);
            position.Left=origin.X; position.Top=origin.Y;
            position.Flags&=~NoMove;
            Marshal.StructureToPtr(position,change,false);
        }
        private static System.Drawing.Point TrayOrigin(System.Windows.Forms.Screen screen,int width,int height)
        {
            var work=screen.WorkingArea;
            int x=work.Left>screen.Bounds.Left ? work.Left+12 : work.Right-width-12;
            int y=work.Top>screen.Bounds.Top ? work.Top+12 : work.Bottom-height-12;
            x=Math.Max(work.Left,Math.Min(x,work.Right-width)); y=Math.Max(work.Top,Math.Min(y,work.Bottom-height));
            return new System.Drawing.Point(x,y);
        }
    }

    internal sealed class BatteryPopup : Window
    {
        public FrameworkElement View { get; private set; }
        public FrameworkElement FindPart(string name) { return View.FindName(name) as FrameworkElement; }
        public bool IsDisposed { get; private set; }
        public bool AllowExit;
        private System.Windows.Forms.Screen screen;
        private readonly StackPanel list;
        private readonly TextBlock updated,empty;
        private readonly Button refresh;
        private readonly Action<DeviceGroup> removeDevice,reconnectDevice;
        private bool hideAfterMenu;
        private static readonly DependencyPropertyDescriptor MenuOpenState=DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.ContextMenu.IsOpenProperty,typeof(System.Windows.Controls.ContextMenu));

        public BatteryPopup(Action onRefresh,Action onSettings,Action<DeviceGroup> onRemove=null,Action<DeviceGroup> onReconnect=null)
        {
            removeDevice=onRemove;
            reconnectDevice=onReconnect;
            Title="BPbar"; SizeToContent=SizeToContent.WidthAndHeight;
            WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize; ShowInTaskbar=false; Topmost=true;
            AllowsTransparency=true; Background=Brushes.Transparent;
            HorizontalContentAlignment=HorizontalAlignment.Stretch; VerticalContentAlignment=VerticalAlignment.Stretch;
            UseLayoutRounding=true; SnapsToDevicePixels=true;
            View=UiView.Load("BatteryPanel"); Content=View;
            UiTheme.Apply(this,Palette.For("System"));
            list=(StackPanel)FindPart("DeviceList"); updated=(TextBlock)FindPart("UpdatedText"); empty=(TextBlock)FindPart("EmptyState");
            refresh=(Button)FindPart("RefreshButton");
            refresh.Click+=(s,e)=>onRefresh();
            ((Button)FindPart("SettingsButton")).Click+=(s,e)=>onSettings();
            Deactivated+=(s,e)=>HandleDeactivation();
            PreviewKeyDown+=(s,e)=>
            {
                if(e.Key!=Key.Escape) return;
                if(ContextMenu!=null && ContextMenu.IsOpen) ContextMenu.IsOpen=false; else Hide();
                e.Handled=true;
            };
            Closing+=(s,e)=> { if(!AllowExit) { e.Cancel=true; Hide(); } };
            Closed+=(s,e)=> { IsDisposed=true; if(ContextMenu!=null) MenuOpenState.RemoveValueChanged(ContextMenu,MenuOpenChanged); };

            SourceInitialized+=(s,e)=>HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(AnchorResize);
        }

        private IntPtr AnchorResize(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
        {
            if(message==NativeUi.WindowPosChanging && IsVisible && screen!=null)
                NativeUi.AnchorResize(lParam,screen);
            return IntPtr.Zero;
        }

        public void ShowAtTray()
        {
            hideAfterMenu=false;
            screen=System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
            Show(); UpdateLayout(); NativeUi.PositionAtTray(this,screen); Activate();
        }
        internal void HandleDeactivation()
        {
            if(ContextMenu!=null && ContextMenu.IsOpen) hideAfterMenu=true; else Hide();
        }
        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if(e.Property!=ContextMenuProperty) return;
            var previous=e.OldValue as ContextMenu; var next=e.NewValue as ContextMenu;
            if(previous!=null) MenuOpenState.RemoveValueChanged(previous,MenuOpenChanged);
            if(next!=null) MenuOpenState.AddValueChanged(next,MenuOpenChanged);
        }
        private void MenuOpenChanged(object sender,EventArgs e)
        {
            // IsOpen changes before the OS fade animation completes; do not wait for Closed.
            if(((ContextMenu)sender).IsOpen || !hideAfterMenu || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,(Action)(()=>
            {
                if(hideAfterMenu && !IsDisposed && IsVisible) Hide();
                hideAfterMenu=false;
            }));
        }
        public void UpdateValues(Snapshot snapshot,bool busy,Settings settings,Func<string,ReconnectStatus> reconnectStatus=null)
        {
            Palette palette=Palette.For(settings.Theme); UiTheme.Apply(this,palette);
            list.Children.Clear();
            foreach(DeviceGroup group in DisplayModel.VisibleGroups(snapshot,settings))
            {
                ReconnectStatus state=reconnectStatus==null ? ReconnectStatus.Idle : reconnectStatus(group.Address);
                list.Children.Add(CreateCard(group,palette,snapshot==null,busy,state));
            }
            empty.Visibility=list.Children.Count==0 ? Visibility.Visible : Visibility.Collapsed;
            refresh.IsEnabled=!busy; refresh.Content=busy ? "正在读取…" : "立即刷新";
            updated.Text=snapshot==null ? "等待首次读取" : snapshot.CheckedUtc.ToLocalTime().ToString("HH:mm:ss")+" 更新";
        }

        private FrameworkElement CreateCard(DeviceGroup group,Palette palette,bool pending,bool busy,ReconnectStatus reconnect)
        {
            var card=new Border { Style=(Style)FindResource("Card"),Padding=new Thickness(16),Margin=new Thickness(0,0,0,12) };
            var body=new StackPanel(); card.Child=body;
            var header=new Grid { Margin=new Thickness(0,0,0,16) };
            header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            header.Children.Add(new TextBlock { Text=group.Name,FontSize=14,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center });
            bool connecting=reconnect==ReconnectStatus.Connecting;
            bool connected=group.HasComputerLink || reconnect==ReconnectStatus.Connected;
            bool failed=!connected && reconnect==ReconnectStatus.Failed;
            string connectionText=pending ? "正在读取" : group.ConnectionText;
            if(connecting) connectionText="连接中…";
            else if(failed) connectionText="连接失败";
            else if(connected) connectionText="已连接";
            AutomationProperties.SetName(card,reconnect==ReconnectStatus.Idle ? DisplayModel.Tooltip(group) : group.Name+" · "+connectionText);
            var status=new TextBlock { Text=connectionText,FontSize=11,VerticalAlignment=VerticalAlignment.Center };
            status.SetResourceReference(TextBlock.ForegroundProperty,failed ? "DangerBrush" : "MutedBrush");
            Grid.SetColumn(status,1); header.Children.Add(status);
            if(!pending && (!connected || connecting) && group.Address.Length!=0)
            {
                if(reconnectDevice!=null)
                    AddCardAction(header,"重新连接","重新连接 "+group.Name,!connecting,()=>reconnectDevice(group));
                if(removeDevice!=null)
                    AddCardAction(header,"删除","删除 "+group.Name+" 的缓存",!busy && !connecting,()=>removeDevice(group));
            }
            body.Children.Add(header);
            if(group.Letter=="F")
            {
                var columns=new Grid();
                for(int i=0;i<3;i++)
                {
                    columns.ColumnDefinitions.Add(new ColumnDefinition());
                    var cell=BatteryCell(group.Values[i],palette,pending); cell.Margin=new Thickness(0,0,i<2 ? 16 : 0,0);
                    Grid.SetColumn(cell,i); columns.Children.Add(cell);
                }
                body.Children.Add(columns);
            }
            else
            {
                var value=group.Values[0];
                var row=new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(110) }); row.ColumnDefinitions.Add(new ColumnDefinition());
                row.Children.Add(BatteryReading(value,palette,pending));
                FrameworkElement bar=BatteryBar(value,palette); bar.VerticalAlignment=VerticalAlignment.Center; Grid.SetColumn(bar,1); row.Children.Add(bar); body.Children.Add(row);
            }
            return card;
        }
        private static void AddCardAction(Grid header,string label,string name,bool enabled,Action action)
        {
            var button=new Button { Content=label,MinHeight=28,Padding=new Thickness(8,0,8,0),Margin=new Thickness(8,0,0,0),IsEnabled=enabled };
            AutomationProperties.SetName(button,name);
            button.Click+=(s,e)=>action();
            Grid.SetColumn(button,header.ColumnDefinitions.Count);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            header.Children.Add(button);
        }
        private static FrameworkElement BatteryCell(DeviceValue value,Palette palette,bool pending)
        {
            var cell=new StackPanel();
            cell.Children.Add(new TextBlock { Text=value.Name,FontSize=11,Foreground=UiView.Brush(palette.Muted),Margin=new Thickness(0,0,0,6) });
            cell.Children.Add(BatteryReading(value,palette,pending));
            cell.Children.Add(BatteryBar(value,palette));
            return cell;
        }
        private static FrameworkElement BatteryReading(DeviceValue value,Palette palette,bool pending)
        {
            bool live=DisplayModel.HasLiveBattery(value);
            bool showNumber=live || pending;
            var label=new TextBlock {
                Text=pending ? "—" : DisplayModel.BatteryText(value),FontSize=showNumber ? 28 : 13,
                FontWeight=showNumber ? FontWeights.Bold : FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,
                Foreground=UiView.Brush(live ? palette.Text : palette.Muted)
            };
            if(showNumber) label.SetResourceReference(TextBlock.FontFamilyProperty,"BatteryNumberFont");
            return new Border { Height=38,Child=label };
        }
        private static FrameworkElement BatteryBar(DeviceValue value,Palette palette)
        {
            var track=new Border { Height=4,CornerRadius=new CornerRadius(2),Background=UiView.Brush(palette.Track),ClipToBounds=true,Margin=new Thickness(0,6,0,0) };
            var fill=new Border { Height=4,CornerRadius=new CornerRadius(2),HorizontalAlignment=HorizontalAlignment.Left,Background=UiView.Brush(palette.Level(value.Percent,value.Connected)) };
            track.Child=fill; double fraction=value.Connected && value.ConnectionKnown && value.Percent.HasValue ? Math.Max(0,Math.Min(100,value.Percent.Value))/100.0 : 0;
            track.SizeChanged+=(s,e)=>fill.Width=track.ActualWidth*fraction;
            return track;
        }
    }

    internal sealed class SettingsWindow : Window
    {
        public FrameworkElement View { get; private set; }
        public FrameworkElement FindPart(string name) { return name=="ErrorText" ? error : View.FindName(name) as FrameworkElement; }
        public bool IsDisposed { get; private set; }
        private static readonly string[] Themes={ "System","Light","Dark" };
        private Settings current;
        private readonly Func<Settings,string> applySettings;
        private readonly Func<bool,string> applyStartup;
        private readonly ComboBox theme,disconnected,icons;
        private readonly CheckBox startup;
        private readonly TextBox interval;
        private readonly TextBlock error;
        private readonly DispatcherTimer intervalEdit;
        private bool startupEnabled,applying,invalidInterval;
        private string applyError;

        public SettingsWindow(Settings settings,Func<Settings,string> onApply,bool startupEnabled,Func<bool,string> onStartup)
        {
            current=settings; applySettings=onApply; applyStartup=onStartup; this.startupEnabled=startupEnabled;
            Title="BPbar · 设置"; Width=520; SizeToContent=SizeToContent.Height; ResizeMode=ResizeMode.NoResize;
            WindowStartupLocation=WindowStartupLocation.CenterScreen; ShowInTaskbar=true; UseLayoutRounding=true; SnapsToDevicePixels=true;
            View=UiView.Load("Settings"); Content=View; ApplyTheme();
            theme=(ComboBox)FindPart("ThemeChoice"); disconnected=(ComboBox)FindPart("DisconnectedChoice"); icons=(ComboBox)FindPart("TrayChoice");
            startup=(CheckBox)FindPart("StartupToggle"); interval=(TextBox)FindPart("IntervalInput");
            error=new TextBlock { Name="ErrorText",Visibility=Visibility.Collapsed,Margin=new Thickness(0,12,0,0),TextWrapping=TextWrapping.Wrap };
            error.SetResourceReference(TextBlock.ForegroundProperty,"DangerBrush");
            SetChoices();
            startup.IsChecked=startupEnabled; interval.Text=current.PollSeconds.ToString();

            theme.SelectionChanged+=(s,e)=>ApplyChoices();
            disconnected.SelectionChanged+=(s,e)=>ApplyChoices();
            icons.SelectionChanged+=(s,e)=>ApplyChoices();
            startup.Checked+=(s,e)=>ApplyStartupChoice();
            startup.Unchecked+=(s,e)=>ApplyStartupChoice();
            ((Button)FindPart("IntervalMore")).Click+=(s,e)=>Step(1);
            ((Button)FindPart("IntervalLess")).Click+=(s,e)=>Step(-1);
            intervalEdit=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(250) };
            intervalEdit.Tick+=(s,e)=>ApplyInterval();
            interval.TextChanged+=(s,e)=>
            {
                if(applying) return;
                intervalEdit.Stop();
                intervalEdit.Start();
            };
            interval.LostKeyboardFocus+=(s,e)=>FlushIntervalEdit();
            interval.PreviewTextInput+=(s,e)=>e.Handled=e.Text.Any(c=>!Char.IsDigit(c));
            interval.PreviewKeyDown+=(s,e)=>
            {
                if(e.Key==Key.Up || e.Key==Key.Down) Step(e.Key==Key.Up ? 1 : -1);
                else if(e.Key==Key.Enter) FlushIntervalEdit();
                else return;
                e.Handled=true;
            };
            PreviewKeyDown+=(s,e)=>
            {
                if(e.Key==Key.Escape && !theme.IsDropDownOpen && !disconnected.IsDropDownOpen && !icons.IsDropDownOpen) { Close(); e.Handled=true; }
            };
            Closing+=(s,e)=>FlushIntervalEdit();
            Closed+=(s,e)=> { intervalEdit.Stop(); IsDisposed=true; };
        }
        public void ApplyTheme() { UiTheme.Apply(this,Palette.For(current.Theme)); }

        private void SetChoices()
        {
            theme.SelectedIndex=Math.Max(0,Array.IndexOf(Themes,current.Theme));
            disconnected.SelectedIndex=current.HideDisconnected ? 1 : 0;
            icons.SelectedIndex=current.SeparateIcons ? 0 : 1;
        }
        private void ApplyChoices()
        {
            if(applying || theme.SelectedIndex<0 || disconnected.SelectedIndex<0 || icons.SelectedIndex<0) return;
            var next=current.Copy();
            next.Theme=Themes[theme.SelectedIndex];
            next.HideDisconnected=disconnected.SelectedIndex==1;
            next.SeparateIcons=icons.SelectedIndex==0;
            ApplyPreferences(next);
        }
        private void ApplyStartupChoice()
        {
            bool enabled=startup.IsChecked==true;
            if(applying || startupEnabled==enabled) return;
            applying=true;
            try
            {
                applyError=applyStartup(enabled);
                if(applyError==null) startupEnabled=enabled;
                else startup.IsChecked=startupEnabled;
            }
            finally { applying=false; UpdateError(); }
        }
        private void ApplyPreferences(Settings next)
        {
            if(applying || current.HasSamePreferences(next)) return;
            applying=true;
            try
            {
                applyError=applySettings(next);
                if(applyError==null)
                {
                    bool themeChanged=next.Theme!=current.Theme;
                    current=next;
                    if(themeChanged) ApplyTheme();
                }
                else
                {
                    SetChoices();
                    if(next.PollSeconds!=current.PollSeconds) interval.Text=current.PollSeconds.ToString();
                }
            }
            finally { applying=false; UpdateError(); }
        }
        private bool TryReadInterval(out int seconds)
        {
            return Int32.TryParse(interval.Text,out seconds)
                && seconds>=Settings.MinPollSeconds && seconds<=Settings.MaxPollSeconds;
        }
        private void FlushIntervalEdit()
        {
            if(intervalEdit.IsEnabled) ApplyInterval();
        }
        private void ApplyInterval()
        {
            intervalEdit.Stop();
            if(applying) return;
            int seconds;
            invalidInterval=!TryReadInterval(out seconds);
            if(invalidInterval || seconds==current.PollSeconds) { UpdateError(); return; }

            var next=current.Copy();
            next.PollSeconds=seconds;
            ApplyPreferences(next);
        }
        private void Step(int direction)
        {
            if(applying) return;
            int value;
            if(!TryReadInterval(out value)) value=current.PollSeconds;
            interval.Text=Math.Max(Settings.MinPollSeconds,Math.Min(Settings.MaxPollSeconds,value+direction)).ToString();
            ApplyInterval();
        }
        private void UpdateError()
        {
            string message=applyError ?? (invalidInterval ? "请输入 15–3600 之间的刷新秒数" : null);
            var host=(StackPanel)FindPart("ErrorHost");
            if(message!=null && host.Children.Count==0) host.Children.Add(error);
            error.Text=message;
            host.Visibility=error.Visibility=message==null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
