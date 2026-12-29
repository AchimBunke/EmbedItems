using EmbedItems.Core;
using GBX.NET;
using GBX.NET.Engines.Game;
using GBX.NET.Engines.GameData;

namespace EmbedItems.Tests;

/// <summary>Embedding, re-embedding and repairing maps in a throwaway Trackmania folder (see TestWorld).</summary>
public class MapPlannerTests : IDisposable
{
    [Fact]
    public void Notes_about_shared_files_are_shown_once_and_changed_paths_not_at_all()
    {
        // both items use a texture that is missing, and one they reach through a path that is changed in the map
        world.Write("S/shared.dds", TestGbx.Dds(1));
        world.Write("S/A.Item.Gbx", TestGbx.Item(@"gone.dds", @"..\S\shared.dds"));
        world.Write("S/B.Item.Gbx", TestGbx.Item(@"gone.dds", @"..\S\shared.dds"));
        var map = world.Map("S/A.Item.Gbx", "S/B.Item.Gbx");

        var plan = world.Plan(map);
        var scan = PlanText.Describe(plan).ToList();
        var log = new List<string>();
        Embedder.EmbedFile(map, world.Tm, new EmbedOptions(), log.Add);

        Assert.All(plan.Items, i => Assert.Single(i.PathNotes));
        foreach (var lines in new[] { scan, log })
        {
            Assert.Single(lines, l => l.Contains("gone.dds is missing"));
            Assert.DoesNotContain(lines, l => l.Contains("relative paths"));
        }
    }

    readonly TestWorld world = new();

    public void Dispose() => world.Dispose();

    const string Item = "Claude/T/Lift.Item.Gbx";
    const string Part = "Claude/T/_Shared/Lift.Prefab.Gbx";
    const string Tex = "_Assets/Tex.Texture.Gbx";
    const string Dds = "_Assets/Image/t.dds";

    static readonly string MovedPart = FilePlacer.MovedName(Part);
    static readonly string MovedItem = FilePlacer.MovedName(Item);

    /// <summary>An item using a part in _Shared below it; the part uses a library texture above its own folder.</summary>
    void WriteUpwardCase()
    {
        world.Write(Item, TestGbx.Item(@"_Shared\Lift.Prefab.Gbx"));
        world.Write(Part, TestGbx.Dep(1, @"..\..\..\_Assets\Tex.Texture.Gbx"));
        world.Write(Tex, TestGbx.Dep(2, @"Image\t.dds"));
        world.Write(Dds, TestGbx.Dds(1));
    }

    [Fact]
    public void MovedName_keeps_both_extensions_of_Gbx_files()
    {
        Assert.Equal($"Tree_{GbxFileUtils.PathHash("A/Tree.Item.Gbx")}.Item.Gbx", FilePlacer.MovedName("A/Tree.Item.Gbx"));
        Assert.Equal($"Lift_{GbxFileUtils.PathHash("A/Lift.DynaObject.Gbx")}.DynaObject.Gbx", FilePlacer.MovedName("A/Lift.DynaObject.Gbx"));
        Assert.Equal($"t_{GbxFileUtils.PathHash("A/t.dds")}.dds", FilePlacer.MovedName("A/t.dds"));
    }

    [Fact]
    public void A_dependency_referencing_upward_moves_to_the_root_and_its_users_follow()
    {
        WriteUpwardCase();
        var output = world.Embed(world.Map(Item));

        var zip = TestWorld.Zip(output);
        Assert.Equal(new[] { Tex, Dds, MovedItem, MovedPart }.Order(StringComparer.OrdinalIgnoreCase), zip.Keys.Order(StringComparer.OrdinalIgnoreCase));
        // the part, now in the root, reaches the library texture straight down; the texture kept its place and refs
        Assert.Equal([@"_Assets\Tex.Texture.Gbx"], TestWorld.Refs(zip[MovedPart]));
        Assert.Equal([MovedPart], TestWorld.Refs(zip[MovedItem]));
        Assert.Equal([@"Image\t.dds"], TestWorld.Refs(zip[Tex]));
        Assert.Equal([MovedItem], TestWorld.PlacedIds(output));

        var table = world.Table(output);
        Assert.Equal(4, table.Count);
        Assert.Equal(Part, table[MovedPart].Original);
        Assert.Equal(Item, table[MovedItem].Original);
        Assert.Equal(Tex, table[Tex].Original);
        Assert.Equal(GbxFileUtils.Hash(world.Read(Part)), table[MovedPart].Hash);
    }

