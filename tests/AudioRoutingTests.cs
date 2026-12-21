// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using BPbar;

internal static class AudioRoutingTests
{
    private static readonly Guid Buds = Guid.NewGuid(), Other = Guid.NewGuid();
    private const string Address = "001122334455";
    private const string Mic = "in-buds", Speaker = "out-buds";

    // No native endpoints or policy object can be reached from this fake.
    private sealed class Devices : IAudioEndpoints
    {
        internal (bool? Connected, Guid Container) Location = (true, Buds);
        internal AudioEndpoint[] Inputs = [new(Other, "in-other"), new(Buds, Mic)];
        internal AudioEndpoint[] Outputs = [new(Other, "out-other"), new(Buds, Speaker)];
        internal Dictionary<(AudioFlow, AudioRole), string> Defaults = new()
        {
            [(AudioFlow.Output, AudioRole.Console)] = "out-system",
            [(AudioFlow.Output, AudioRole.Multimedia)] = "out-media",
            [(AudioFlow.Input, AudioRole.Console)] = "in-system",
            [(AudioFlow.Input, AudioRole.Multimedia)] = "in-media"
        };
        internal List<(string Id, AudioRole Role)> Writes = new();
        internal Action<int> AfterWrite;
        internal Func<int, bool> SkipWrite;
        internal bool FailInputs;
        internal AudioRouting Router => new(() => this);
        public (bool?, Guid) Locate(string address) => address == Address ? Location : (true, Guid.Empty);
        public AudioEndpoint[] Active(AudioFlow flow) => flow == AudioFlow.Output ? Outputs :
            FailInputs ? throw new InvalidOperationException() : Inputs;
        public string GetDefault(AudioFlow flow, AudioRole role) => Defaults[(flow, role)];
        public void SetDefault(string id, AudioRole role)
        {
            Writes.Add((id, role));
            if (SkipWrite?.Invoke(Writes.Count) == true) return;
            Defaults[(id.StartsWith("in-") ? AudioFlow.Input : AudioFlow.Output, role)] = id;
            AfterWrite?.Invoke(Writes.Count);
        }
        public void Dispose() { }
    }

