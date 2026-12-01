// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BPbar;

internal static class CoreTests
{
    private static int assertions;
    private static void Check(bool condition,string name)
    { if (!condition) throw new Exception("FAIL: "+name); assertions++; Console.WriteLine("PASS: "+name); }

    private static Snapshot Sample(int? left,int? right,int? box,int? keyboard,bool earbudConnected,bool keyboardConnected)
    {
        return new Snapshot { CheckedUtc=DateTime.UtcNow,Values=new[] {
            new DeviceValue { Name="左耳",Percent=left,Connected=earbudConnected,Status="测试数据" },
            new DeviceValue { Name="右耳",Percent=right,Connected=earbudConnected,Status="测试数据" },
            new DeviceValue { Name="充电盒",Percent=box,Connected=earbudConnected,Status="测试数据" },
            new DeviceValue { Name="K380 键盘",Percent=keyboard,Connected=keyboardConnected,Status="测试数据" }
        }};
    }

    private static void CheckConnectionRead()
    {
        int count=0;
        var delays=new System.Collections.Generic.List<int>();
        Func<int,CancellationToken,Task> delay=(ms,token)=> { delays.Add(ms); return Task.FromResult(0); };
        var value=ConnectionBatteryRead.Run(()=>++count==2 ? "81%" : null,v=>v!=null,()=>true,CancellationToken.None,delay).GetAwaiter().GetResult();
        Check(value=="81%" && count==2 && delays.SequenceEqual(new[] { 2000 }),"connection read retries missing data and stops as soon as a value arrives");

        count=0; delays.Clear();
        value=ConnectionBatteryRead.Run<string>(()=> { count++; return null; },v=>v!=null,()=>true,CancellationToken.None,delay).GetAwaiter().GetResult();
        Check(value==null && count==3 && delays.SequenceEqual(new[] { 2000,4000 }),"connection read caps a silent device at three attempts");

        count=0; delays.Clear();
        value=ConnectionBatteryRead.Run(()=> { count++; return "unsupported"; },v=>v=="unsupported",()=>true,CancellationToken.None,delay).GetAwaiter().GetResult();
        Check(value=="unsupported" && count==1 && delays.Count==0,"explicit battery unavailability ends the connection read immediately");

        count=0;
        bool linked=true;
        value=ConnectionBatteryRead.Run<string>(()=> { count++; return null; },v=>v!=null,()=>linked,CancellationToken.None,
            (ms,token)=> { linked=false; return Task.FromResult(0); }).GetAwaiter().GetResult();
        Check(value==null && count==1,"a lost computer link before the next attempt stops the connection read");

        using(var cancellation=new CancellationTokenSource())
        {
            value=ConnectionBatteryRead.Run(()=> { cancellation.Cancel(); return "81%"; },v=>v!=null,()=>true,cancellation.Token,delay).GetAwaiter().GetResult();
            Check(value==null,"cancelling a connection read discards an in-flight result from that connection");
        }
    }

    private static void CheckPreferences()
    {
        var current = new Settings
        {
            EarbudAddress = "AABBCCDDEEFF",
            KeyboardAddress = "001122334455",
            RemovedDeviceAddresses = new[] { "001122334455" }
        };
        Settings saved = null;
        using (var monitor = new BatteryMonitor(current, next => saved = next, snapshot => { }))
        {
            Check(monitor.ApplySettings(current.Copy()) == null && saved == null,
                "unchanged preferences do not call the host storage");

            var next = new Settings { PollSeconds = 120, Theme = "Dark" };
            Check(monitor.ApplySettings(next) == null && saved == next && monitor.Settings == next
                && next.EarbudAddress == current.EarbudAddress && next.KeyboardAddress == current.KeyboardAddress
                && next.RemovedDeviceAddresses.SequenceEqual(current.RemovedDeviceAddresses),
                "committed preferences retain the selected devices and removal cache");
        }

        using (var monitor = new BatteryMonitor(current, next => { throw new IOException("test write error"); }, snapshot => { }))
        {
            string error = monitor.ApplySettings(new Settings { PollSeconds = 120 });
            Check(error != null && error.Contains("test write error") && monitor.Settings == current && current.PollSeconds == 60,
                "a settings write failure leaves the monitor on its previous preferences");
        }
    }

