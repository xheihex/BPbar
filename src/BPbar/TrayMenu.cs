// SPDX-License-Identifier: MIT
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;

namespace BPbar
{
    internal static class TrayMenu
    {
        [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(System.IntPtr hwnd);
        public static ContextMenu Create()
        {
            var menu=new ContextMenu { MinWidth=284,HorizontalContentAlignment=HorizontalAlignment.Stretch };
            UiTheme.Apply(menu,Palette.For("System"));
            return menu;
        }
        public static void Apply(ContextMenu menu,Palette palette) { UiTheme.Apply(menu,palette); }

        public static MenuItem AddCommand(ContextMenu menu,string title,System.Action action)
        {
            var item=new MenuItem { Header=title };
            item.Click+=(s,e)=>
            {
                menu.IsOpen=false;
                // A menu restores its previous focus while it closes. Open a new
                // surface only after that restoration, so it cannot immediately lose focus.
                menu.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,action);
            };
            menu.Items.Add(item); return item;
        }

        public static void OpenAtCursor(ContextMenu menu)
        {
            // The menu owns its real popup HWND. Activate that surface instead of
            // manufacturing a visible owner window just to receive tray focus.
            menu.PlacementTarget=null;
            menu.Placement=PlacementMode.MousePoint;
            menu.HorizontalOffset=-12; menu.VerticalOffset=-12;
            menu.IsOpen=true;
            menu.Dispatcher.BeginInvoke(DispatcherPriority.Input,new System.Action(()=>
            {
                if(!menu.IsOpen) return;
                var source=PresentationSource.FromVisual(menu) as HwndSource;
                if(source!=null && source.Handle!=System.IntPtr.Zero) SetForegroundWindow(source.Handle);
                Keyboard.Focus(menu);
            }));
        }
    }
}
