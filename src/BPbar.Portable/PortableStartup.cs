// SPDX-License-Identifier: MIT
using System;
using Microsoft.Win32;

namespace BPbar.Portable;

internal static class PortableStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "BPbar";
    private static readonly string Command = "\"" + Environment.ProcessPath + "\" --background";

    internal static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return MatchesCommand(key);
        }
        catch (Exception error)
        {
            Files.Log("read startup: " + error.Message);
            return false;
        }
    }

    internal static string SetEnabled(bool enabled)
    {
        try
        {
            using var key = enabled ? Registry.CurrentUser.CreateSubKey(RunKey) : Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (enabled && !MatchesCommand(key)) key.SetValue(ValueName, Command);
            if (!enabled && MatchesCommand(key)) key.DeleteValue(ValueName, throwOnMissingValue: false);
            return null;
        }
        catch (Exception error)
        {
            Files.Log("apply startup: " + error.Message);
            return "无法更新登录后启动：" + error.Message;
        }
    }

    private static bool MatchesCommand(RegistryKey key) =>
        string.Equals(key?.GetValue(ValueName) as string, Command, StringComparison.OrdinalIgnoreCase);
}
