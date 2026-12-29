using EmbedItems.Core;
using GBX.NET;
using GBX.NET.Engines.Game;
using GBX.NET.Engines.GameData;
using GBX.NET.Engines.Meta;
using GBX.NET.Engines.MetaNotPersistent;
using GBX.NET.Engines.Plug;

namespace EmbedItems.Tests;

/// <summary>Replacing items that use extra files by placeholder boxes, and putting the real items back.</summary>
public class PlaceholderTests : IDisposable
{
    readonly TestWorld world = new();

    public void Dispose() => world.Dispose();

    const string Item = "X/Trees/Oak.Item.Gbx";
    const string Tex = "X/Trees/Img/t.dds";
    const string Plain = "X/Plain.Item.Gbx";
    static readonly string Box = Placeholder.EntryOf(Item);

    static readonly EmbedOptions Collab = new() { Placeholders = true, ReplaceOriginal = true };
    static readonly EmbedOptions Final = new() { ReplaceOriginal = true };

    static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    void WriteItemWithTexture()
    {
        world.Write(Item, TestGbx.Item(@"Img\t.dds"));
        world.Write(Tex, TestGbx.Dds(1));
    }

    static void Edit(string mapPath, Action<CGameCtnChallenge> change)
    {
        var gbx = Gbx.Parse<CGameCtnChallenge>(mapPath);
        change(gbx.Node);
        gbx.Save(mapPath);
    }

    static CGameCtnAnchoredObject Placed(string mapPath) =>
        Assert.Single(Gbx.ParseNode<CGameCtnChallenge>(mapPath).AnchoredObjects!, o => PathUtils.IsItem(o.ItemModel.Id));

    [Fact]
    public void Placeholder_paths_tell_the_original()
    {
        Assert.Equal("_EmbedItems/X/Trees/Oak.Item.Gbx", Box);
        Assert.Equal(Item, Placeholder.OriginalOf(Box));
        Assert.Null(Placeholder.OriginalOf(Item));
        Assert.Null(Placeholder.OriginalOf("_EmbedItemsOther/A.Item.Gbx"));
    }

    [Fact]
    public void An_item_with_files_becomes_a_placeholder_without_references_and_comes_back()
    {
        WriteItemWithTexture();
        var map = world.Map(Item);
        Edit(map, m =>
        {
            var o = m.AnchoredObjects!.Single(o => PathUtils.IsItem(o.ItemModel.Id));
            o.Flags = 0x0301;   // variant 3, flying
            o.Color = DifficultyColor.Red;
            o.YawPitchRoll = new Vec3(1, 0.5f, 0.25f);
            o.Scale = 2;
        });
        var before = Placed(map);

        world.Embed(map, Collab);

        var zip = TestWorld.Zip(map);
        Assert.Equal([Box], zip.Keys);
        Assert.Empty(TestWorld.Refs(zip[Box]));
        Assert.Equal([PathUtils.ToRef(Box)], TestWorld.PlacedIds(map));
        Assert.Equal(GbxFileUtils.ReadIdent(zip[Box]).Author, Placed(map).ItemModel.Author);
        AssertSamePlacement(before, Placed(map));
        Assert.False(world.Plan(map, Collab).NeedsWork);

        world.Embed(map, Final);

        Assert.Equal(new[] { Item, Tex }.Order(), TestWorld.Zip(map).Keys.Order());
        Assert.Equal([PathUtils.ToRef(Item)], TestWorld.PlacedIds(map));
        Assert.Equal(GbxFileUtils.ReadIdent(world.Read(Item)).Author, Placed(map).ItemModel.Author);
        AssertSamePlacement(before, Placed(map));
    }

