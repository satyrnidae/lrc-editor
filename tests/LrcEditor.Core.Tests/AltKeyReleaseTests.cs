// Tests for AltKeyRelease: the internal Windows Forms member that hides the menu underlines must exist.
namespace LrcEditor.Core.Tests;

public sealed class AltKeyReleaseTests
{
    [Fact]
    public void TryHideUnderlines_FindsTheWindowsFormsMember() => Assert.True(AltKeyRelease.TryHideUnderlines());
}
