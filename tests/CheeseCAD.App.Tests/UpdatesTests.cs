namespace CheeseCAD.App.Tests;

public sealed class UpdatesTests
{
    [Theory]
    [InlineData("linux-x64-nightly", true)]
    [InlineData("win-arm64-nightly", true)]
    [InlineData("linux-x64", false)]
    [InlineData("osx-arm64", false)]
    [InlineData(null, false)]
    public void Only_a_nightly_channel_looks_at_prereleases(string? channel, bool expected) =>
        Assert.Equal(expected, Updates.IsNightlyChannel(channel));

    [Fact]
    public void A_development_build_does_not_update_itself() => Assert.False(new Updates().CanUpdate);
}
