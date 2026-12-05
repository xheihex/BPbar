// SPDX-License-Identifier: MIT
using System;

namespace BPbar
{
    public sealed record KnownDevice
    {
        public string Name;
        public string Address;
        public bool Earbuds;
        public bool Audio;
        public bool Headset;
        public int? LastCase;
    }

    public sealed class DeviceValue
    {
        public string Name;
        public int? Percent;
        public bool Connected;
        // A shared Bluetooth link does not establish whether an individual earbud is live.
        public bool ConnectionKnown = true;
        public DateTime? ObservedUtc;
        public string Source;
        public string Status;
    }

    public sealed class Snapshot
    {
        public string Version = "1.3.0";
        public DateTime CheckedUtc;
        public string EarbudAddress;
        public string KeyboardAddress;
        public DeviceValue[] Values;
        public DeviceGroup[] Devices;
    }
}
