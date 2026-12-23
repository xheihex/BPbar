// SPDX-License-Identifier: MIT
using System;
using System.Linq;

namespace BPbar
{
    public sealed class Settings
    {
        internal const int MinPollSeconds = 15, MaxPollSeconds = 3600;
        public string EarbudAddress = "";
        public string KeyboardAddress = "";
        public int PollSeconds = 120;
        public string PanelHotkey = "F9";
        public bool SeparateIcons;
        public string Theme = "System";
        public bool HideDisconnected = false;
        public string[] RemovedDeviceAddresses = new string[0];
        public KnownDevice[] Devices = Array.Empty<KnownDevice>();

        public void Normalize()
        {
            PollSeconds = Math.Max(MinPollSeconds, Math.Min(PollSeconds, MaxPollSeconds));
            PanelHotkey ??= "";
            if (Theme != "Light" && Theme != "Dark") Theme = "System";
            if (RemovedDeviceAddresses == null) RemovedDeviceAddresses = new string[0];
            Devices = (Devices ?? Array.Empty<KnownDevice>())
                .Where(d => d != null && !String.IsNullOrWhiteSpace(d.Name))
                .Select(d => new KnownDevice { Address = BluetoothConnection.Normalize(d.Address), Name = d.Name,
                    Earbuds = d.Earbuds, Audio = d.Audio, Headset = d.Headset || d.Earbuds,
                    LastCase = d.LastCase is >= 0 and <= 100 ? d.LastCase : null })
                .Where(d => d.Address.Length == 12 && d.Address.All(Uri.IsHexDigit))
                .DistinctBy(d => d.Address, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        internal Settings Copy() { return (Settings)MemberwiseClone(); }

        internal bool HasSamePreferences(Settings other)
        {
            return Theme == other.Theme && PollSeconds == other.PollSeconds
                && HideDisconnected == other.HideDisconnected && SeparateIcons == other.SeparateIcons
                && PanelHotkey == other.PanelHotkey;
        }
    }
}
