using System;
using Xunit;

namespace DeskRegions.Tests;

public sealed class StartupArgumentsTests
{
    [Fact]
    public void Shutdown_request_is_recognized()
    {
        Assert.True(StartupArguments.IsShutdownRequest(new[] { "--shutdown" }));
    }

    [Fact]
    public void Shutdown_request_is_case_insensitive()
    {
        Assert.True(StartupArguments.IsShutdownRequest(new[] { "--ShUtDoWn" }));
    }

    [Fact]
    public void Missing_shutdown_request_is_rejected()
    {
        Assert.False(StartupArguments.IsShutdownRequest(Array.Empty<string>()));
    }

    [Fact]
    public void Shutdown_request_can_coexist_with_other_arguments()
    {
        Assert.True(StartupArguments.IsShutdownRequest(new[] { "--runtime-check", "--shutdown", "--safe-mode" }));
    }
}
