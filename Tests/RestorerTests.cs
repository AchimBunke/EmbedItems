using EmbedItems.Core;
using GBX.NET;
using GBX.NET.Engines.Game;

namespace EmbedItems.Tests;

/// <summary>Back from placeholders and embedded items to the items in the Items folder.</summary>
public class RestorerTests : IDisposable
{
    readonly TestWorld world = new();

    public void Dispose() => world.Dispose();

    const string Item = "X/Trees/Oak.Item.Gbx";      // keeps its path when embedded
    const string Tex = "X/Trees/Img/t.dds";
    const string Moved = "X/Rocks/Rock.Item.Gbx";    // moves to the Items root when embedded
    const string Shared = "X/_Shared/s.dds";

    static readonly EmbedOptions Collab = new() { Placeholders = true, ReplaceOriginal = true };
    static readonly EmbedOptions Final = new() { ReplaceOriginal = true };

    void WriteItems()
    {
        world.Write(Item, TestGbx.Item(@"Img\t.dds"));
        world.Write(Tex, TestGbx.Dds(1));
        world.Write(Moved, TestGbx.Item(@"..\_Shared\s.dds"));
        world.Write(Shared, TestGbx.Dds(2));
    }

    bool Restore(string map, List<string>? log = null) => Restorer.Restore(map, map, world.Tm, l => log?.Add(l));

    static string[] Refs(params string[] paths) => paths.Select(PathUtils.ToRef).ToArray();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Placed_items_are_the_ones_on_disk_again_and_the_map_is_empty(bool placeholders)
    {
        WriteItems();
        var map = world.Map(Item, Moved);
        world.Embed(map, placeholders ? Collab : Final);
        Assert.DoesNotContain(PathUtils.ToRef(Moved), TestWorld.PlacedIds(map));

        Assert.True(Restore(map));

        Assert.Equal(Refs(Item, Moved), TestWorld.PlacedIds(map));
        Assert.Empty(TestWorld.Zip(map));
        Assert.Empty(world.Table(map));
        var author = GbxFileUtils.ReadIdent(world.Read(Moved)).Author;
        Assert.All(Gbx.ParseNode<CGameCtnChallenge>(map).AnchoredObjects!.Where(o => PathUtils.IsItem(o.ItemModel.Id)),
                   o => Assert.Equal(author, o.ItemModel.Author));
        Assert.Equal(22, Gbx.ParseNode<CGameCtnChallenge>(map).EmbeddedZipData!.Length);   // an empty zip, like the game writes it
        Assert.False(Restore(map));   // nothing left to do

        world.Embed(map, Final);
        Assert.Equal(4, TestWorld.Zip(map).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Items_that_are_not_on_disk_stay_as_they_are(bool placeholders)
    {
        WriteItems();
        var map = world.Map(Item, Moved);
        world.Embed(map, placeholders ? Collab : Final);
        var id = TestWorld.PlacedIds(map)[1];
        var bytes = TestWorld.Zip(map)[PathUtils.Norm(id)];
        File.Delete(world.Tm.DiskPath(Moved));

        var log = new List<string>();
        Assert.True(Restore(map, log));

        Assert.Equal([PathUtils.ToRef(Item), id], TestWorld.PlacedIds(map));
        var zip = TestWorld.Zip(map);
        Assert.Equal(bytes, zip[PathUtils.Norm(id)]);
        Assert.Equal(placeholders ? 1 : 2, zip.Count);   // the embedded copy with its texture
        Assert.Equal(placeholders ? 0 : 2, world.Table(map).Count);
        Assert.Contains(log, l => l.StartsWith("  !") && l.Contains("isn't in your Items folder"));

        // whoever has it can still restore it
        WriteItems();
        Assert.True(Restore(map));
        Assert.Equal(Refs(Item, Moved), TestWorld.PlacedIds(map));
        Assert.Empty(TestWorld.Zip(map));
    }

    [Fact]
    public void An_item_with_a_file_that_is_only_in_the_map_stays_embedded()
    {
        WriteItems();
        var map = world.Map(Item);
        world.Embed(map, Final);
        File.Delete(world.Tm.DiskPath(Tex));

        var log = new List<string>();
        Assert.False(Restore(map, log));

        Assert.Contains(log, l => l.Contains(@"t.dds, which is only in the map"));
        Assert.Contains(Tex, TestWorld.Zip(map).Keys);
    }

    [Fact]
    public void Items_of_the_game_stay_in_the_map()
    {
        WriteItems();
        const string other = "Y/Other.Item.Gbx";
        var map = world.Map(Item, other);
        var gbx = Gbx.Parse<CGameCtnChallenge>(map);
        gbx.Node.EmbeddedZipData = ZipUtils.Write([new ZipUtils.Entry("Items/" + other, TestGbx.Item(), DateTime.Now)]);
        gbx.Save(map);
        world.Embed(map, Collab);

        Assert.True(Restore(map));

        Assert.Equal([other], TestWorld.Zip(map).Keys);
        Assert.Equal(Refs(Item, other), TestWorld.PlacedIds(map));
    }

    [Fact]
    public void A_map_saved_in_the_editor_after_embedding_is_restored()
    {
        WriteItems();
        var map = world.Map(Moved);
        world.Embed(map, Final);
        var gbx = Gbx.Parse<CGameCtnChallenge>(map);
        gbx.Node.EmbeddedZipData = [];   // the game threw the files away; the table is still there
        gbx.Save(map);

        Assert.True(Restore(map));

        Assert.Equal(Refs(Moved), TestWorld.PlacedIds(map));
        Assert.Empty(world.Table(map));
    }

    [Fact]
    public void Names_lose_the_suffix_and_the_original_file_is_not_touched()
    {
        WriteItems();
        var map = world.Map(Item);
        var gbx = Gbx.Parse<CGameCtnChallenge>(map);
        gbx.Node.MapName = "My map";
        gbx.Save(map);
        var boxed = world.Embed(map, new EmbedOptions { Placeholders = true, AddNameSuffix = true });
        var before = File.ReadAllBytes(boxed);

        var output = Restorer.OutputPath(boxed);
        Assert.Equal("Test (restored).Map.Gbx", Path.GetFileName(output));
        Assert.True(Restorer.Restore(boxed, output, world.Tm, _ => { }));

        Assert.Equal("My map", Gbx.ParseHeaderNode<CGameCtnChallenge>(output).MapName);
        Assert.Equal(before, File.ReadAllBytes(boxed));
        Assert.Equal("Test (embedded).Map.Gbx", Path.GetFileName(Embedder.OutputPath(output)));
    }
}