    internal static void Run(Action<bool, string> check)
    {
        const AudioFlow input = AudioFlow.Input, output = AudioFlow.Output;
        var d = new Devices();
        var ready = d.Router.Read(Address);
        check(ready.CanSwitch(input) && ready.CanSwitch(output) && d.Writes.Count == 0,
            "both available endpoints can be non-default, inspection is read-only");
        check(d.Router.Switch("001122334466", input).Change == AudioChange.Blocked && d.Writes.Count == 0,
            "unknown container cannot inherit a same-name match");
        d.Outputs = [new(Other, "out-other")];
        check(!d.Router.Read(Address).CanSwitch(output) && d.Router.Switch(Address, output).Change == AudioChange.Blocked &&
            d.Writes.Count == 0, "no matching output means no writes to other headsets");
        check(d.Router.Switch(Address, input).Change == AudioChange.Success && d.Writes.All(w => w.Id == Mic),
            "a headset with only input can select its microphone");
        d = new Devices { Inputs = [], Outputs = [] };
        var neither = d.Router.Read(Address);
        check(neither.BluetoothConnected == true && neither.Input.Available == false && neither.Output.Available == false,
            "Bluetooth only with neither endpoint active");
        d.Outputs = [new(Buds, Speaker)];
        check(d.Router.Switch(Address, input).Change == AudioChange.Blocked && d.Writes.Count == 0,
            "unavailable microphone never switches the output");
        check(d.Router.Switch(Address, output).Change == AudioChange.Success && d.Writes.All(w => w.Id == Speaker),
            "output switches while the microphone is unavailable");
        d.Inputs = [new(Guid.Empty, Mic)];
        check(d.Router.Read(Address).Input.Available == null, "unattributed endpoint remains unknown");
        d = new Devices { FailInputs = true };
        check(d.Router.Read(Address).Input.Available == null && d.Router.Switch(Address, output).Change == AudioChange.Success,
            "one direction can fail independently of the other");
        d = new Devices { Location = (false, Buds) };
        check(d.Router.Switch(Address, input).Change == AudioChange.Blocked && d.Writes.Count == 0,
            "stale active endpoint cannot override a disconnected Bluetooth link");
        d.Location = (null, Buds);
        check(!d.Router.Read(Address).CanSwitch(output), "unknown computer link fails closed");
        d = new Devices { Outputs = [new(Buds, Speaker), new(Buds, "out-profile")] };
        check(d.Router.Read(Address).Output.Ambiguous && d.Router.Switch(Address, output).Change == AudioChange.Blocked &&
            d.Writes.Count == 0, "multiple active outputs never select the first by accident");
        d = new Devices();
        d.Defaults.Remove((input, AudioRole.Multimedia));
        check(d.Router.Read(Address).Input.Selection == DefaultSelection.Unknown &&
            d.Router.Switch(Address, input).Change == AudioChange.Blocked && d.Writes.Count == 0,
            "unreadable previous default blocks a change");

        foreach (var flow in new[] { input, output })
        {
            string target = flow == input ? Mic : Speaker;
            d = new Devices();
            var result = d.Router.Switch(Address, flow);
            check(result.Change == AudioChange.Success && result.State.Channel(flow).Selection == DefaultSelection.Default &&
                d.Writes.SequenceEqual([(target, AudioRole.Console), (target, AudioRole.Multimedia)]),
                $"{flow}: select and read back only this direction's two roles");
            d.Router.Switch(Address, flow);
            check(d.Writes.Count == 2, $"{flow}: already default is a no-op");
            d.Defaults[(flow, AudioRole.Multimedia)] = "other-media";
            check(d.Router.Read(Address).Channel(flow).Selection == DefaultSelection.Partial &&
                d.Router.Switch(Address, flow).Change == AudioChange.Success && d.Writes.Count == 3,
                $"{flow}: partial defaults update only the missing role");

            d = new Devices { SkipWrite = count => count == 1 };
            check(d.Router.Switch(Address, flow).Change == AudioChange.Unchanged && d.Writes.Count == 1,
                $"{flow}: failed first write leaves the previous defaults intact");
            for (int at = 1; at <= 2; at++)
            {
                d = new Devices();
                var before = d.Defaults.ToArray();
                d.AfterWrite = count => { if (count == at) throw new InvalidOperationException(); };
                result = d.Router.Switch(Address, flow);
                check(result.Change == AudioChange.Restored && d.Defaults.SequenceEqual(before) &&
                    d.Writes.All(w => w.Id.StartsWith(flow == input ? "in-" : "out-")),
                    $"{flow}: setter {at} fails after mutation, restore changed roles only");
            }
        }
        d = new Devices { SkipWrite = count => count == 2 };
        check(d.Router.Switch(Address, input).Change == AudioChange.Restored &&
            d.Defaults[(input, AudioRole.Console)] == "in-system", "read-back failure triggers recovery");
        d = new Devices { SkipWrite = count => count is 2 or 3 };
        check(d.Router.Switch(Address, input).Change == AudioChange.CheckSettings, "failed rollback is reported");
        d = new Devices();
        d.AfterWrite = count =>
        {
            if (count != 2) return;
            d.Defaults[(input, AudioRole.Console)] = "in-external";
            throw new InvalidOperationException();
        };
        check(d.Router.Switch(Address, input).Change == AudioChange.CheckSettings &&
            d.Defaults[(input, AudioRole.Console)] == "in-external", "recovery respects a newer external selection");
        d = new Devices();
        d.AfterWrite = count => { if (count == 1) d.Inputs = []; };
        check(d.Router.Switch(Address, input).Change == AudioChange.Restored && d.Writes.Count == 2,
            "microphone disappearing between roles rolls back the first write");
        d = new Devices();
        d.AfterWrite = count => { if (count == 2) d.Location = (false, Buds); };
        check(d.Router.Switch(Address, output).Change == AudioChange.Restored,
            "lost connection at final check cannot report success");
        check(new AudioRouting(() => throw new InvalidOperationException()).Read(Address) == default,
            "unavailable Windows audio service is unknown");
    }
}
