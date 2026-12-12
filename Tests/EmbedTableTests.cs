using EmbedItems.Core;

namespace EmbedItems.Tests;

public class EmbedTableTests
{
    [Fact]
    public void Format_and_Parse_round_trip_and_leave_out_unmoved_originals()
    {
        var rows = new List<EmbedTable.Row>
        {
            new("Lift_1234abcd.Item.Gbx", "Claude/T/Lift.Item.Gbx", "aaaa"),
            new("_Assets/Tex.Texture.Gbx", "_Assets/Tex.Texture.Gbx", ""),
        };

        var json = EmbedTable.Format(rows);

        Assert.Contains(@"""Original"":""Claude\\T\\Lift.Item.Gbx""", json);
        Assert.DoesNotContain(@"""Original"":""_Assets", json);
        Assert.Equal(rows, EmbedTable.Parse(json));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    public void Parse_returns_null_for_missing_or_broken_text(string? text) => Assert.Null(EmbedTable.Parse(text));
}