    private static void CheckReconnectFeedback()
    {
        const string earbuds = "001122334455", keyboard = "112233445566";
        var feedback = new ReconnectFeedback();
        feedback.SetPanelVisible(true);
        feedback.SetStatus(earbuds, ReconnectStatus.Failed);
        Check(feedback.GetDisplayStatus(earbuds) == ReconnectStatus.Failed,
            "a failure appears immediately when the panel is open");
        feedback.SetPanelVisible(true);
        Check(feedback.GetDisplayStatus(earbuds) == ReconnectStatus.Failed,
            "another render or activation in the same opening keeps the failure visible");

        feedback.SetPanelVisible(false);
        feedback.SetStatus(keyboard, ReconnectStatus.Failed);
        Check(feedback.GetDisplayStatus(keyboard) == ReconnectStatus.Idle && feedback.GetStatus(keyboard) == ReconnectStatus.Failed,
            "the result stays pending when the failure arrives while the panel is hidden");
        Check(feedback.GetDisplayStatus(keyboard, true) == ReconnectStatus.Failed &&
              feedback.GetDisplayStatus(earbuds, true) == ReconnectStatus.Idle &&
              feedback.GetDisplayStatus(keyboard) == ReconnectStatus.Idle,
            "preparing an opening reads the pending failure without making it visible or reviving an old one");
        feedback.SetPanelVisible(true);
        Check(feedback.GetDisplayStatus(earbuds) == ReconnectStatus.Idle && feedback.GetDisplayStatus(keyboard) == ReconnectStatus.Failed,
            "the next opening shows only the failure that arrived while hidden");
        feedback.SetPanelVisible(false);
        feedback.SetPanelVisible(true);
        Check(feedback.GetDisplayStatus(earbuds) == ReconnectStatus.Idle && feedback.GetDisplayStatus(keyboard) == ReconnectStatus.Idle,
            "reopening after the failure was shown restores the ordinary disconnected status");

        feedback.SetStatus(earbuds, ReconnectStatus.Failed);
        Check(feedback.GetDisplayStatus(earbuds) == ReconnectStatus.Failed,
            "a new failure can show again after the previous attempt was already shown");
        feedback.SetStatus(earbuds, ReconnectStatus.Connecting);
        Check(feedback.GetDisplayStatus(earbuds) == ReconnectStatus.Connecting,
            "retry replaces the failure with progress in the current opening");
        feedback.SetPanelVisible(false);
        feedback.SetStatus(earbuds, ReconnectStatus.Failed);
        feedback.SetStatus(earbuds, ReconnectStatus.Connected);
        feedback.SetStatus(keyboard, ReconnectStatus.Failed);
        feedback.Remove(keyboard);
        feedback.SetPanelVisible(true);
        Check(feedback.GetDisplayStatus(earbuds) == ReconnectStatus.Connected,
            "a successful connection replaces a pending failure before the next opening");
        Check(feedback.GetDisplayStatus(keyboard) == ReconnectStatus.Idle,
            "removing a device clears its pending failure");
    }

    public static int Main()
    {
        try
        {
            CheckConnectionRead();
            var snapshot=Sample(85,60,5,90,true,true);
            var groups=DisplayModel.Groups(snapshot);
            Check(groups.Length==2 && groups[0].Values.Length==3,"TWS parts share one device group");
            Check(groups[0].TrayPercent==60 && DisplayModel.OverallPercent(snapshot)==60,"charging case excluded from both tray modes");
            snapshot.Values[0].Percent=null;
            Check(DisplayModel.Groups(snapshot)[0].TrayPercent==60,"one available earbud still contributes");
            snapshot.Values[1].Percent=null;
            Check(DisplayModel.Groups(snapshot)[0].TrayPercent==null && DisplayModel.OverallPercent(snapshot)==90,"case alone cannot manufacture an earbud tray percentage");
            snapshot=Sample(5,10,1,90,false,true);
            Check(DisplayModel.OverallPercent(snapshot)==90,"disconnected stale values excluded from minimum");
            var settings=new Settings { HideDisconnected=true };
            Check(DisplayModel.VisibleGroups(snapshot,settings).Length==1,"hidden disconnected device removes the whole TWS group");
            settings.HideDisconnected=false;
            Check(DisplayModel.VisibleGroups(snapshot,settings).Length==2,"gray mode retains disconnected device");
            settings.HideDisconnected=true;
            Check(DisplayModel.VisibleGroups(null,settings).Length==2,"first reading keeps pending devices visible");
            Check(DisplayModel.OverallPercent(Sample(null,null,null,null,false,false))==null,"all offline gives unknown instead of zero");
            Check(DisplayModel.Minimum(new int?[] { null,-1,101 })==null,"invalid and unavailable values ignored");
            var rightOnly=Reader.Compose(new Settings(),new CatalogDevice[0],new HuaweiBatteryResult { Connected=true,LeftAvailable=false,RightAvailable=true,Right=81,Case=100,ObservedUtc=DateTime.UtcNow },null);
            Check(!rightOnly.Values[0].Connected && rightOnly.Values[1].Connected && rightOnly.Values[0].Percent==null,"reader projects each ear independently from the shared Bluetooth link");
            Check(DisplayModel.OverallPercent(rightOnly)==81 && DisplayModel.Groups(rightOnly)[0].ConnectionText=="已连接","a right-only connection keeps the group online without counting the disconnected ear");
            var leftOnly=Reader.Compose(new Settings(),new CatalogDevice[0],new HuaweiBatteryResult { Connected=true,LeftAvailable=true,RightAvailable=false,Left=75,Case=100 },null);
            Check(DisplayModel.OverallPercent(leftOnly)==75 && !leftOnly.Values[1].Connected,"left-only minimum ignores disconnected right ear");
            rightOnly.Values[0].Percent=1;
            Check(DisplayModel.OverallPercent(rightOnly)==81,"stale low value on a disconnected ear cannot lower either tray mode");
            var onlyCase=Reader.Compose(new Settings(),new CatalogDevice[0],new HuaweiBatteryResult { Connected=true,LeftAvailable=false,RightAvailable=false,Case=100 },null);
            Check(!DisplayModel.Groups(onlyCase)[0].Connected && DisplayModel.VisibleGroups(onlyCase,new Settings { HideDisconnected=true }).Length==0,"case observation cannot keep an offline pair visible in hide mode");
            var unknown=Reader.Compose(new Settings(),new CatalogDevice[0],new HuaweiBatteryResult { Connected=true,Aggregate=60 },null);
            Check(!unknown.Values[0].ConnectionKnown && DisplayModel.Groups(unknown)[0].ConnectionText=="已连接" && DisplayModel.OverallPercent(unknown)==null,"the computer link remains connected even when individual readings are unknown");
            CheckPreferences();
            CheckReconnectFeedback();
            Console.WriteLine("All " + assertions + " core assertions passed.");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
    }
}
