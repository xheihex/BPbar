// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BPbar.MewUI;

// Owned by the UI thread. A read from a previous opening or before a click
// cannot overwrite the result of a more recent command.
internal sealed class AudioPanelSession(IHeadsetAudio service, Func<DeviceGroup[]> groups, Action render)
{
    private Dictionary<string, HeadsetAudio> states = new(StringComparer.OrdinalIgnoreCase);
    private string switching, feedbackAddress;
    private AudioFlow direction;
    private AudioChange? feedback;
    private int revision;
    private bool visible, reading, pending;
    internal bool Busy => switching != null;

    internal AudioCardState Card(string address)
    {
        if (string.IsNullOrEmpty(address)) return default;
        return new(states.GetValueOrDefault(address), Busy, direction, switching == address,
            feedbackAddress == address ? feedback : null);
    }

    internal void SetVisible(bool value)
    {
        visible = value;
        if (value) Refresh();
        else
        {
            revision++;
            states.Clear();
            feedback = null;
        }
    }

    internal async void Refresh()
    {
        if (!visible || Busy) return;
        if (reading) { pending = true; return; }
        string[] addresses = groups().Where(g => g.IsHeadset && !string.IsNullOrEmpty(g.Address))
            .Select(g => g.Address).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (addresses.Length == 0) { states.Clear(); return; }
        int started = revision;
        pending = false;
        reading = true;
        var next = await Task.Run(() => addresses.ToDictionary(a => a, service.Read, StringComparer.OrdinalIgnoreCase));
        reading = false;
        if (!visible || Busy) return;
        if (started == revision && (states.Count != next.Count ||
            next.Any(p => !states.TryGetValue(p.Key, out var old) || p.Value != old)))
        {
            if (feedbackAddress != null && states.GetValueOrDefault(feedbackAddress) != next.GetValueOrDefault(feedbackAddress))
                feedback = null;
            states = next;
            render();
        }
        if (pending || started != revision) Refresh();
    }

    internal async Task Activate(DeviceGroup requested, AudioFlow flow)
    {
        string address = requested.Address;
        if (!visible || Busy || !requested.IsHeadset || string.IsNullOrEmpty(address)) return;
        var current = groups().FirstOrDefault(g => g.IsHeadset && g.Address == address);
        if (current == null) return;
        var state = Card(address).Audio;
        bool online = current.ComputerConnected != false && state.BluetoothConnected == true;
        bool select = online && state.CanSwitch(flow);
        if (!select && (flow != AudioFlow.Input || (online && state.Input.Available == true))) return;
        revision++;
        direction = flow;
        switching = address;
        feedback = null;
        render();
        // A gray microphone click stays read-only even if the endpoint comes back during the read.
        var result = await Task.Run(() => select ? service.Switch(address, flow)
            : new AudioResult(service.Read(address), AudioChange.Blocked));
        switching = null;
        feedbackAddress = address;
        feedback = select ? result.Change : null;
        if (select) states.Clear();
        states[address] = result.State;
        if (visible)
        {
            render();
            Refresh();
        }
    }
}
