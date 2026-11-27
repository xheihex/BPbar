// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BPbar
{
    internal static class Reader
    {
        public static Snapshot Read(Settings settings, CancellationToken? earbudRetry=null, CancellationToken? keyboardRetry=null)
        {
            CatalogDevice[] devices = BluetoothCatalog.List();
            if (String.IsNullOrWhiteSpace(settings.EarbudAddress))
            {
                CatalogDevice d = devices.FirstOrDefault(x => x.Name.IndexOf("FreeClip", StringComparison.OrdinalIgnoreCase) >= 0);
                if (d != null) settings.EarbudAddress = d.Address;
            }
            if (String.IsNullOrWhiteSpace(settings.KeyboardAddress))
            {
                CatalogDevice d = devices.FirstOrDefault(x => x.Name.IndexOf("K380", StringComparison.OrdinalIgnoreCase) >= 0);
                if (d != null) settings.KeyboardAddress = d.Address;
            }
            var huaweiTask = Task.Run(async () => {
                try
                {
                    if (String.IsNullOrWhiteSpace(settings.EarbudAddress)) return null;
                    string address=settings.EarbudAddress;
                    if(earbudRetry.HasValue)
                        return await ConnectionBatteryRead.Run(()=>HuaweiBattery.Query(address,6500,true),
                            h=>h!=null && h.LeftAvailable.HasValue && h.RightAvailable.HasValue,
                            ()=>ReadConnection(address),earbudRetry.Value).ConfigureAwait(false);
                    CatalogDevice earbud = devices.FirstOrDefault(x => String.Equals(BluetoothConnection.Normalize(x.Address),
                        BluetoothConnection.Normalize(address), StringComparison.OrdinalIgnoreCase));
                    if (earbud == null || !earbud.Connected)
                    {
                        if (earbud != null) HuaweiBattery.ObserveDisconnected(address);
                        return new HuaweiBatteryResult { ConnectionKnown=earbud != null, Status=earbud == null
                            ? "无法确认耳机已连接电脑，已跳过主动查询" : "耳机未连接电脑，已跳过主动查询" };
                    }
                    return HuaweiBattery.Query(address, 6500);
                }
                catch(Exception e) { return new HuaweiBatteryResult { Status="本轮读取失败："+e.Message }; }
            });
            var keyboardTask = Task.Run(async () => {
                string address=settings.KeyboardAddress;
                if(String.IsNullOrWhiteSpace(address)) return null;
                if(!keyboardRetry.HasValue) return ReadKeyboard(address);
                return await ConnectionBatteryRead.Run(()=>ReadKeyboard(address),
                    k=>k!=null && (k.Percent.HasValue || k.BatteryUnsupported),
                    ()=>ReadConnection(address),keyboardRetry.Value).ConfigureAwait(false);
            });
            Task.WaitAll(huaweiTask, keyboardTask);
            HuaweiBatteryResult huawei = huaweiTask.Result;
            // The keyboard read can outlast the earbud query. Recheck after both finish
            // so a detached PC link cannot revive a reading from the start of this round.
            if (huawei != null && huawei.Connected)
            {
                string status;
                bool? connected = BluetoothConnection.Read(settings.EarbudAddress, out status);
                if (connected != true)
                {
                    if (connected == false) HuaweiBattery.ObserveDisconnected(settings.EarbudAddress);
                    huawei = new HuaweiBatteryResult { ConnectionKnown=connected.HasValue, Status=status };
                }
            }
            return Compose(settings, devices, huawei, keyboardTask.Result);
        }
        private static bool? ReadConnection(string address)
        {
            string status;
            return BluetoothConnection.Read(address,out status);
        }
        private static KeyboardBatteryReading ReadKeyboard(string address)
        {
            try { return NativeKeyboardBattery.Read(address); }
            catch(Exception e) { return new KeyboardBatteryReading { Status="本轮读取失败："+e.Message,Source="读取异常" }; }
        }

        // Pure projection shared by live reads and deterministic single-ear tests.
        internal static Snapshot Compose(Settings settings, CatalogDevice[] devices, HuaweiBatteryResult h, KeyboardBatteryReading k)
        {
            devices = devices ?? new CatalogDevice[0];
            // The query's fresh state wins over the catalog captured before IO started.
            bool hc = h != null ? h.Connected : devices.Any(x => String.Equals(BluetoothConnection.Normalize(x.Address),
                BluetoothConnection.Normalize(settings.EarbudAddress), StringComparison.OrdinalIgnoreCase) && x.Connected);
            bool linkKnown = h == null || h.ConnectionKnown || h.Connected;
            string hs = h == null ? "未找到已配对的 FreeClip" : h.Status;
            DateTime? ht = hc && h != null && (h.Left.HasValue || h.Right.HasValue || h.Case.HasValue) ? (DateTime?)h.ObservedUtc : null;
            bool leftKnown = linkKnown && (!hc || (h != null && h.LeftAvailable.HasValue));
            bool rightKnown = linkKnown && (!hc || (h != null && h.RightAvailable.HasValue));
            bool leftConnected = hc && h != null && h.LeftAvailable == true;
            bool rightConnected = hc && h != null && h.RightAvailable == true;
            return new Snapshot
            {
                CheckedUtc = DateTime.UtcNow, EarbudAddress = settings.EarbudAddress, KeyboardAddress = settings.KeyboardAddress,
                Values = new[] {
                    new DeviceValue { Name="左耳", Percent=leftConnected && h != null ? h.Left : null, Connected=leftConnected, ConnectionKnown=leftKnown,
                        ObservedUtc=leftConnected && h != null && h.Left.HasValue ? ht : null, Source="Huawei RFCOMM",
                        Status=!linkKnown || !hc ? hs : !leftKnown ? "状态未知（未返回分耳状态）；"+hs : !leftConnected ? "未连接（设备本轮未上报）" : hs },
                    new DeviceValue { Name="右耳", Percent=rightConnected && h != null ? h.Right : null, Connected=rightConnected, ConnectionKnown=rightKnown,
                        ObservedUtc=rightConnected && h != null && h.Right.HasValue ? ht : null, Source="Huawei RFCOMM",
                        Status=!linkKnown || !hc ? hs : !rightKnown ? "状态未知（未返回分耳状态）；"+hs : !rightConnected ? "未连接（设备本轮未上报）" : hs },
                    new DeviceValue { Name="充电盒", Percent=hc && h != null ? h.Case : null, Connected=hc, ConnectionKnown=linkKnown, ObservedUtc=ht, Source="Huawei RFCOMM · 设备最近报告值", Status=hs },
                    new DeviceValue { Name="K380 键盘", Percent=k == null ? null : k.Percent, Connected=k != null && k.Connected,
                        ObservedUtc=k != null && k.Percent.HasValue ? (DateTime?)k.ObservedUtc : null, Source=k == null ? "" : k.Source,
                        Status=k == null ? "未找到已配对的 K380" : k.Status }
                }
            };
        }
        public static Snapshot Failure(Settings settings, string error)
        {
            return new Snapshot { CheckedUtc=DateTime.UtcNow,EarbudAddress=settings.EarbudAddress,KeyboardAddress=settings.KeyboardAddress,
                Values=new[] { "左耳", "右耳", "充电盒", "K380 键盘" }.Select(x=>new DeviceValue { Name=x,Status="本轮读取失败："+error,Source="未知" }).ToArray() };
        }
    }
}
