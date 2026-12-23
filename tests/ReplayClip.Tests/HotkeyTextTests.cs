using ReplayClip.Core;

namespace ReplayClip.Tests;

public sealed class HotkeyTextTests
{
    [Theory]
    [InlineData(0, "None")]
    [InlineData(0x30077, "Ctrl + Shift + F8")]
    [InlineData(0x40000 | 'K', "Alt + K")]
    [InlineData(0x20000 | 0x63, "Ctrl + Num 3")]
    public void Format_IsReadable(int keys, string expected) => Assert.Equal(expected, HotkeyText.Format(keys));

    [Theory]
    [InlineData(0x77, true)] // F8
    [InlineData('A', false)]
    [InlineData(HotkeyText.Shift | 'A', false)]
    [InlineData(HotkeyText.Control | 'A', true)]
    public void IsAllowed_RejectsKeysNeededForTyping(int keys, bool expected) =>
        Assert.Equal(expected, HotkeyText.IsAllowed(keys));
}
