// SPDX-License-Identifier: MIT
using System;

internal static class CoreTestRunner
{
    public static int Main(string[] args)
    {
        switch (args.Length == 1 ? args[0] : null)
        {
            case "protocol":
                return EarbudBatteryProtocolTests.Main();
            case "core":
                return CoreTests.Main();
            default:
                Console.Error.WriteLine("Choose a test suite: protocol or core.");
                return 1;
        }
    }
}
