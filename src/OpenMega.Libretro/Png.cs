using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;

namespace OpenMega.Libretro;

/// <summary>Writes BGRA pixels as a PNG file (for tests and screenshots, no window needed).</summary>
public static class Png
{
    public static void Save(string path, int[] bgra, int width, int height)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + width * 4];
            for (var y = 0; y < height; y++)
            {
                row[0] = 0; // no filter
                for (var x = 0; x < width; x++)
                {
                    var p = bgra[y * width + x];
                    row[1 + x * 4] = (byte)(p >> 16);     // R
                    row[2 + x * 4] = (byte)(p >> 8);      // G
                    row[3 + x * 4] = (byte)p;             // B
                    row[4 + x * 4] = (byte)(p >> 24);     // A
                }
                z.Write(row);
            }
        }

        using var f = File.Create(path);
        f.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bits per channel
        header[9] = 6; // RGBA
        Chunk(f, "IHDR", header);
        Chunk(f, "IDAT", raw.ToArray());
        Chunk(f, "IEND", []);
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> four = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(four, data.Length);
        s.Write(four);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        var crc = new Crc32();
        crc.Append(typeBytes);
        crc.Append(data);
        BinaryPrimitives.WriteUInt32BigEndian(four, crc.GetCurrentHashAsUInt32());
        s.Write(four);
    }
}
