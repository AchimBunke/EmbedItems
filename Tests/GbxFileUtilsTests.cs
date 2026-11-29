using EmbedItems.Core;
using GBX.NET;
using GBX.NET.Engines.GameData;
using GBX.NET.Engines.Plug;

namespace EmbedItems.Tests;

public class GbxFileUtilsTests
{
    static byte[] Fixture(string name)
    {
        GbxSetup.Init();
        return File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
    }

    [Theory]
    [InlineData("Editor_Spike_Moving.Item.Gbx")]          // WebP icon
    [InlineData("Blender_Gate_Old2_Trigger.Item.Gbx")]    // raw icon
    public void WithoutIcon_removes_the_icon_and_keeps_the_item(string fixture)
    {
        var bytes = Fixture(fixture);
        var before = Gbx.ParseNode<CGameItemModel>(new MemoryStream(bytes));
        Assert.True(before.Icon is not null || before.IconWebP is { Length: > 0 });

        var result = GbxFileUtils.WithoutIcon(bytes);

        var after = Gbx.ParseNode<CGameItemModel>(new MemoryStream(result));
        Assert.Null(after.Icon);
        Assert.True(after.IconWebP is null or { Length: 0 });
        Assert.True(result.Length < bytes.Length);
        // the author must never change (items with a changed author don't show in play mode)
        Assert.Equal(before.Ident, after.Ident);
        Assert.Equal(before.Description, after.Description);
        Assert.Equal(before.EntityModel?.GetType(), after.EntityModel?.GetType());
    }

    [Fact]
    public void WithoutIcon_leaves_items_without_icon_and_other_files_alone()
    {
        var noIcon = GbxFileUtils.WithoutIcon(Fixture("Editor_Spike_Moving.Item.Gbx"));
        Assert.Same(noIcon, GbxFileUtils.WithoutIcon(noIcon));

        byte[] dds = [(byte)'D', (byte)'D', (byte)'S', (byte)' ', 1, 2, 3];
        Assert.Same(dds, GbxFileUtils.WithoutIcon(dds));
    }

    static byte[] CompressedGbx()
    {
        GbxSetup.Init();
        var gbx = new Gbx<CPlugMaterialUserInst>(new CPlugMaterialUserInst { Link = "Stadium\\Media\\Material\\PlatformTech" })
        {
            BodyCompression = GbxCompression.Compressed,
        };
        var ms = new MemoryStream();
        gbx.Save(ms);
        return ms.ToArray();
    }

    static byte[] Resave(byte[] bytes)
    {
        var gbx = Gbx.Parse(new MemoryStream(bytes));
        gbx.BodyCompression = GbxCompression.Uncompressed;
        var ms = new MemoryStream();
        gbx.Save(ms);
        return ms.ToArray();
    }

    [Fact]
    public void Uncompressed_stores_the_body_uncompressed_and_keeps_the_content()
    {
        var compressed = CompressedGbx();
        Assert.Equal((byte)'C', compressed[7]);

        var result = GbxFileUtils.Uncompressed(compressed);

        Assert.Equal((byte)'U', result[7]);
        // same content: both re-save to a file of the same size. Not byte for byte: GBX.NET writes a fresh timestamp
        // and a 32-byte value into this material's chunk on every save.
        Assert.IsType<CPlugMaterialUserInst>(Gbx.ParseNode(new MemoryStream(result)));
        Assert.Equal(Resave(compressed).Length, Resave(result).Length);
    }

    [Fact]
    public void Uncompressed_is_stable_so_unchanged_files_are_recognized()
    {
        var compressed = CompressedGbx();
        Assert.Equal(GbxFileUtils.Uncompressed(compressed), GbxFileUtils.Uncompressed(compressed));
    }

    [Fact]
    public void Uncompressed_leaves_other_files_alone()
    {
        byte[] dds = [(byte)'D', (byte)'D', (byte)'S', (byte)' ', 1, 2, 3, 4, 5];
        Assert.Same(dds, GbxFileUtils.Uncompressed(dds));

        var uncompressed = GbxFileUtils.Uncompressed(CompressedGbx());
        Assert.Same(uncompressed, GbxFileUtils.Uncompressed(uncompressed));
    }
}
