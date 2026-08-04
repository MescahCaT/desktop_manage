using Xunit;
using DeskRegions.Services;

namespace DeskRegions.Tests;

public sealed class HotkeyParserTests
{
    [Fact]
    public void Parses_ctrl_alt_space()
    {
        Assert.True(HotkeyParser.TryParse("Ctrl+Alt+Space", out var modifiers, out var key));
        Assert.NotEqual(0u, modifiers);
        Assert.Equal(0x20u, key);
    }

    [Fact]
    public void Rejects_hotkey_without_modifier()
    {
        Assert.False(HotkeyParser.TryParse("R", out _, out _));
    }
}
