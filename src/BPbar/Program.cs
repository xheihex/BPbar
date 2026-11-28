// SPDX-License-Identifier: MIT
using System;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("BPbar")]
[assembly: System.Reflection.AssemblyProduct("BPbar")]
[assembly: System.Reflection.AssemblyVersion("1.3.0.0")]

namespace BPbar
{
    internal static class Program
    {
        [STAThread] public static int Main(string[] args)
        {
            return DesktopEntry.Run(args, (background, openSettings) =>
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
                var ui = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                TrayApp tray = null;
                ui.Startup += (s, e) => tray = new TrayApp(background, openSettings);
                try { ui.Run(); }
                finally { if (tray != null) tray.Dispose(); }
            });
        }
    }
}
