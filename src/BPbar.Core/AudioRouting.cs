// SPDX-License-Identifier: MIT
using System;
using System.Linq;

namespace BPbar;

// Numeric values match EDataFlow and ERole. Do not target eCommunications.
internal enum AudioFlow { Output = 0, Input = 1 }
internal enum AudioRole { Console = 0, Multimedia = 1 }
internal readonly record struct AudioEndpoint(Guid Container, string Id);

internal interface IAudioEndpoints : IDisposable
{
    (bool? Connected, Guid Container) Locate(string address);
    AudioEndpoint[] Active(AudioFlow flow);
    string GetDefault(AudioFlow flow, AudioRole role);
    void SetDefault(string id, AudioRole role);
}

internal sealed class AudioRouting(Func<IAudioEndpoints> open) : IHeadsetAudio
{
    private readonly record struct Channel(AudioChannel State, string Target, string Console, string Multimedia);
    private readonly record struct Route(HeadsetAudio State, Guid Container, Channel Input, Channel Output);
    private readonly record struct Change(AudioRole Role, string Before);

    public HeadsetAudio Read(string address)
    {
        try
        {
            using var endpoints = open();
            return Inspect(endpoints, address).State;
        }
        catch (Exception) { return default; }
    }

    private static Route Inspect(IAudioEndpoints endpoints, string address)
    {
        var (connected, container) = endpoints.Locate(address);
        var input = InspectChannel(endpoints, container, AudioFlow.Input);
        var output = InspectChannel(endpoints, container, AudioFlow.Output);
        return new(new(connected, input.State, output.State), container, input, output);
    }

    private static Channel InspectChannel(IAudioEndpoints endpoints, Guid container, AudioFlow flow)
    {
        if (container == Guid.Empty) return default;
        try
        {
            var active = endpoints.Active(flow);
            var ids = active.Where(e => e.Container == container).Select(e => e.Id).ToArray();
            if (ids.Length == 0)
                return active.Any(e => e.Container == Guid.Empty) ? default : new(new(false), null, null, null);
            if (ids.Any(string.IsNullOrWhiteSpace)) return default;
            string console = ReadDefault(endpoints, flow, AudioRole.Console);
            string media = ReadDefault(endpoints, flow, AudioRole.Multimedia);
            var selection = string.IsNullOrEmpty(console) || string.IsNullOrEmpty(media) ? DefaultSelection.Unknown
                : ids.Contains(console) && ids.Contains(media) ? DefaultSelection.Default
                : ids.Contains(console) || ids.Contains(media) ? DefaultSelection.Partial : DefaultSelection.Other;
            // Multiple profiles can be active on a single headset. Keep an existing
            // unambiguous choice, but never pick one by enumeration order or name.
            string target = ids.Length == 1 ? ids[0] :
                console == media && ids.Contains(console) ? console : null;
            return new(new(true, selection, target == null), target, console, media);
        }
        catch (Exception) { return default; }
    }

    private static string ReadDefault(IAudioEndpoints endpoints, AudioFlow flow, AudioRole role)
    {
        try { return endpoints.GetDefault(flow, role); }
        catch (Exception) { return null; }
    }

    public AudioResult Switch(string address, AudioFlow flow)
    {
        try
        {
            using var endpoints = open();
            var route = Inspect(endpoints, address);
            if (!route.State.CanSwitch(flow)) return new(route.State, AudioChange.Blocked);
            return Apply(endpoints, address, flow, route);
        }
        catch (Exception) { return new(default, AudioChange.Blocked); }
    }

    private static AudioResult Apply(IAudioEndpoints endpoints, string address, AudioFlow flow, Route route)
    {
        var selected = flow == AudioFlow.Input ? route.Input : route.Output;
        Change[] plan = [new(AudioRole.Console, selected.Console), new(AudioRole.Multimedia, selected.Multimedia)];
        bool attempted = false;
        try
        {
            foreach (var change in plan)
            {
                // Windows may couple the two roles. Never write the other flow.
                if (endpoints.GetDefault(flow, change.Role) == selected.Target) continue;
                var (connected, container) = endpoints.Locate(address);
                if (connected != true || container != route.Container ||
                    InspectChannel(endpoints, container, flow).Target != selected.Target ||
                    endpoints.GetDefault(flow, change.Role) != change.Before)
                    throw new InvalidOperationException("音频设备已变化");

                attempted = true;
                endpoints.SetDefault(selected.Target, change.Role);
                if (endpoints.GetDefault(flow, change.Role) != selected.Target)
                    throw new InvalidOperationException("未能确认默认设备");
            }
            var final = Inspect(endpoints, address);
            var channel = flow == AudioFlow.Input ? final.Input : final.Output;
            if (final.State.BluetoothConnected != true || final.Container != route.Container ||
                channel.Target != selected.Target || channel.State.Selection != DefaultSelection.Default)
                throw new InvalidOperationException("最终音频状态已变化");
            return new(final.State, AudioChange.Success);
        }
        catch (Exception)
        {
            if (!attempted) return new(Inspect(endpoints, address).State, AudioChange.Blocked);
            // Roll back only this direction, preserving any newer third-party choice.
            bool recovering = false;
            foreach (var change in plan.Reverse())
            {
                if (change.Before == selected.Target ||
                    ReadDefault(endpoints, flow, change.Role) != selected.Target) continue;
                recovering = true;
                try { endpoints.SetDefault(change.Before, change.Role); }
                catch (Exception) { /* Still try the other role and verify both below. */ }
            }
            bool restored = plan.All(c => ReadDefault(endpoints, flow, c.Role) == c.Before);
            HeadsetAudio state;
            try { state = Inspect(endpoints, address).State; }
            catch (Exception) { state = default; }
            var outcome = !restored ? AudioChange.CheckSettings : recovering ? AudioChange.Restored : AudioChange.Unchanged;
            return new(state, outcome);
        }
    }
}
