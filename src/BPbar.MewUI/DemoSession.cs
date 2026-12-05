// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;

namespace BPbar.MewUI;

// Explicit --demo/--smoke session. Device identities, preference edits and login state live only in memory.
internal sealed class DemoSession
{
    private const string Buds = "020000000001", Keyboard = "020000000002";
    private readonly HashSet<string> removed = new();
    private int phase;
    internal Settings Settings = new();
    internal Snapshot Snapshot { get; private set; }
    internal ReconnectFeedback Feedback { get; } = new();
    internal bool Login;

    internal DemoSession() => Sample();
    internal void Refresh() { phase = (phase + 1) % 6; Sample(); }
    internal void Remove(DeviceGroup group) { removed.Add(group.Address); Sample(); }

    private void Sample()
    {
        bool offline = phase == 2;
        var buds = new DeviceGroup { Address = Buds, Name = "无线耳机 · 演示", Letter = "F", Audio = true,
            ComputerConnected = !offline, Values = [Value("左耳", phase == 0 ? 35 : 0, !offline),
                Value("右耳", phase == 0 ? 87 : 100, !offline && phase != 1), Value("充电盒", 92, !offline)] };
        var keyboard = new DeviceGroup { Address = Keyboard, Name = "便携键盘 · 长设备显示名称示例", Letter = "K",
            ComputerConnected = true, Values = [Value("电量", phase == 0 ? 100 : 20, true)] };
        var groups = phase == 3 ? Array.Empty<DeviceGroup>() : new[] { buds, keyboard };
        if (phase == 5)
        {
            var accessories = Enumerable.Range(1, 16).Select(i => new DeviceGroup
            {
                Address = (0x020000000002L + i).ToString("X12"), Name = $"演示外设 {i}", Letter = "B",
                ComputerConnected = true, Values = [Value("电量", i * 5, true)]
            });
            groups = groups.Concat(accessories).ToArray();
        }
        if (phase == 4) removed.Clear();
        groups = groups.Where(g => !removed.Contains(g.Address)).ToArray();
        Settings.Devices = groups.Select(g => new KnownDevice { Address = g.Address, Name = g.Name,
            Earbuds = g.Audio, Audio = g.Audio }).ToArray();
        Snapshot = new Snapshot { CheckedUtc = DateTime.UtcNow, Devices = groups, Values = groups.SelectMany(g => g.Values).ToArray() };
    }

    private static DeviceValue Value(string name, int percent, bool connected) => new()
    {
        Name = name, Percent = connected ? percent : null, Connected = connected, ConnectionKnown = true
    };
}
