using EmbedItems.Core;

namespace EmbedItems.Tests;

public class OriginalPathMarkerTests
{
    [Fact]
    public void Read_finds_the_marker()
    {
        var info = OriginalPathMarker.Read("My tree\n[EmbedItems] Items\\Testing\\Trees\\Tree.Item.Gbx #abc123");
        Assert.Equal("Testing/Trees/Tree.Item.Gbx", info!.OriginalPath);
        Assert.Equal("abc123", info.Hash);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("N/A\r\n[EmbedItems] Items\\A\\T.Item.Gbx #1", "N/A")]
    [InlineData("[EmbedItems] Items\\A\\T.Item.Gbx #1", "")]
    public void Remove_restores_the_original_description(string? description, string expected) =>
        Assert.Equal(expected, OriginalPathMarker.Remove(description));

    [Fact]
    public void Read_returns_null_without_marker() => Assert.Null(OriginalPathMarker.Read("just a description"));
}
