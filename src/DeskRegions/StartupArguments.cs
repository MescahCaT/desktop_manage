using System;

namespace DeskRegions;

public static class StartupArguments
{
    public static bool IsShutdownRequest(string[] arguments) => Contains(arguments, "--shutdown");

    public static bool IsRuntimeCheck(string[] arguments) => Contains(arguments, "--runtime-check");

    public static bool IsSafeMode(string[] arguments) => Contains(arguments, "--safe-mode");

    private static bool Contains(string[] arguments, string expected)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return Array.Exists(arguments, argument => string.Equals(argument, expected, StringComparison.OrdinalIgnoreCase));
    }
}
