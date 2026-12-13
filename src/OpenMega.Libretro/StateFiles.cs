using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace OpenMega.Libretro;

/// <summary>
/// Save-state files shared with RetroArch. Reads all three kinds RetroArch writes:
/// compressed ("#RZIPv\x01#": zlib in chunks), its container ("RASTATE": the core's data in a "MEM " block),
/// and the core's data on its own. Writes the core's data on its own, which RetroArch loads too.
/// </summary>
public static class StateFiles
{
    private static readonly byte[] Rzip = "#RZIPv\u0001#"u8.ToArray();
    private static readonly byte[] Container = "RASTATE"u8.ToArray();

    /// <summary>The core's own state data from a file RetroArch or O-Mega wrote.</summary>
    public static byte[] Read(string path) => Unwrap(Decompress(File.ReadAllBytes(path)));

    public static void Write(string path, byte[] state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".writing";
        File.WriteAllBytes(temp, state);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>RZIP: 8-byte header, chunk size (uint32), total size (uint64), then [uint32 length + zlib data]…</summary>
    public static byte[] Decompress(byte[] file)
    {
        if (file.Length < 20 || !file.AsSpan(0, 8).SequenceEqual(Rzip)) return file;
        var total = (long)BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(12));
        var output = new MemoryStream((int)Math.Min(total, int.MaxValue));
        var pos = 20;
        while (pos + 4 <= file.Length && output.Length < total)
        {
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(pos));
            pos += 4;
            if (size <= 0 || pos + size > file.Length) break;
            using var z = new ZLibStream(new MemoryStream(file, pos, size), CompressionMode.Decompress);
            z.CopyTo(output);
            pos += size;
        }
        return output.ToArray();
    }

    /// <summary>RASTATE: "RASTATE" + version, then blocks (4-letter id, uint32 size, data, padded to 8 bytes).</summary>
    public static byte[] Unwrap(byte[] data)
    {
        if (data.Length < 16 || !data.AsSpan(0, 7).SequenceEqual(Container)) return data;
        var pos = 8;
        while (pos + 8 <= data.Length)
        {
            var id = Encoding.ASCII.GetString(data, pos, 4);
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 4));
            pos += 8;
            if (size < 0 || pos + size > data.Length) break;
            if (id == "MEM ") return data.AsSpan(pos, size).ToArray();
            if (id == "END ") break;
            pos += (size + 7) & ~7;
        }
        return data;
    }
}
