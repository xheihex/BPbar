// SPDX-License-Identifier: MIT
using System;

namespace BPbar
{
    public sealed class Settings
    {
        internal const int MinPollSeconds = 15, MaxPollSeconds = 3600;
        public string EarbudAddress = "";
        public string KeyboardAddress = "";
        public int PollSeconds = 60;
        public bool SeparateIcons = true;
        public string Theme = "System";
        public bool HideDisconnected = false;
        public string[] RemovedDeviceAddresses = new string[0];

        public void Normalize()
        {
            PollSeconds = Math.Max(MinPollSeconds, Math.Min(PollSeconds, MaxPollSeconds));
            if (Theme != "Light" && Theme != "Dark") Theme = "System";
            if (RemovedDeviceAddresses == null) RemovedDeviceAddresses = new string[0];
        }

        internal Settings Copy() { return (Settings)MemberwiseClone(); }

        internal bool HasSamePreferences(Settings other)
        {
            return Theme == other.Theme && PollSeconds == other.PollSeconds
                && HideDisconnected == other.HideDisconnected && SeparateIcons == other.SeparateIcons;
        }
    }
}
