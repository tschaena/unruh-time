using UnruhTime.Core;

namespace UnruhTime.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+G", "Ctrl+Alt+G")]
    [InlineData("ctrl + alt + t", "Ctrl+Alt+T")]
    [InlineData("Alt+Ctrl+Shift+f9", "Ctrl+Alt+Shift+F9")]
    [InlineData("Win+Space", "Win+Space")]
    [InlineData("Strg+Alt+5", "Ctrl+Alt+5")]
    [InlineData("Ctrl+pageup", "Ctrl+PageUp")]
    public void ParsesAndNormalizes(string text, string expected)
        => Assert.Equal(expected, Hotkey.Parse(text).ToString());

    [Theory]
    [InlineData("")]
    [InlineData("G")]               // no modifier
    [InlineData("Shift+G")]         // Shift alone is not enough
    [InlineData("Ctrl+Alt")]        // no key
    [InlineData("Ctrl+A+B")]        // two keys
    [InlineData("Ctrl+F25")]
    [InlineData("Ctrl+Tab")]        // unsupported key
    public void RejectsInvalid(string text)
    {
        Assert.False(Hotkey.TryParse(text, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void DefaultIsCtrlAltG() => Assert.Equal("Ctrl+Alt+G", Hotkey.Default.ToString());
}
