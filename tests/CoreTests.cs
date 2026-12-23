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

    private static Snapshot EarbudSample(HuaweiBatteryResult sample)
    {
        var group = Reader.EarbudGroup(new KnownDevice { Address = "001122334455", Name = "测试耳机", Earbuds = true },
            sample, _ => throw new InvalidOperationException("Unexpected Windows fallback"));
        return new Snapshot { Devices = new[] { group }, Values = group.Values };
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
            PollSeconds = 60,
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

    private static void CheckDeviceHistory()
    {
        string directory = Path.Combine(Files.AppDir, "history-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(directory, "settings.json");
        try
        {
            Parallel.For(0, 6, _ => JsonFiles.ReadSettings(path));
            var initial = JsonFiles.ReadSettings(path);
            Check(File.ReadAllText(path) == "{}" && !initial.SeparateIcons && !initial.HideDisconnected &&
                initial.PollSeconds == 120 && initial.Theme == "System" && initial.Devices.Length == 0,
                "concurrent first launches create one empty JSON object with the required defaults");
            var legacy = JsonFiles.ParseSettings("{\"EarbudAddress\":\"001122334455\",\"Theme\":\"Dark\",\"PollSeconds\":48,\"SeparateIcons\":true}");
            Check(initial.PanelHotkey == "F9" && legacy.PanelHotkey == "F9",
                "fresh and legacy configurations default to bare F9");
            Check(legacy.SeparateIcons && legacy.PollSeconds == 48 && legacy.Theme == "Dark" && legacy.Devices.Length == 0,
                "legacy preferences load without admitting an address that has never supplied a reading");

            string migratedPath = Path.Combine(directory, "user.json");
            string legacyPath = Path.Combine(directory, "portable.json");
            File.WriteAllText(legacyPath, "{\"Theme\":\"Light\",\"PollSeconds\":54}");
            Check(JsonFiles.ReadSettings(migratedPath, legacyPath).PollSeconds == 54 &&
                File.ReadAllText(migratedPath) == File.ReadAllText(legacyPath),
                "first launch copies a valid adjacent portable configuration and preserves its original");
            File.WriteAllText(legacyPath, "{\"PollSeconds\":61}");
            Check(JsonFiles.ReadSettings(migratedPath, legacyPath).PollSeconds == 54,
                "an existing user configuration takes precedence over later changes beside the executable");
            File.WriteAllText(migratedPath, "{truncated");
            Parallel.For(0, 4, _ => JsonFiles.ReadSettings(migratedPath, legacyPath));
            var backup = Directory.GetFiles(directory, "user.json.corrupt-*.bak").Single();
            Check(File.ReadAllText(backup) == "{truncated" && File.ReadAllText(migratedPath) == "{}" &&
                File.ReadAllText(legacyPath).Contains("61"),
                "malformed user settings are backed up once during concurrent recovery and reset to defaults");
            File.Delete(backup);
            File.Delete(migratedPath);
            File.Delete(legacyPath);

            const string first = "001122334455", second = "AABBCCDDEEFF";
            bool online = true, rejectWrite = false;
            bool? linkOnDelete = false;
            int? percent = null;
            int writes = 0;
            var catalog = new CatalogDevice { Name = "Office Mouse", Address = first };
            var secondDevice = new KnownDevice { Name = "第二台鼠标", Address = second };
            using var done = new AutoResetEvent(false);
            using var monitor = new BatteryMonitor(initial, prefs =>
            {
                writes++;
                if (rejectWrite) throw new IOException("disk full");
                JsonFiles.SaveSettings(path, prefs);
            }, _ => { }, () => { catalog.Connected = online; return new[] { catalog }; },
                (poll, _, retries) =>
                {
                    var sample = new DeviceGroup { Name = catalog.Name, Letter = "K", Address = first, ComputerConnected = online,
                        Values = new[] { new DeviceValue { Name = "电量", Percent = percent, Connected = online } } };
                    var extra = Reader.Unavailable(secondDevice, true, "读取成功");
                    extra.Values[0] = new DeviceValue { Name = "电量", Percent = 87, Connected = true };
                    return Task.FromResult(Reader.CommitRead(poll, new[] { sample, extra }));
                }, _ => linkOnDelete);
            monitor.RefreshCompleted += _ => done.Set();
            void Refresh()
            {
                monitor.Refresh();
                if (!done.WaitOne(5000)) throw new Exception("Timed out waiting for the sample");
            }

            Refresh();
            Check(monitor.Settings.Devices.Length == 1 && monitor.Settings.Devices[0].Address == second,
                "an online generic device without a battery reading does not enter history");
            percent = 0;
            rejectWrite = true;
            Refresh();
            Check(JsonFiles.ReadSettings(path).Devices.Length == 1 && monitor.Settings.Devices.Length == 2,
                "a failed automatic history write keeps the new reading in memory");
            rejectWrite = false;
            Refresh();
            int writesAfterAdmission = writes;
            Refresh();
            Check(JsonFiles.ReadSettings(path).Devices.Length == 2 && writesAfterAdmission == writes &&
                monitor.Snapshot.Devices.Single(g => g.Address == first).TrayPercent == 0,
                "0% admits a device, pending persistence retries once, unchanged reads leave the configuration alone");
            var updated = new Settings { Theme = "Dark", PollSeconds = 230 };
            Check(monitor.ApplySettings(updated) == null && JsonFiles.ReadSettings(path).Devices.Length == 2,
                "applying preferences from a stale editor retains both new devices");
            var shortcut = updated.Copy();
            shortcut.PanelHotkey = "Ctrl+Alt+B";
            Check(monitor.ApplySettings(shortcut) == null && JsonFiles.ReadSettings(path).PanelHotkey == "Ctrl+Alt+B",
                "a shortcut-only change survives JSON reload");
            var disabled = shortcut.Copy();
            disabled.PanelHotkey = "";
            Check(monitor.ApplySettings(disabled) == null && JsonFiles.ReadSettings(path).PanelHotkey == "",
                "an explicitly cleared shortcut stays disabled on restart");
            var diagnostic = JsonFiles.ReadSettings(path);
            Reader.CommitRead(diagnostic, Array.Empty<DeviceGroup>());
            online = false;
            catalog.Name = "";
            Refresh();
            var offline = monitor.Snapshot.Devices.Single(g => g.Address == first);
            Check(offline.Name == "Office Mouse" && offline.CanRemove && offline.TrayPercent == null,
                "an offline card keeps its Windows admission name and excludes its stale percentage");
            linkOnDelete = null;
            Check(!monitor.RemoveDevice(offline, out _), "an unknown Windows link cannot authorize removal");
            if (!done.WaitOne(5000)) throw new Exception("Timed out rechecking connection");
            linkOnDelete = false;
            Check(monitor.RemoveDevice(offline, out _) && monitor.Snapshot.Devices.Length == 1,
                "confirmed removal clears the device from the live snapshot");
            var restored = JsonFiles.ReadSettings(path);
            Check(restored.Devices.Single().Address == second && restored.PollSeconds == 230 && restored.Theme == "Dark"
                && restored.PanelHotkey == "",
                "reloading after removal retains the other device and preferences");
            online = true;
            percent = null;
            catalog.Name = "重新命名的鼠标";
            Refresh();
            Check(monitor.Settings.Devices.Length == 1, "a new connection alone cannot restore a deleted device");
            percent = 100;
            Refresh();
            Check(monitor.Settings.Devices.Length == 2 && monitor.Snapshot.Devices.Single(g => g.Address == first).Name == catalog.Name,
                "a fresh valid reading re-admits the removed address with its current Windows name");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
    }

    private static void CheckStaleConnection()
    {
        const string address = "010203040506";
        var catalog = new CatalogDevice { Address = address, Name = "未预置的耳机", Connected = true };
        var sampling = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0, writes = 0;
        using var done = new AutoResetEvent(false);
        using var monitor = new BatteryMonitor(new Settings(), _ => Interlocked.Increment(ref writes), _ => { },
            () => new[] { new CatalogDevice { Address = address, Name = catalog.Name, Connected = catalog.Connected } },
            async (prefs, devices, retries) =>
            {
                bool onlineAtStart = devices[0].Connected;
                if (Interlocked.Increment(ref reads) == 1)
                {
                    sampling.SetResult(retries[address].Token);
                    await release.Task;
                }
                return Reader.CommitRead(prefs, new[] { new DeviceGroup { Address = address, Name = catalog.Name,
                    Letter = "K", ComputerConnected = onlineAtStart,
                    Values = new[] { new DeviceValue { Name = "电量", Connected = onlineAtStart, Percent = 36 } } } });
            });
        monitor.RefreshCompleted += pending => { if (!pending) done.Set(); };
        monitor.Start();
        var token = sampling.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        catalog.Connected = false;
        monitor.CheckConnections();
        Check(token.WaitHandle.WaitOne(5000), "passive disconnection cancels the active device's bounded query");
        release.SetResult();
        Check(done.WaitOne(5000) && monitor.Settings.Devices.Length == 0 && writes == 0 && reads == 2,
            "a late valid result from a disconnected generation cannot enter history or skip the queued refresh");
        catalog.Connected = true;
        monitor.CheckConnections();
        Check(done.WaitOne(5000) && monitor.Settings.Devices.Single().Address == address && writes == 1,
            "passive discovery of the next connection admits the device after its own fresh result");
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
            Check(DisplayModel.VisibleGroups(null,settings).Length==0,"first reading with no history has no placeholder cards");
            Check(DisplayModel.OverallPercent(Sample(null,null,null,null,false,false))==null,"all offline gives unknown instead of zero");
            Check(DisplayModel.Minimum(new int?[] { null,-1,101 })==null,"invalid and unavailable values ignored");
            var rightOnly=EarbudSample(new HuaweiBatteryResult { Connected=true,LeftAvailable=false,RightAvailable=true,Right=81,Case=100,ObservedUtc=DateTime.UtcNow });
            Check(!rightOnly.Values[0].Connected && rightOnly.Values[1].Connected && rightOnly.Values[0].Percent==null,"reader projects each ear independently from the shared Bluetooth link");
            Check(DisplayModel.OverallPercent(rightOnly)==81 && DisplayModel.Groups(rightOnly)[0].ConnectionText=="已连接","a right-only connection keeps the group online without counting the disconnected ear");
            var leftOnly=EarbudSample(new HuaweiBatteryResult { Connected=true,LeftAvailable=true,RightAvailable=false,Left=75,Case=100 });
            Check(DisplayModel.OverallPercent(leftOnly)==75 && !leftOnly.Values[1].Connected,"left-only minimum ignores disconnected right ear");
            rightOnly.Values[0].Percent=1;
            Check(DisplayModel.OverallPercent(rightOnly)==81,"stale low value on a disconnected ear cannot lower either tray mode");
            var onlyCase=EarbudSample(new HuaweiBatteryResult { Connected=true,LeftAvailable=false,RightAvailable=false,Case=100 });
            Check(!DisplayModel.Groups(onlyCase)[0].Connected && DisplayModel.VisibleGroups(onlyCase,new Settings { HideDisconnected=true, Devices=new[] { new KnownDevice { Address="001122334455", Name="测试耳机", Earbuds=true } } }).Length==0,"case observation cannot keep an offline pair visible in hide mode");
            var unknown=EarbudSample(new HuaweiBatteryResult { Connected=true,Aggregate=60 });
            Check(!unknown.Values[0].ConnectionKnown && !unknown.Values[1].ConnectionKnown &&
                unknown.Devices[0].HeadsetBattery.Name == "耳机电量" && DisplayModel.OverallPercent(unknown)==60,
                "a Huawei aggregate supplies the headset value without assigning it to either ear");
            CheckSystemEarbudFallback();
            CheckEarbudRecovery();
            CheckPanelOrder();
            AudioRoutingTests.Run(Check);
            CheckPreferences();
            CheckDeviceHistory();
            CheckStaleConnection();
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

    private static void CheckEarbudRecovery()
    {
        var channel = new EarbudQuerySession();
        var logs = new System.Collections.Generic.List<string>();
        var waits = new System.Collections.Generic.List<int>();
        long now = 0;
        bool connected = true;
        int attempts = 0;
        HuaweiBatteryResult Link() => new() { Connected = connected, ConnectionKnown = true };
        HuaweiBatteryResult Left() => new() { LeftAvailable = true, RightAvailable = false, Left = 47 };
        HuaweiBatteryResult Busy() => throw new IOException("连接 RFCOMM 通道 1 失败（10048）：通道占用");
        HuaweiBatteryResult Run(Func<HuaweiBatteryResult> read, bool newLink = false) =>
            channel.ReadAsync(newLink, CancellationToken.None, Link, () => { attempts++; return read(); }, logs.Add,
                (ms, token) => { waits.Add(ms); now += ms; return Task.CompletedTask; }, () => now).GetAwaiter().GetResult();

        var result = Run(() => attempts == 1 ? Busy() : Left());
        Check(result.Left == 47 && result.RightAvailable == false && attempts == 2 && waits.SequenceEqual([2000]),
            "ordinary refresh recovers the active left ear after transient contention");
        int remainingBusy = 2;
        waits.Clear();
        result = Run(() => remainingBusy-- > 0 ? Busy() : Left());
        Check(result.Left == 47 && waits.SequenceEqual([2000, 4000]), "ordinary refresh recovers when Windows still reports busy on the second attempt");
        int start = attempts;
        result = Run(Busy);
        Check(attempts == start + 3 && result.Status.Contains("10048") && result.Status.Contains("120 秒"), "three failed ordinary reads start a single cooldown with the transport error");
        now += 1000;
        int logged = logs.Count;
        Check(Run(Left).Status.Contains("119 秒") && attempts == start + 3 && logs.Count == logged, "cooldown retains the cause without opening or logging another socket");
        now += 119000;
        Check(Run(Busy).Status.Contains("240 秒") && attempts == start + 6, "an exhausted second series increases ordinary backoff once");
        waits.Clear();
        remainingBusy = 2;
        result = Run(() => remainingBusy-- > 0 ? Busy() : Left(), newLink: true);
        Check(result.Left == 47 && waits.SequenceEqual([2000, 4000]), "a new link clears old backoff and has at most three attempts");
        Check(Run(Busy).Status.Contains("120 秒"), "successful details reset exponential backoff");
        int reports = 0;
        result = Run(() => reports++ == 0 ? new HuaweiBatteryResult { Aggregate = 50 } : Busy(), newLink: true);
        Check(result.Aggregate == 50 && !result.HasComponentReport, "current-series device aggregate survives a subsequent failed attempt");
        result = Run(() => { connected = false; return Left(); });
        Check(!result.Connected && result.Left == null && result.Aggregate == null, "link loss discards both details and aggregate before publication");
    }

    private static void CheckPanelOrder()
    {
        Check(new CatalogDevice { ClassOfDevice = 0x240404 }.IsHeadset && new CatalogDevice { ClassOfDevice = 0x0408 }.IsHeadset &&
            new CatalogDevice { ClassOfDevice = 0x0418 }.IsHeadset && !new CatalogDevice { ClassOfDevice = 0x0414 }.IsHeadset,
            "headset, hands-free and headphones are identified separately from loudspeakers");
        var history = new Settings { Devices = [
            new() { Address = "000000000004", Name = "beta" },
            new() { Address = "000000000003", Name = "Alpha" },
            new() { Address = "000000000002", Name = "Z", Audio = true, Earbuds = true },
            new() { Address = "000000000001", Name = "z", Audio = true, Headset = true },
        ] };
        history.Normalize();
        var groups = DisplayModel.CachedGroups(null, history);
        Check(DisplayModel.PanelOrder(groups).Select(g => g.Address).SequenceEqual(history.Devices.Reverse().Select(d => d.Address)) &&
            groups[0].Name == "beta", "cached panel sorts both groups by name, with a stable address tie-break and original tray order");
    }

    private static void CheckSystemEarbudFallback()
    {
        var device = new KnownDevice { Address = "001122334455", Name = "测试耳机", Earbuds = true, LastCase = 63 };
        var settings = new Settings { Devices = [device], HideDisconnected = true };
        var sample = new HuaweiBatteryResult { Connected = true, ConnectionKnown = true, Status = "电量通道暂不可用" };
        var fallback = Reader.EarbudGroup(device, sample, address => address == device.Address ? 20 : null);
        var keyboard = DisplayModel.Groups(Sample(null, null, null, 90, false, true))[1];
        keyboard.Address = "001122334466";
        var snapshot = Reader.CommitRead(settings, [fallback, keyboard]);
        Check(fallback.CardReadings.Select(v => v.Percent).SequenceEqual(new int?[] {20, 63}) &&
            fallback.CardReadings[0].Name == "耳机电量（系统）" && fallback.Values.Take(2).All(v => !v.ConnectionKnown && v.Percent == null),
            "during RFCOMM backoff, display the Windows value and cached case separately without guessing a side");
        Check(fallback.TrayPercent == 20 && DisplayModel.OverallPercent(snapshot) == 20 &&
            DisplayModel.VisibleGroups(snapshot, settings).Contains(fallback), "online headset fallback participates in both tray modes alongside a 90% keyboard");
        Check(Reader.EarbudGroup(device, sample, _ => 0).TrayPercent == 0 &&
            Reader.EarbudGroup(device, sample, _ => null).TrayPercent == null, "system zero is valid, a missing reading never becomes a percentage");
        var firstRead = Reader.CommitRead(new Settings(), [Reader.EarbudGroup(device, sample, _ => 20)]);
        Check(firstRead.Devices.Length == 1 && DisplayModel.HasAnyBattery(firstRead) && firstRead.Values.Length == 3 &&
            firstRead.Values.All(v => v.Percent == null), "a system-only first sighting qualifies for history and diagnostics while raw component slots stay empty");
        sample.Connected = false;
        Check(EarbudSample(sample).Devices[0].TrayPercent == null, "an offline headset cannot reuse the Windows fallback");
        var fresh = EarbudSample(new HuaweiBatteryResult { Connected = true, RightAvailable = true, Right = 27, LeftAvailable = false, Aggregate = 30 });
        Check(fresh.Devices[0].CardReadings[1].Percent == 27 && fresh.Devices[0].HeadsetBattery == null &&
            DisplayModel.OverallPercent(fresh) == 27, "fresh right-only details supersede the whole-headset value");
    }
}
