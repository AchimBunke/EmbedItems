using System.IO.Compression;
using EmbedItems.Core;

namespace EmbedItems.Tests;

public class ZipUtilsTests
{
    static readonly DateTime Time = new(2026, 11, 29, 13, 45, 30);

    static byte[] Compressible(int size) => Enumerable.Range(0, size).Select(i => (byte)(i % 17 * 3)).ToArray();

    static byte[] Random(int size)
    {
        var b = new byte[size];
        new Random(1).NextBytes(b);
        return b;
    }

    [Fact]
    public void Written_zip_reads_back_with_ZipArchive()
    {
        var entries = new List<ZipUtils.Entry>
        {
            new("Items/Tree_1234.Item.Gbx", Compressible(50_000), Time),
            new("Items/_Assets/Tex.dds", Random(3000), Time),          // incompressible
            new("Items/Leer.txt", [], Time),
            new("Items/Ümlaut/Bäume.Item.Gbx", Compressible(100), Time),   // UTF-8 name
        };

        var zip = ZipUtils.Write(entries);

        using var archive = new ZipArchive(new MemoryStream(zip));
        Assert.Equal(entries.Count, archive.Entries.Count);
        foreach (var expected in entries)
        {
            var e = archive.GetEntry(expected.Name);
            Assert.NotNull(e);
            using var s = e.Open();
            var ms = new MemoryStream();
            s.CopyTo(ms);
            Assert.Equal(expected.Data, ms.ToArray());
            Assert.Equal(Time, e.LastWriteTime.DateTime);
        }
    }

    [Fact]
    public void Read_returns_what_Write_wrote()
    {
        var entries = new List<ZipUtils.Entry> { new("Items/A.Item.Gbx", Compressible(1000), Time), new("Items/B/C.dds", Random(500), Time) };
        var back = ZipUtils.Read(ZipUtils.Write(entries));
        Assert.Equal(entries.Select(e => e.Name), back.Select(e => e.Name));
        Assert.Equal(entries.Select(e => e.Data), back.Select(e => e.Data));
    }

    [Fact]
    public void Every_entry_is_Deflate_even_when_incompressible()
    {
        // the game can't read stored entries (in-game test), so random data must not fall back to "stored"
        var entries = new List<ZipUtils.Entry> { new("a", Compressible(5000), Time), new("b", Random(800), Time), new("c", [], Time) };
        var zip = ZipUtils.Write(entries);

        // walk the local file headers: method at +8, compressed size at +18, name length at +26, extra length at +28
        int pos = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            Assert.Equal(0x04034b50u, BitConverter.ToUInt32(zip, pos));
            Assert.Equal(8, BitConverter.ToUInt16(zip, pos + 8));
            pos += 30 + BitConverter.ToUInt16(zip, pos + 26) + BitConverter.ToUInt16(zip, pos + 28) + (int)BitConverter.ToUInt32(zip, pos + 18);
        }
    }

    [Fact]
    public void Read_of_a_map_without_zip_is_empty()
    {
        Assert.Empty(ZipUtils.Read([]));
    }

    [Fact]
    public void Never_bigger_than_DotNet_SmallestSize()
    {
        var entries = new List<ZipUtils.Entry> { new("a", Compressible(200_000), Time), new("b", Random(10_000), Time), new("c", Compressible(10), Time) };

        var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var e in entries)
            {
                var entry = archive.CreateEntry(e.Name, CompressionLevel.SmallestSize);
                entry.LastWriteTime = Time;
                using var s = entry.Open();
                s.Write(e.Data);
            }

        Assert.True(ZipUtils.Write(entries).Length <= ms.Length);
    }
}
