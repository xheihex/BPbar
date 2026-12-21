// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;

namespace BPbar;

// One synchronous COM scope per observation or user command. Reconnection shares
// the MMDevice helpers in BluetoothReconnect.cs, but is never requested here.
internal sealed partial class WindowsAudio : IAudioEndpoints
{
    private const int ActiveState = 1;
    private static readonly Guid PolicyClass = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
    private static readonly Guid PolicyInterface = new("F8679F50-850A-41CF-9C72-430F290290C8");
    private readonly bool initialized;
    private readonly ComReference enumerator;
    private ComReference policy;

    internal WindowsAudio()
    {
        int hr = CoInitializeEx(IntPtr.Zero, CoInitMultithreaded);
        if (hr != ChangedApartmentMode) CheckResult(hr);
        initialized = hr >= 0;
        try
        {
            CheckResult(CoCreateInstance(in EnumeratorClass, IntPtr.Zero, AllContexts, in EnumeratorInterface, out var pointer));
            enumerator = new ComReference(pointer);
        }
        catch
        {
            if (initialized) CoUninitialize();
            throw;
        }
    }

    public (bool? Connected, Guid Container) Locate(string address) =>
        (BluetoothConnection.Read(address, out _), BluetoothCatalog.FindAudioContainer(address));

    public AudioEndpoint[] Active(AudioFlow flow)
    {
        CheckResult(enumerator.Method<EnumAudioEndpoints>(3)(enumerator.Pointer, (int)flow, ActiveState, out var pointer));
        using var list = new ComReference(pointer);
        CheckResult(list.Method<GetCount>(3)(list.Pointer, out uint count));
        var result = new AudioEndpoint[count];
        for (uint i = 0; i < count; i++)
        {
            CheckResult(list.Method<GetIndexedInterface>(4)(list.Pointer, i, out var device));
            using var endpoint = new ComReference(device);
            result[i] = new(ReadContainer(endpoint), ReadId(endpoint));
        }
        return result;
    }

    public string GetDefault(AudioFlow flow, AudioRole role)
    {
        CheckResult(enumerator.Method<GetDefaultAudioEndpoint>(4)(enumerator.Pointer, flow, role, out var pointer));
        using var endpoint = new ComReference(pointer);
        return ReadId(endpoint);
    }

    private static string ReadId(ComReference device)
    {
        CheckResult(device.Method<GetEndpointId>(5)(device.Pointer, out var id));
        try { return Marshal.PtrToStringUni(id); }
        finally { Marshal.FreeCoTaskMem(id); }
    }

    public void SetDefault(string id, AudioRole role)
    {
        // IPolicyConfig is undocumented. Create it only for explicit writes.
        // The F8679F50 interface has ten methods before SetDefaultEndpoint.
        if (policy == null)
        {
            CheckResult(CoCreateInstance(in PolicyClass, IntPtr.Zero, AllContexts, in PolicyInterface, out var pointer));
            policy = new ComReference(pointer);
        }
        CheckResult(policy.Method<SetDefaultEndpoint>(13)(policy.Pointer, id, role));
    }

    public void Dispose()
    {
        policy?.Dispose();
        enumerator.Dispose();
        if (initialized) CoUninitialize();
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDefaultAudioEndpoint(IntPtr self, AudioFlow flow, AudioRole role, out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetEndpointId(IntPtr self, out IntPtr id);
    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    private delegate int SetDefaultEndpoint(IntPtr self, string id, AudioRole role);
}
