// SPDX-License-Identifier: MIT
using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace BPbar.WinUI;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args) => DesktopEntry.Run(args, (background, settings) =>
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        App app = null;
        try
        {
            Application.Start(_ =>
            {
                var dispatcher = DispatcherQueue.GetForCurrentThread();
                SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(dispatcher));
                app = new App(background, settings);
            });
        }
        finally { app?.Dispose(); }
        if (app?.StartupError is Exception error) ExceptionDispatchInfo.Capture(error).Throw();
    });
}

public partial class App : Application, IDisposable
{
    private readonly bool background, settings;
    private TrayApplication tray;
    internal Exception StartupError { get; private set; }

    public App(bool background, bool settings)
    {
        this.background = background;
        this.settings = settings;
        InitializeComponent();
        FocusVisualKind = FocusVisualKind.DottedLine;
        UnhandledException += (_, e) => Files.Log(e.Exception.ToString());
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try { tray = new TrayApplication(background, settings); }
        catch (Exception error)
        {
            StartupError = error;
            Exit();
        }
    }

    public void Dispose() => tray?.Dispose();
}
