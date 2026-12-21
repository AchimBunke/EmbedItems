using System.Text;
using EmbedItems.Core;
using GBX.NET;
using GBX.NET.Engines.Game;

namespace EmbedItems.Tests;

/// <summary>A throwaway Trackmania folder (Items\ + Maps\) in the temp folder, with helpers to fill it.</summary>
sealed class TestWorld : IDisposable
{
    public string Root { get; }
    public TrackmaniaFolder Tm { get; }

    public TestWorld()
    {
        GbxSetup.Init();
        Root = Path.Combine(Path.GetTempPath(), "EmbedItemsTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Root, "Items"));
        Directory.CreateDirectory(Path.Combine(Root, "Maps"));
        Tm = new TrackmaniaFolder(Root);
    }

    public void Write(string rel, byte[] bytes)
    {
        var path = Tm.DiskPath(rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    public byte[] Read(string rel) => File.ReadAllBytes(Tm.DiskPath(rel));

    /// <summary>A map (from the empty fixture map) with one object per item path.</summary>
    public string Map(params string[] placedItems)
    {
        var gbx = Gbx.Parse<CGameCtnChallenge>(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Empty.Map.Gbx"));
        int x = 0;
        foreach (var item in placedItems)
            gbx.Node.PlaceAnchoredObject(new Ident(PathUtils.ToRef(item), new Id(26), "SomeoneElse"), new Vec3(500 + 32 * x++, 20, 500), default);
        var path = Path.Combine(Root, "Maps", "Test.Map.Gbx");
        gbx.Save(path);
        return path;
    }

    public string Embed(string mapPath, EmbedOptions? options = null) =>
        Embedder.EmbedFile(mapPath, Tm, options ?? new EmbedOptions(), _ => { }) ?? throw new InvalidOperationException("nothing embedded");

    public MapPlan Plan(string mapPath, EmbedOptions? options = null) => MapPlanner.Plan(mapPath, Tm, options ?? new EmbedOptions());

    public static Dictionary<string, byte[]> Zip(string mapPath) => MapPlanner.ReadZip(Gbx.ParseNode<CGameCtnChallenge>(mapPath));

    public Dictionary<string, EmbedTable.Row> Table(string mapPath)
    {
        var map = Gbx.ParseNode<CGameCtnChallenge>(mapPath);
        return EmbedTable.Read(map, MapPlanner.ReadZip(map), Tm);
    }

    public static List<string> PlacedIds(string mapPath) =>
        Gbx.ParseNode<CGameCtnChallenge>(mapPath).AnchoredObjects!.Select(o => o.ItemModel.Id).Where(PathUtils.IsItem).ToList();   // the fixture map has a stock podium

    public static List<string> Refs(byte[] gbx) => GbxFileUtils.ReadRefs(gbx).Select(r => r.FilePath).ToList();

    public void Dispose()
    {
        try
        {
            // folder links first (alone: deleting through one would empty its target)
            foreach (var dir in Directory.EnumerateDirectories(Root, "*", SearchOption.AllDirectories).Where(d => new DirectoryInfo(d).LinkTarget is not null).ToList())
                Directory.Delete(dir);
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException) { }   // a leftover temp folder is harmless
    }
}

/// <summary>
/// Small Gbx files with a given reference table, built by hand: GBX.NET only writes references it gets from a node
/// graph, and the planner only needs the header, the reference table and (for items) the ident.
/// </summary>
static class TestGbx
{
    /// <summary>A dependency file (class id of CPlugBitmap, dummy body) with these references. tag changes the content.</summary>
    public static byte[] Dep(byte tag, params string[] refs)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write("GBX"u8);
        w.Write((short)6);
        w.Write("BUUR"u8);        // binary, header/ref table/body uncompressed, with ref table
        w.Write(0x09011000u);     // CPlugBitmap
        w.Write(0);               // no user data
        w.Write(1 + refs.Length); // node count
        w.Write(RefTable(1, refs));
        w.Write([tag, 0xFA, 0xCA, 0xDE]);
        return ms.ToArray();
    }

    /// <summary>A real item (fixture without references) with this reference table spliced in.</summary>
    public static byte[] Item(params string[] refs)
    {
        // without its icon first: removing the icon re-saves the item through GBX.NET, which would drop references
        // that aren't backed by nodes (Embedder removes icons)
        var fixture = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Blender_Gate_Old2_Trigger.Item.Gbx"));
        return WithRefTable(GbxFileUtils.WithoutIcon(fixture), refs);
    }

    public static byte[] WithRefTable(byte[] gbx, params string[] refs)
    {
        // "GBX" u16 version, 4 format bytes, u32 class id, u32 user data size, user data, u32 node count, ref table
        int userSize = BitConverter.ToInt32(gbx, 13);
        int numNodesAt = 17 + userSize;
        int numNodes = BitConverter.ToInt32(gbx, numNodesAt);
        if (BitConverter.ToInt32(gbx, numNodesAt + 4) != 0) throw new InvalidOperationException("already has references");
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(gbx, 0, numNodesAt);
        w.Write(numNodes + refs.Length);
        w.Write(RefTable(numNodes, refs));
        w.Write(gbx, numNodesAt + 8, gbx.Length - numNodesAt - 8);
        return ms.ToArray();
    }

    public static byte[] Dds(byte tag) => [(byte)'D', (byte)'D', (byte)'S', (byte)' ', tag, 1, 2, 3];

    static byte[] RefTable(int firstNodeIndex, IReadOnlyList<string> refs)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(refs.Count);
        if (refs.Count == 0) return ms.ToArray();
        w.Write(0);   // ancestor level
        w.Write(0);   // no sub folders
        for (int i = 0; i < refs.Count; i++)
        {
            w.Write(1);   // flags: a file name follows
            var name = Encoding.UTF8.GetBytes(refs[i]);
            w.Write(name.Length);
            w.Write(name);
            w.Write(firstNodeIndex + i);
            w.Write(0);   // useFile
            w.Write(0);   // folder index: none
        }
        return ms.ToArray();
    }
}