    [Fact]
    public void FilesOf_lists_the_item_first_then_its_files_planned_and_after_embedding()
    {
        WriteUpwardCase();
        var mapPath = world.Map(Item);

        var plan = world.Plan(mapPath);
        var files = plan.FilesOf(Assert.Single(plan.Items));
        Assert.Equal(MovedItem, files[0].Entry);
        Assert.Equal(new[] { Tex, Dds, MovedItem, MovedPart }.Order(StringComparer.OrdinalIgnoreCase), files.Select(f => f.Entry).Order(StringComparer.OrdinalIgnoreCase));
        Assert.All(files, f => Assert.Equal(MapFileState.WillAdd, f.State));
        Assert.Equal(Part, files.Single(f => f.Entry == MovedPart).Original);
        Assert.Null(files.Single(f => f.Entry == Tex).Original);
        Assert.Empty(plan.OtherFiles());

        var output = world.Embed(mapPath);
        var after = world.Plan(output);
        var embedded = after.FilesOf(Assert.Single(after.Items));
        Assert.Equal(4, embedded.Count);
        Assert.All(embedded, f => Assert.Equal(MapFileState.InMap, f.State));
        Assert.All(embedded, f => Assert.True(f.Size > 0));
        Assert.Empty(after.OtherFiles());
    }