    static void AssertSamePlacement(CGameCtnAnchoredObject expected, CGameCtnAnchoredObject actual)
    {
        Assert.Equal(expected.AbsolutePositionInMap, actual.AbsolutePositionInMap);
        Assert.Equal(expected.YawPitchRoll, actual.YawPitchRoll);
        Assert.Equal(expected.PivotPosition, actual.PivotPosition);
        Assert.Equal(expected.Scale, actual.Scale);
        Assert.Equal(expected.Flags, actual.Flags);
        Assert.Equal(expected.Color, actual.Color);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_placeholder_in_the_map_is_used_again(bool realItemFirst)
    {
        WriteItemWithTexture();
        var map = world.Map(Item);
        world.Embed(map, Collab);
        var box = TestWorld.Zip(map)[Box];

        // an owner places the real item again and saves: the game embeds it without its texture
        var boxed = Gbx.ParseNode<CGameCtnChallenge>(map);
        var mixed = realItemFirst ? world.Map(Item, Box) : world.Map(Box, Item);
        Edit(mixed, m => m.EmbeddedZipData = ZipUtils.Write([
            .. ZipUtils.Read(boxed.EmbeddedZipData!),
            new ZipUtils.Entry("Items/" + Item, world.Read(Item), DateTime.Now),
        ]));
        world.Embed(mixed, Collab);

        var zip = TestWorld.Zip(mixed);
        Assert.Equal([Box], zip.Keys);
        Assert.Equal(box, zip[Box]);   // not made again
        Assert.Equal([PathUtils.ToRef(Box), PathUtils.ToRef(Box)], TestWorld.PlacedIds(mixed));
    }

    [Fact]
    public void Items_without_files_are_embedded_as_usual()
    {
        world.Write(Plain, TestGbx.Item());
        var map = world.Map(Plain);

        world.Embed(map, Collab);

        Assert.Equal([Plain], TestWorld.Zip(map).Keys);
        Assert.Equal([PathUtils.ToRef(Plain)], TestWorld.PlacedIds(map));
    }

    [Fact]
    public void An_embedded_map_is_turned_into_one_with_placeholders()
    {
        WriteItemWithTexture();
        var map = world.Map(Item);
        world.Embed(map, Final);

        world.Embed(map, Collab);

        Assert.Equal([Box], TestWorld.Zip(map).Keys);
        Assert.Empty(world.Table(map));
    }

    [Fact]
    public void Placeholders_of_items_someone_else_has_stay()
    {
        WriteItemWithTexture();
        const string mine = "Me/Mine.Item.Gbx";
        world.Write(mine, TestGbx.Item(@"m.dds"));
        world.Write("Me/m.dds", TestGbx.Dds(2));
        var map = world.Map(Item, mine);
        world.Embed(map, Collab);
        File.Delete(world.Tm.DiskPath(Item));

        var plan = world.Plan(map, Final);
        Assert.Contains(plan.Warnings, w => w.Contains("still placeholders"));
        world.Embed(map, Final);

        Assert.Equal(new[] { Box, mine, "Me/m.dds" }.Order(StringComparer.Ordinal), TestWorld.Zip(map).Keys.Order(StringComparer.Ordinal));
        Assert.Equal([PathUtils.ToRef(Box), PathUtils.ToRef(mine)], TestWorld.PlacedIds(map));

        // then the other owner puts theirs back, without having mine
        WriteItemWithTexture();
        File.Delete(world.Tm.DiskPath(mine));
        world.Embed(map, Final);
        Assert.Equal([PathUtils.ToRef(Item), PathUtils.ToRef(mine)], TestWorld.PlacedIds(map));
        Assert.DoesNotContain(Box, TestWorld.Zip(map).Keys);
    }

    [Fact]
    public void An_embedded_item_that_is_not_on_disk_is_kept_with_its_files()
    {
        WriteItemWithTexture();
        var map = world.Map(Item);
        world.Embed(map, Final);
        File.Delete(world.Tm.DiskPath(Item));

        var plan = world.Plan(map, Collab);

        Assert.False(plan.NeedsWork);   // its files exist only in this map: they must not be thrown away
        Assert.Contains(Assert.Single(plan.Items).Notes, n => n.Contains("no placeholder can be made"));
    }

    [Fact]
    public void An_embedded_item_stays_when_no_placeholder_can_be_made()
    {
        // an item whose mesh can't be read: embedding only needs its header and references
        var broken = TestGbx.Item(@"Img\t.dds");
        Array.Fill(broken, (byte)0xFF, broken.Length - 40, 40);
        world.Write(Item, broken);
        world.Write(Tex, TestGbx.Dds(1));
        Assert.ThrowsAny<Exception>(() => Placeholder.Create(world.Tm.DiskPath(Item)));
        var map = world.Map(Item);
        world.Embed(map, Final);

        var plan = world.Plan(map, Collab);

        Assert.False(plan.NeedsWork);
        Assert.Contains(Assert.Single(plan.Items).Notes, n => n.Contains("Can't make a placeholder"));
    }

    [Fact]
    public void A_placeholder_stays_when_the_real_item_cannot_be_embedded()
    {
        world.Write(Item, TestGbx.Item(@"..\..\..\Outside.Texture.Gbx"));
        world.Write(Plain, TestGbx.Item());
        var map = world.Map(Item, Plain);
        world.Embed(map, Collab);
        Assert.Contains(Box, TestWorld.Zip(map).Keys);
        Edit(map, m => m.EmbeddedZipData = ZipUtils.Write(ZipUtils.Read(m.EmbeddedZipData!).Where(e => !e.Name.EndsWith("Plain.Item.Gbx"))));

        world.Embed(map, Final);   // writes the plain item again

        Assert.Equal(new[] { Box, Plain }.Order(StringComparer.Ordinal), TestWorld.Zip(map).Keys.Order(StringComparer.Ordinal));
        Assert.Contains(PathUtils.ToRef(Box), TestWorld.PlacedIds(map));
    }

    [Fact]
    public void Extract_skips_placeholders()
    {
        WriteItemWithTexture();
        var map = world.Map(Item);
        world.Embed(map, Collab);

        var result = Extractor.Extract(map, Path.Combine(world.Root, "Extracted"), world.Tm, new ExtractOptions(), _ => { });

        Assert.Empty(result.Written);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void Output_names_have_one_suffix()
    {
        Assert.Equal("A (placeholders).Map.Gbx", Path.GetFileName(Embedder.OutputPath(@"C:\m\A.Map.Gbx", placeholders: true)));
        Assert.Equal("A (placeholders).Map.Gbx", Path.GetFileName(Embedder.OutputPath(@"C:\m\A (embedded).Map.Gbx", placeholders: true)));
        Assert.Equal("A (embedded).Map.Gbx", Path.GetFileName(Embedder.OutputPath(@"C:\m\A (placeholders).Map.Gbx")));
    }

    [Fact]
    public void The_map_name_gets_the_suffix_of_the_mode()
    {
        WriteItemWithTexture();
        var map = world.Map(Item);
        Edit(map, m => m.MapName = "My map");
        string Name() => Gbx.ParseHeaderNode<CGameCtnChallenge>(map).MapName;

        world.Embed(map, Collab with { AddNameSuffix = true });
        Assert.Equal("My map (placeholders)", Name());
        world.Embed(map, Final with { AddNameSuffix = true });
        Assert.Equal("My map (embedded)", Name());

        // nothing to embed: not written just for the name
        Edit(map, m => m.MapName = "My map");
        Assert.Null(Embedder.EmbedFile(map, world.Tm, Final with { AddNameSuffix = true }, _ => { }));
        Assert.Equal("My map", Name());
    }

    // --- the box ---------------------------------------------------------------------------------------------

    /// <summary>A saved item with a box mesh of this size at this place, and what its placeholder looks like.</summary>
    CGameItemModel PlaceholderOf(Action<CGameItemModel> change)
    {
        // any static item with one mesh will do as the real item: the template itself
        world.Write("T.Item.Gbx", Fixture("Blender_Gate_Old2_Trigger.Item.Gbx"));
        var item = Gbx.ParseNode<CGameItemModel>(new MemoryStream(Placeholder.Create(world.Tm.DiskPath("T.Item.Gbx"))));
        change(item);
        item.Save(world.Tm.DiskPath("Real.Item.Gbx"));
        return Gbx.ParseNode<CGameItemModel>(new MemoryStream(Placeholder.Create(world.Tm.DiskPath("Real.Item.Gbx"))));
    }

    static CPlugStaticObjectModel Static(CGameItemModel item) => ((CGameCommonItemEntityModel)item.EntityModel!).StaticObject!;

    static void SetPositions(CPlugStaticObjectModel model, Vec3 min, Vec3 max)
    {
        var stream = model.Mesh!.Visuals![0].VertexStreams[0];
        stream.Positions = stream.Positions!.Select((_, i) => new Vec3(i % 2 == 0 ? min.X : max.X, i % 3 == 0 ? min.Y : max.Y, i % 5 == 0 ? min.Z : max.Z)).ToArray();
    }

    static (Vec3 Min, Vec3 Max) Size(IReadOnlyCollection<Vec3> p) =>
        (new(p.Min(v => v.X), p.Min(v => v.Y), p.Min(v => v.Z)), new(p.Max(v => v.X), p.Max(v => v.Y), p.Max(v => v.Z)));

    static (Vec3 Min, Vec3 Max) Size(CPlugStaticObjectModel model) => Size(model.Mesh!.Visuals![0].VertexStreams[0].Positions!);

    [Fact]
    public void The_box_has_the_size_and_place_of_the_item()
    {
        var box = PlaceholderOf(i => SetPositions(Static(i), new Vec3(-3, 1, 2), new Vec3(5, 9, 4)));

        Assert.Equal((new Vec3(-3, 1, 2), new Vec3(5, 9, 4)), Size(Static(box)));
        Assert.Equal(new BoxAligned(1, 5, 3, 4, 4, 1), Static(box).Mesh!.Visuals![0].BoundingBox);
        Assert.Null(((CGameCommonItemEntityModel)box.EntityModel!).TriggerShape);   // not a waypoint
    }

    [Fact]
    public void Parts_of_a_prefab_count_where_they_are_placed()
    {
        var box = PlaceholderOf(i =>
        {
            var part = Static(i);
            SetPositions(part, new Vec3(0, 0, 0), new Vec3(2, 1, 1));
            i.EntityModel = new CPlugPrefab
            {
                Ents = [new CPlugPrefab.EntRef { Model = part, Position = new Vec3(10, 0, 0), Rotation = new Quat(0, 0, 0, 1) }],
            };
        });

        Assert.Equal((new Vec3(10, 0, 0), new Vec3(12, 1, 1)), Size(Static(box)));
    }

    [Fact]
    public void Every_variant_gets_its_own_box()
    {
        var box = PlaceholderOf(i => i.EntityModel = new NPlugItem_SVariantList
        {
            Version = 1,
            Variants = Enumerable.Range(1, 3).Select(n =>
            {
                var part = Static(Gbx.ParseNode<CGameItemModel>(new MemoryStream(Placeholder.Create(world.Tm.DiskPath("T.Item.Gbx")))));
                SetPositions(part, new Vec3(0, 0, 0), new Vec3(n, n, n));
                return new NPlugItem_SVariant { EntityModel = part };
            }).ToArray(),
        });

        var variants = Assert.IsType<NPlugItem_SVariantList>(box.EntityModel).Variants!;
        Assert.Equal([1f, 2f, 3f], variants.Select(v => Size((CPlugStaticObjectModel)v.EntityModel!).Max.X));
    }

    [Fact]
    public void A_checkpoint_stays_a_checkpoint_with_a_trigger()
    {
        var box = PlaceholderOf(i =>
        {
            i.WaypointType = CGameItemModel.EWaypointType.Checkpoint;
            SetPositions(Static(i), new Vec3(-8, 0, 0), new Vec3(8, 8, 1));
        });

        Assert.Equal(CGameItemModel.EWaypointType.Checkpoint, box.WaypointType);
        var trigger = (CPlugSurface)((CGameCommonItemEntityModel)box.EntityModel!).TriggerShape!;
        Assert.Equal((new Vec3(-8, 0, 0), new Vec3(8, 8, 1)), Size(((CPlugSurface.Mesh)trigger.Surf!).Vertices));
    }

    [Theory]
    [InlineData("Editor_Spike_Moving.Item.Gbx")]
    [InlineData("Blender_Gate_Old2_Trigger.Item.Gbx")]
    public void Real_items_get_a_box_that_is_not_the_fallback(string fixture)
    {
        world.Write("T.Item.Gbx", Fixture(fixture));

        var box = Gbx.ParseNode<CGameItemModel>(new MemoryStream(Placeholder.Create(world.Tm.DiskPath("T.Item.Gbx"))));

        Assert.NotEqual((new Vec3(-1, 0, -1), new Vec3(1, 2, 1)), Size(Static(box)));
    }
}
