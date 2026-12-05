// SPDX-License-Identifier: MIT
// Deterministic, offline protocol tests. Never opens Bluetooth or modifies a device.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BPbar;

internal static class EarbudBatteryProtocolTests
{
    private static int checkedCount;
    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + description);
        checkedCount++;
        Console.WriteLine("PASS: " + description);
    }
    private static byte[] Hex(string value)
    {
        string clean = value.Replace(" ", "");
        byte[] result = new byte[clean.Length / 2];
        for (int i = 0; i < result.Length; i++) result[i] = Convert.ToByte(clean.Substring(i * 2, 2), 16);
        return result;
    }

    public static int Main()
    {
        // Independent CRC-XMODEM check value and fixed on-wire request bytes.
        byte[] check = Encoding.ASCII.GetBytes("123456789");
        Check(HuaweiBatteryProtocol.Crc(check, check.Length) == 0x31c3, "standard CRC-XMODEM check vector");
        Check(HuaweiBatteryProtocol.BatteryRequest().SequenceEqual(Hex("5a 00 09 00 01 08 01 00 02 00 03 00 fb b9")), "exact read-only battery request");

        // Fixed response captured from the user's actual FreeClip on 2026-11-27
        // after exiting BattMonUI. It must decode independently of Frame().
        byte[] fixture = Hex("5A 00 18 00 01 08 01 01 60 02 03 64 60 64 03 03 00 00 00 04 02 14 0A 05 02 00 00 F8 C4");
        HuaweiBatteryResult result;
        Check(HuaweiBatteryProtocol.TryReadBattery(fixture, out result) && result.Left == 100 && result.Right == 96 && result.Case == 100 && result.Aggregate == 96 && result.Charging == false && result.LeftAvailable == true && result.RightAvailable == true,
            "actual FreeClip captured response fields and charging flags");

        var fragmented = new HuaweiBatteryProtocol();
        var frames = new List<byte[]>();
        foreach (byte item in fixture) frames.AddRange(fragmented.Feed(new byte[] { item }, 1));
        Check(frames.Count == 1 && frames[0].SequenceEqual(fixture), "one-byte-at-a-time Bluetooth fragmentation");

        byte[] coalesced = fixture.Concat(fixture).ToArray();
        Check(new HuaweiBatteryProtocol().Feed(coalesced, coalesced.Length).Count() == 2, "two coalesced Bluetooth responses");

        byte[] corrupt = (byte[])fixture.Clone(); corrupt[11] ^= 1;
        Check(!HuaweiBatteryProtocol.TryReadBattery(corrupt, out result), "CRC-corrupt response cannot become a reading");
        byte[] noisy = Hex("00 7e 5a ff ff 00").Concat(corrupt).Concat(fixture).ToArray();
        frames = new HuaweiBatteryProtocol().Feed(noisy, noisy.Length).ToList();
        Check(frames.Count == 1 && frames[0].SequenceEqual(fixture), "resynchronizes after noise, oversized length, and bad CRC");

        byte[] malformed = HuaweiBatteryProtocol.Frame(new byte[] { 1, 8, 2, 3, 50, 60, 70, 4, 5, 10 });
        Check(!HuaweiBatteryProtocol.TryReadBattery(malformed, out result), "truncated TLV invalidates the entire response");
        byte[] missing = HuaweiBatteryProtocol.Frame(new byte[] { 1, 8, 2, 3, 255, 60, 128, 3, 3, 0, 1, 0 });
        Check(HuaweiBatteryProtocol.TryReadBattery(missing, out result) && !result.Left.HasValue && result.Right == 60 && !result.Case.HasValue && result.Charging == true && result.LeftAvailable == false && result.RightAvailable == true,
            "unavailable/out-of-range levels stay null; global charging means any reported flag equals one");
        byte[] onlyUnknown = HuaweiBatteryProtocol.Frame(new byte[] { 1, 8, 2, 3, 255, 255, 255 });
        Check(HuaweiBatteryProtocol.TryReadBattery(onlyUnknown, out result) && !result.Left.HasValue && !result.Right.HasValue && !result.Case.HasValue && result.LeftAvailable == false && result.RightAvailable == false,
            "all-unavailable response clears live component state without manufacturing a percentage");
        byte[] leftOffline = HuaweiBatteryProtocol.Frame(new byte[] { 1, 8, 2, 3, 0, 60, 0 });
        Check(HuaweiBatteryProtocol.TryReadBattery(leftOffline, out result) && result.LeftAvailable == false && result.Left == null && result.RightAvailable == true && result.Right == 60 && result.Case == 0,
            "single right ear: zero left is unavailable while case zero remains a real reading");
        // Independent fixed response captured three times from this user's FreeClip with
        // only the right ear in use and the left ear in the closed charging case.
        byte[] rightOnlyFixture = Hex("5A 00 18 00 01 08 01 01 51 02 03 00 51 64 03 03 00 00 00 04 02 14 0A 05 02 01 00 72 81");
        Check(HuaweiBatteryProtocol.TryReadBattery(rightOnlyFixture, out result) && result.LeftAvailable == false && result.Left == null && result.RightAvailable == true && result.Right == 81 && result.Case == 100 && result.Aggregate == 81,
            "actual right-only FreeClip capture: left unavailable, right 81%, case 100%");
        byte[] rightOffline = HuaweiBatteryProtocol.Frame(new byte[] { 1, 8, 2, 3, 75, 0, 90 });
        Check(HuaweiBatteryProtocol.TryReadBattery(rightOffline, out result) && result.LeftAvailable == true && result.Left == 75 && result.RightAvailable == false && result.Right == null,
            "single left ear: zero right is unavailable independently of the shared link");
        byte[] aggregateOnly = HuaweiBatteryProtocol.Frame(new byte[] { 1, 8, 1, 1, 60 });
        Check(HuaweiBatteryProtocol.TryReadBattery(aggregateOnly, out result) && result.Aggregate == 60 && !result.LeftAvailable.HasValue && !result.RightAvailable.HasValue,
            "aggregate-only observation does not invent per-ear connection states");
        byte[] notification = HuaweiBatteryProtocol.Frame(new byte[] { 1, 0x27, 1, 1, 60 });
        HuaweiBatteryResult Receive(params byte[][] chunks)
        {
            var queue = new Queue<byte[]>(chunks);
            return HuaweiBattery.ReadResponse(buffer =>
            {
                if (!queue.TryDequeue(out var chunk)) throw new TimeoutException();
                chunk.CopyTo(buffer, 0);
                return chunk.Length;
            });
        }
        Check(Receive(notification.Concat(rightOffline).ToArray()).Left == 75,
            "a coalesced aggregate notification cannot mask the left ear's detailed reply");
        Check(Receive(notification, rightOnlyFixture[..7], rightOnlyFixture[7..]).Right == 81,
            "a fragmented right-only reply supersedes an earlier aggregate on the same socket");
        Check(Receive(aggregateOnly).Aggregate == 60 && Receive(aggregateOnly, []).Aggregate == 60,
            "deadline and orderly close both preserve the aggregate if no details arrive");
        Check(Receive(notification, onlyUnknown).LeftAvailable == false,
            "an explicit unavailable-component reply supersedes an earlier aggregate");
        Check(!HuaweiBatteryProtocol.TryReadBattery(HuaweiBatteryProtocol.BatteryRequest(), out result), "echoed request is not a battery response");
        byte[] otherCommand = HuaweiBatteryProtocol.Frame(new byte[] { 2, 8, 2, 3, 50, 60, 70 });
        Check(!HuaweiBatteryProtocol.TryReadBattery(otherCommand, out result), "unrelated device response ignored");

        result = HuaweiBattery.Query("invalid", 100);
        Check(!result.Connected && !result.Left.HasValue && !result.Right.HasValue && !result.Case.HasValue && result.ObservedUtc == default(DateTime),
            "failed query cannot manufacture a connection, battery, or timestamp");
        Console.WriteLine("All " + checkedCount + " offline assertions passed.");
        return 0;
    }
}
