using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using LibDeflate;
using System.IO.Hashing;

namespace EmbedItems.Core;

/// <summary>
/// Writes the map's embedded zip, every file Deflate compressed with the smaller of libdeflate level 12 and .NET's
/// SmallestSize (libdeflate is about 5% smaller on item files, but not for every file). ZipArchive can't take
/// already compressed data, hence this small writer.
/// Trackmania only reads Deflate entries (in-game tests): with LZMA entries the items are missing, and stored
/// (uncompressed) entries crash the game or the items are missing, even when written by ZipArchive.
/// </summary>
public static class ZipUtils
{
    public record Entry(string Name, byte[] Data, DateTime LastWrite);

    const ushort Deflate = 8;

    /// <summary>All file entries of a zip (folders skipped), with their content. Empty for no data (map without zip).</summary>
    public static List<Entry> Read(byte[] zip)
    {
        var entries = new List<Entry>();
        if (zip.Length == 0) return entries;
        using var archive = new ZipArchive(new MemoryStream(zip));
        foreach (var e in archive.Entries)
        {
            if (e.FullName.EndsWith('/')) continue;
            using var s = e.Open();
            var ms = new MemoryStream();
            s.CopyTo(ms);
            entries.Add(new Entry(e.FullName, ms.ToArray(), e.LastWriteTime.DateTime));
        }
        return entries;
    }

    /// <summary>A zip with the given entries.</summary>
    public static byte[] Write(IEnumerable<Entry> entries)
    {
        var output = new MemoryStream();
        var central = new MemoryStream();
        int count = 0;
        using var libDeflate = new DeflateCompressor(12);   // 12 = libdeflate's strongest level

        foreach (var entry in entries)
        {
            var data = SmallestDeflate(entry.Data, libDeflate);
            var name = Encoding.UTF8.GetBytes(entry.Name);
            bool ascii = name.Length == entry.Name.Length;
            ushort flags = ascii ? (ushort)0 : (ushort)0x0800;   // bit 11: name is UTF-8
            uint crc = Crc32.HashToUInt32(entry.Data);
            var (time, date) = DosTime(entry.LastWrite);
            uint offset = checked((uint)output.Position);

            // local file header
            var h = new byte[30];
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(0), 0x04034b50);
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(4), 20);   // version needed: 2.0 (Deflate)
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(6), flags);
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(8), Deflate);
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(10), time);
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(12), date);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(14), crc);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(18), (uint)data.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(22), (uint)entry.Data.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(26), (ushort)name.Length);
            output.Write(h);
            output.Write(name);
            output.Write(data);

            // central directory record: same fields plus the offset of the local header
            var c = new byte[46];
            BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(0), 0x02014b50);
            BinaryPrimitives.WriteUInt16LittleEndian(c.AsSpan(4), 20);   // version made by
            h.AsSpan(4, 26).CopyTo(c.AsSpan(6));                          // version needed .. name length
            BinaryPrimitives.WriteUInt32LittleEndian(c.AsSpan(42), offset);
            central.Write(c);
            central.Write(name);
            count++;
        }

        uint centralOffset = checked((uint)output.Position);
        central.Position = 0;
        central.CopyTo(output);

        // end of central directory
        var end = new byte[22];
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(0), 0x06054b50);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(8), checked((ushort)count));
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(10), (ushort)count);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(12), (uint)central.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(16), centralOffset);
        output.Write(end);
        return output.ToArray();
    }

    /// <summary>Deflate data, always: even when it doesn't shrink the file, because the game can't read stored entries.</summary>
    static byte[] SmallestDeflate(byte[] data, DeflateCompressor libDeflate)
    {
        var ms = new MemoryStream();
        using (var deflate = new DeflateStream(ms, CompressionLevel.SmallestSize, leaveOpen: true)) deflate.Write(data);
        var best = ms.ToArray();

        var buffer = new byte[libDeflate.GetBound(data.Length)];
        int length = libDeflate.Compress(data, buffer);
        if (length > 0 && length < best.Length) best = buffer[..length];
        return best;
    }

    /// <summary>MS-DOS time and date as zip stores them (2-second resolution, years 1980-2107).</summary>
    static (ushort Time, ushort Date) DosTime(DateTime t)
    {
        if (t.Year < 1980) t = new DateTime(1980, 1, 1);
        if (t.Year > 2107) t = new DateTime(2107, 12, 31, 23, 59, 58);
        return ((ushort)((t.Hour << 11) | (t.Minute << 5) | (t.Second / 2)),
                (ushort)(((t.Year - 1980) << 9) | (t.Month << 5) | t.Day));
    }
}