    [Fact]
    public void An_item_whose_files_are_all_below_it_keeps_its_path()
    {
        world.Write(Item, TestGbx.Item(@"_Shared\Lift.Prefab.Gbx"));
        world.Write(Part, TestGbx.Dep(1, @"Img\a.dds"));
        world.Write("Claude/T/_Shared/Img/a.dds", TestGbx.Dds(1));

        var output = world.Embed(world.Map(Item));

        var zip = TestWorld.Zip(output);
        Assert.Equal(new[] { Item, Part, "Claude/T/_Shared/Img/a.dds" }.Order(StringComparer.OrdinalIgnoreCase), zip.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal([PathUtils.ToRef(Item)], TestWorld.PlacedIds(output));
        Assert.All(world.Table(output).Values, r => Assert.False(r.Moved));
    }

    [Fact]
    public void A_chain_of_two_moved_files_moves_both_and_files_below_them_stay()
    {
        // Item -> A -> B -> library texture. B points above its folder, so B moves; A then points at the root, so A
        // moves; and so does the item. A's own image (below A) keeps its path.
        const string a = "Claude/T/_Shared/A.Prefab.Gbx", b = "Claude/T/_Shared/Sub/B.Prefab.Gbx", img = "Claude/T/_Shared/Img/a.dds";
        world.Write(Item, TestGbx.Item(@"_Shared\A.Prefab.Gbx"));
        world.Write(a, TestGbx.Dep(1, @"Sub\B.Prefab.Gbx", @"Img\a.dds"));
        world.Write(b, TestGbx.Dep(2, @"..\..\..\..\_Assets\Tex.Texture.Gbx"));
        world.Write(img, TestGbx.Dds(1));
        world.Write(Tex, TestGbx.Dep(3, @"Image\t.dds"));
        world.Write(Dds, TestGbx.Dds(2));

        var output = world.Embed(world.Map(Item));

        var zip = TestWorld.Zip(output);
        string movedA = FilePlacer.MovedName(a), movedB = FilePlacer.MovedName(b);
        Assert.Equal(new[] { MovedItem, movedA, movedB, img, Tex, Dds }.Order(StringComparer.OrdinalIgnoreCase), zip.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal([movedB, PathUtils.ToRef(img)], TestWorld.Refs(zip[movedA]));
        Assert.Equal([@"_Assets\Tex.Texture.Gbx"], TestWorld.Refs(zip[movedB]));
        Assert.Equal([movedA], TestWorld.Refs(zip[MovedItem]));
        var table = world.Table(output);
        Assert.Equal(a, table[movedA].Original);
        Assert.Equal(b, table[movedB].Original);
        Assert.False(table[img].Moved);
    }

    [Fact]
    public void Two_items_share_one_moved_dependency()
    {
        const string item2 = "Claude/T/Other/Lift2.Item.Gbx";
        WriteUpwardCase();
        world.Write(item2, TestGbx.Item(@"..\_Shared\Lift.Prefab.Gbx"));

        var output = world.Embed(world.Map(Item, item2));

        var zip = TestWorld.Zip(output);
        var movedItem2 = FilePlacer.MovedName(item2);
        Assert.Equal(new[] { MovedItem, movedItem2, MovedPart, Tex, Dds }.Order(StringComparer.OrdinalIgnoreCase), zip.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal([MovedPart], TestWorld.Refs(zip[MovedItem]));
        Assert.Equal([MovedPart], TestWorld.Refs(zip[movedItem2]));
        Assert.Single(world.Table(output).Values, r => r.Original == Part);
    }

    [Fact]
    public void Embedding_again_reports_up_to_date()
    {
        WriteUpwardCase();
        var output = world.Embed(world.Map(Item));

        var plan = world.Plan(output);

        var item = Assert.Single(plan.Items);
        Assert.Equal(ItemState.UpToDate, item.State);
        Assert.False(plan.NeedsWork);
    }

    [Fact]
    public void A_changed_file_on_disk_makes_the_item_outdated()
    {
        WriteUpwardCase();
        var output = world.Embed(world.Map(Item));
        world.Write(Tex, TestGbx.Dep(99, @"Image\t.dds"));

        Assert.Equal(ItemState.WillUpdate, Assert.Single(world.Plan(output).Items).State);
        world.Embed(output);
        Assert.Equal(ItemState.UpToDate, Assert.Single(world.Plan(output).Items).State);
        Assert.Equal(GbxFileUtils.Hash(world.Read(Tex)), world.Table(output)[Tex].Hash);
    }

    /// <summary>
    /// What an editor save does: the extra files are dropped and the item's references become "ContentLoaded\Items\..."
    /// (the metadata stays). A zip entry the game added stays as it is.
    /// </summary>
    static void SimulateEditorSave(string mapPath, params string[] dropped)
    {
        var gbx = Gbx.Parse<CGameCtnChallenge>(mapPath);
        var entries = ZipUtils.Read(gbx.Node.EmbeddedZipData!)
            .Where(e => !dropped.Contains(PathUtils.ZipKey(e.Name), StringComparer.OrdinalIgnoreCase))
            .Select(e => PathUtils.IsItem(e.Name)
                ? e with { Data = GbxFileUtils.RewriteRefs(e.Data, TestWorld.Refs(e.Data).Select(r => @"ContentLoaded\Items\" + r).ToList()) }
                : e)
            .Append(new ZipUtils.Entry("Items/Foreign/Thing.dds", TestGbx.Dds(7), DateTime.Now))
            .ToList();
        gbx.Node.EmbeddedZipData = ZipUtils.Write(entries);
        gbx.Save(mapPath);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // keep the embedded version: missing files are rebuilt from disk at the place the table says
    public void After_an_editor_save_dropped_files_are_restored(bool overwriteFromDisk)
    {
        WriteUpwardCase();
        var output = world.Embed(world.Map(Item));
        var before = TestWorld.Zip(output);
        SimulateEditorSave(output, MovedPart, Dds);
        var options = new EmbedOptions { OverwriteFromDisk = overwriteFromDisk, ReplaceOriginal = true };

        var plan = world.Plan(output, options);
        Assert.Equal(ItemState.WillRestoreFiles, Assert.Single(plan.Items).State);
        world.Embed(output, options);

        var zip = TestWorld.Zip(output);
        Assert.Equal(before.Keys.Append("Foreign/Thing.dds").Order(StringComparer.OrdinalIgnoreCase), zip.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(TestGbx.Dds(7), zip["Foreign/Thing.dds"]);
        Assert.Equal([MovedPart], TestWorld.Refs(zip[MovedItem]));
        Assert.Equal([@"_Assets\Tex.Texture.Gbx"], TestWorld.Refs(zip[MovedPart]));
        Assert.Equal(TestGbx.Dds(1), zip[Dds]);
        Assert.False(world.Table(output).ContainsKey("Foreign/Thing.dds"));
        Assert.Equal(ItemState.UpToDate, Assert.Single(world.Plan(output, options).Items).State);
    }

    [Fact]
    public void Files_no_longer_used_are_removed_and_foreign_entries_stay()
    {
        WriteUpwardCase();
        var output = world.Embed(world.Map(Item));
        SimulateEditorSave(output);   // adds a foreign entry
        // the part no longer uses the library texture: it stays in _Shared, and with it the item stays put
        world.Write(Part, TestGbx.Dep(5, @"Img\a.dds"));
        world.Write("Claude/T/_Shared/Img/a.dds", TestGbx.Dds(3));

        world.Embed(output, new EmbedOptions { ReplaceOriginal = true });

        var zip = TestWorld.Zip(output);
        Assert.DoesNotContain(Tex, zip.Keys);
        Assert.DoesNotContain(Dds, zip.Keys);
        Assert.Contains("Foreign/Thing.dds", zip.Keys);
        // the item and part sat in the root before: they stay there (no churn in maps embedded earlier)
        Assert.Contains(MovedPart, zip.Keys);
        Assert.Equal([@"Claude\T\_Shared\Img\a.dds"], TestWorld.Refs(zip[MovedPart]));
    }

    [Fact]
    public void A_map_embedded_before_3_0_is_read_from_its_markers()
    {
        // what 2.x wrote: the item in the root with "[EmbedItems] Items\<original> #<hash>" in its Description, its
        // files at their own paths (only files that reference nothing above their folder)
        const string part = "Claude/T/_Shared/Lift.Prefab.Gbx", img = "Claude/T/_Shared/Img/a.dds";
        var itemOnDisk = TestGbx.Item(@"_Shared\Lift.Prefab.Gbx");
        world.Write(Item, itemOnDisk);
        world.Write(part, TestGbx.Dep(1, @"Img\a.dds"));
        world.Write(img, TestGbx.Dds(1));

        var marker = $"[EmbedItems] Items\\{PathUtils.ToRef(Item)} #{GbxFileUtils.Hash(itemOnDisk)}";
        var noRefs = GbxFileUtils.WithoutIcon(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Blender_Gate_Old2_Trigger.Item.Gbx")));
        var (marked, ident) = GbxFileUtils.SetDescription(noRefs, _ => marker);
        var embeddedItem = TestGbx.WithRefTable(marked, @"Claude\T\_Shared\Lift.Prefab.Gbx");

        var gbx = Gbx.Parse<CGameCtnChallenge>(world.Map());
        gbx.Node.PlaceAnchoredObject(new Ident(MovedItem, ident.Collection, ident.Author), new Vec3(500, 20, 500), default);
        gbx.Node.EmbeddedZipData = ZipUtils.Write([
            new ZipUtils.Entry("Items/" + MovedItem, embeddedItem, DateTime.Now),
            new ZipUtils.Entry("Items/" + part, world.Read(part), DateTime.Now),
            new ZipUtils.Entry("Items/" + img, world.Read(img), DateTime.Now),
        ]);
        var mapPath = Path.Combine(world.Root, "Maps", "Old.Map.Gbx");
        gbx.Save(mapPath);

        var table = world.Table(mapPath);
        Assert.Equal(Item, table[MovedItem].Original);
        Assert.Equal(GbxFileUtils.Hash(itemOnDisk), table[MovedItem].Hash);
        Assert.Equal("", table[part].Hash);
        Assert.Equal(img, table[img].Original);
        Assert.Equal(ItemState.UpToDate, Assert.Single(world.Plan(mapPath).Items).State);

        // embedding writes the table; nothing moves
        var output = world.Embed(mapPath, new EmbedOptions { ReembedAll = true });
        var map = Gbx.ParseNode<CGameCtnChallenge>(output);
        var stored = EmbedTable.Parse(map.ScriptMetadata?.GetText(EmbedTable.TraitName));
        Assert.NotNull(stored);
        Assert.Equal(new[] { MovedItem, part, img }.Order(StringComparer.OrdinalIgnoreCase), stored.Select(r => r.Entry).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(ItemState.UpToDate, Assert.Single(world.Plan(output).Items).State);

        // extraction puts the item back where it was, without the marker
        var target = Path.Combine(world.Root, "Extracted");
        var result = Extractor.Extract(mapPath, target, world.Tm, new ExtractOptions(), _ => { });
        Assert.Empty(result.Problems);
        var extracted = File.ReadAllBytes(Path.Combine(target, PathUtils.ToRef(Item)));
        // (its references aren't checked: taking the marker out re-saves the item through GBX.NET, which drops this
        // test item's references because no node uses them; real items keep theirs)
        Assert.Equal("", GbxFileUtils.ReadDescription(extracted) ?? "");
        Assert.Equal(world.Read(part), File.ReadAllBytes(Path.Combine(target, PathUtils.ToRef(part))));
    }

    [Fact]
    public void Extraction_rebuilds_the_original_tree()
    {
        WriteUpwardCase();
        var output = world.Embed(world.Map(Item));
        var zip = TestWorld.Zip(output);

        var target = Path.Combine(world.Root, "Extracted");
        var result = Extractor.Extract(output, target, world.Tm, new ExtractOptions(), _ => { });

        Assert.Empty(result.Problems);
        Assert.Equal(new[] { Item, Part, Tex, Dds }.Order(StringComparer.OrdinalIgnoreCase), result.Written.Order(StringComparer.OrdinalIgnoreCase));
        byte[] Extracted(string rel) => File.ReadAllBytes(Path.Combine(target, PathUtils.ToRef(rel)));
        // nothing moved: byte for byte as in the map (and here as on disk, these files need no cleaning)
        Assert.Equal(zip[Tex], Extracted(Tex));
        Assert.Equal(world.Read(Tex), Extracted(Tex));
        Assert.Equal(world.Read(Dds), Extracted(Dds));
        // moved: references back to what they were on disk
        Assert.Equal(TestWorld.Refs(world.Read(Part)), TestWorld.Refs(Extracted(Part)));
        Assert.Equal(TestWorld.Refs(world.Read(Item)), TestWorld.Refs(Extracted(Item)));
    }

    [Theory]
    [InlineData("Editor_Spike_Moving.Item.Gbx")]          // WebP icon
    [InlineData("Blender_Gate_Old2_Trigger.Item.Gbx")]    // raw icon
    public void KeepIcons_embeds_the_icon_and_extraction_returns_it(string fixture)
    {
        var disk = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture));
        world.Write(Item, disk);
        var map = world.Map(Item);

        Assert.False(GbxFileUtils.HasIcon(TestWorld.Zip(world.Embed(map))[Item]));   // default

        var output = world.Embed(map, new EmbedOptions { KeepIcons = true });
        var target = Path.Combine(world.Root, "Extracted");
        Extractor.Extract(output, target, world.Tm, new ExtractOptions(), _ => { });

        var before = Gbx.ParseNode<CGameItemModel>(new MemoryStream(disk));
        var after = Gbx.ParseNode<CGameItemModel>(Path.Combine(target, PathUtils.ToRef(Item)));
        Assert.Equal(before.IconWebP, after.IconWebP);
        Assert.Equal(before.Icon, after.Icon);
    }

    [Fact]
    public void KeepIcons_survives_moving_the_item_to_the_root_and_back()
    {
        var withIcon = TestGbx.WithRefTable(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Blender_Gate_Old2_Trigger.Item.Gbx")),
            @"..\..\_Assets\Tex.Texture.Gbx");
        world.Write(Item, withIcon);
        world.Write(Tex, TestGbx.Dep(1));

        var output = world.Embed(world.Map(Item), new EmbedOptions { KeepIcons = true });
        Assert.True(GbxFileUtils.HasIcon(TestWorld.Zip(output)[MovedItem]));

        var target = Path.Combine(world.Root, "Extracted");
        Extractor.Extract(output, target, world.Tm, new ExtractOptions(), _ => { });
        var extracted = File.ReadAllBytes(Path.Combine(target, PathUtils.ToRef(Item)));
        Assert.Equal(TestWorld.Refs(withIcon), TestWorld.Refs(extracted));
        Assert.Equal(Gbx.ParseHeaderNode<CGameItemModel>(new MemoryStream(withIcon)).Icon,
                     Gbx.ParseHeaderNode<CGameItemModel>(new MemoryStream(extracted)).Icon);
    }

    [Fact]
    public void KeepIcons_adds_the_icon_to_items_embedded_without_it()
    {
        world.Write(Item, File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Editor_Spike_Moving.Item.Gbx")));
        var output = world.Embed(world.Map(Item));
        var keep = new EmbedOptions { KeepIcons = true, ReplaceOriginal = true };

        Assert.Equal(ItemState.WillUpdate, Assert.Single(world.Plan(output, keep).Items).State);
        world.Embed(output, keep);

        Assert.True(GbxFileUtils.HasIcon(TestWorld.Zip(output)[Item]));
        Assert.Equal(ItemState.UpToDate, Assert.Single(world.Plan(output, keep).Items).State);
        // turning the option off again doesn't touch the map; re-embedding removes the icon
        Assert.False(world.Plan(output).NeedsWork);
        world.Embed(output, new EmbedOptions { ReembedAll = true, ReplaceOriginal = true });
        Assert.False(GbxFileUtils.HasIcon(TestWorld.Zip(output)[Item]));
    }

    [Fact]
    public void Files_reached_through_a_folder_link_are_embedded_once_and_the_link_comes_back_on_extract()
    {
        const string deep = "P/a/b/c/J.Item.Gbx", plain = "Q/K.Item.Gbx";
        world.Write(Tex, TestGbx.Dep(2, @"Image\t.dds"));
        world.Write(Dds, TestGbx.Dds(1));
        Assert.Null(FolderLink.CreateJunction(world.Tm.DiskPath("P/_Lib"), world.Tm.DiskPath("_Assets")));
        world.Write(deep, TestGbx.Item(@"..\..\..\_Lib\Tex.Texture.Gbx"));
        world.Write(plain, TestGbx.Item(@"..\_Assets\Tex.Texture.Gbx"));

        var output = world.Embed(world.Map(deep, plain));

        // one copy, under the real path; the link is remembered
        var zip = TestWorld.Zip(output);
        Assert.Equal(new[] { Tex, Dds, FilePlacer.MovedName(deep), FilePlacer.MovedName(plain) }.Order(StringComparer.OrdinalIgnoreCase),
            zip.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal([@"_Assets\Tex.Texture.Gbx"], TestWorld.Refs(zip[FilePlacer.MovedName(deep)]));
        var map = Gbx.ParseNode<CGameCtnChallenge>(output);
        Assert.Equal([new FolderLink("P/_Lib", "_Assets")], EmbedTable.ReadLinks(map));
        Assert.All(world.Plan(output).Items, i => Assert.Equal(ItemState.UpToDate, i.State));

        // extract: the link is made again and the deep item uses it like before
        var target = Path.Combine(world.Root, "Extracted");
        var result = Extractor.Extract(output, target, world.Tm, new ExtractOptions(), _ => { });
        Assert.Empty(result.Problems);
        Assert.True(FolderLink.PointsTo(Path.Combine(target, "P", "_Lib"), Path.Combine(target, "_Assets")));
        byte[] Extracted(string rel) => File.ReadAllBytes(Path.Combine(target, PathUtils.ToRef(rel)));
        Assert.Equal(TestWorld.Refs(world.Read(deep)), TestWorld.Refs(Extracted(deep)));
        Assert.Equal(TestWorld.Refs(world.Read(plain)), TestWorld.Refs(Extracted(plain)));
        Assert.True(File.Exists(Path.Combine(target, "P", "_Lib", "Tex.Texture.Gbx")));

        // extracting again over it: the existing link is reused, a real folder in its place is reported
        Assert.Empty(Extractor.Extract(output, target, world.Tm, new ExtractOptions(), _ => { }).Problems);
        var other = Path.Combine(world.Root, "Extracted2");
        Directory.CreateDirectory(Path.Combine(other, "P", "_Lib"));
        var blocked = Extractor.Extract(output, other, world.Tm, new ExtractOptions(), _ => { });
        Assert.Contains(blocked.Problems, p => p.Contains("already exists"));
        Assert.Equal([@"..\..\..\..\_Assets\Tex.Texture.Gbx"], TestWorld.Refs(File.ReadAllBytes(Path.Combine(other, PathUtils.ToRef(deep)))));
    }

    [Fact]
    public void A_reference_outside_the_Items_folder_still_fails()
    {
        world.Write(Item, TestGbx.Item(@"..\..\..\Outside.Texture.Gbx"));

        var item = Assert.Single(world.Plan(world.Map(Item)).Items);

        Assert.Equal(ItemState.CannotEmbed, item.State);
        Assert.Contains("outside the Items folder", item.Summary);
    }
}
