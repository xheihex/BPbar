// SPDX-License-Identifier: MIT
namespace BPbar;

// Live Windows endpoint facts. Never persist them alongside the battery history.
internal enum DefaultSelection { Unknown, Other, Partial, Default }
internal readonly record struct AudioChannel(bool? Available, DefaultSelection Selection = default, bool Ambiguous = false);

internal readonly record struct HeadsetAudio(bool? BluetoothConnected, AudioChannel Input, AudioChannel Output)
{
    internal AudioChannel Channel(AudioFlow flow) => flow == AudioFlow.Input ? Input : Output;

    internal bool CanSwitch(AudioFlow flow) => BluetoothConnected == true &&
        Channel(flow) is { Available: true, Ambiguous: false, Selection: DefaultSelection.Other or DefaultSelection.Partial };
}

internal enum AudioChange { Blocked, Success, Unchanged, Restored, CheckSettings }
internal readonly record struct AudioResult(HeadsetAudio State, AudioChange Change);

// Calls run on a worker thread. Only the explicit button command may call Switch.
internal interface IHeadsetAudio
{
    HeadsetAudio Read(string address);
    AudioResult Switch(string address, AudioFlow flow);
}
