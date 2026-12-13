using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using OpenMega.Libretro;

namespace OpenMega.Tests;

public class PatcherTests
{
    private static readonly byte[] Game = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();

    [Fact]
    public void Ips_writes_records_and_runs_and_can_grow_the_game()
    {
        var p = new List<byte>("PATCH"u8.ToArray());
        p.AddRange([0, 0, 2, 0, 3, 0xAA, 0xBB, 0xCC]);   // 3 bytes at 2
        p.AddRange([0, 0, 10, 0, 0, 0, 4, 0x55]);        // run of 4 × 0x55 at 10
        p.AddRange([0, 0, 70, 0, 1, 0x99]);              // past the end: the game grows
        p.AddRange("EOF"u8.ToArray());
        var result = Patcher.Apply(Game, p.ToArray(), ".ips");

        Assert.Equal(71, result.Length);
        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC }, result[2..5]);
        Assert.Equal(new byte[] { 0x55, 0x55, 0x55, 0x55 }, result[10..14]);
        Assert.Equal(14, result[14]);
        Assert.Equal(0x99, result[70]);
        Assert.Equal(0, result[1] ^ 1); // untouched
    }

    [Fact]
    public void Bps_builds_the_target_and_checks_it()
    {
        var target = Game.ToArray();
        target[5] = 0xEE;
        target[6] = 0xEF;
        var p = new List<byte>("BPS1"u8.ToArray());
        Number(p, (ulong)Game.Length);
        Number(p, (ulong)target.Length);
        Number(p, 0);
        Number(p, (5 - 1) << 2 | 0);            // source read 5
        Number(p, (2 - 1) << 2 | 1);            // target read 2
        p.AddRange([0xEE, 0xEF]);
        Number(p, (ulong)(57 - 1) << 2 | 2);    // source copy 57 from offset 7
        Number(p, 7 << 1);
        AddCrcs(p, Game, target);

        Assert.Equal(target, Patcher.Apply(Game, p.ToArray(), ".bps"));
    }

    [Fact]
    public void Bps_for_another_game_is_refused()
    {
        var p = new List<byte>("BPS1"u8.ToArray());
        Number(p, 64); Number(p, 64); Number(p, 0);
        Number(p, (64 - 1) << 2 | 0);
        AddCrcs(p, Game, Enumerable.Repeat((byte)1, 64).ToArray()); // expects a different result
        Assert.Throws<InvalidDataException>(() => Patcher.Apply(Game, p.ToArray(), ".bps"));
    }

    [Fact]
    public void Ups_xors_the_changed_bytes()
    {
        var p = new List<byte>("UPS1"u8.ToArray());
        Number(p, 64); Number(p, 64);
        Number(p, 3);               // skip 3
        p.AddRange([0x0F, 0x00]);   // byte 3 ^= 0x0F, then the end of this run
        p.AddRange(new byte[12]);   // checksums (not checked)
        var result = Patcher.Apply(Game, p.ToArray(), ".ups");
        Assert.Equal(3 ^ 0x0F, result[3]);
        Assert.Equal(4, result[4]);
    }

    private static void AddCrcs(List<byte> p, byte[] source, byte[] target)
    {
        p.AddRange(BitConverter.GetBytes(Crc32.HashToUInt32(source)));
        p.AddRange(BitConverter.GetBytes(Crc32.HashToUInt32(target)));
        p.AddRange(BitConverter.GetBytes(Crc32.HashToUInt32(p.ToArray())));
    }

    /// <summary>The number encoding UPS and BPS use.</summary>
    private static void Number(List<byte> p, ulong data)
    {
        while (true)
        {
            var x = (byte)(data & 0x7f);
            data >>= 7;
            if (data == 0) { p.Add((byte)(0x80 | x)); break; }
            p.Add(x);
            data--;
        }
    }
}

public class StateFileTests
{
    private static readonly byte[] Core = Enumerable.Range(0, 5000).Select(i => (byte)(i * 7)).ToArray();

    [Fact]
    public void Plain_core_data_reads_as_is_and_writes_as_is()
    {
        var path = Path.Combine(Path.GetTempPath(), $"omega-state-{Guid.NewGuid():N}.state1");
        try
        {
            StateFiles.Write(path, Core);
            Assert.Equal(Core, File.ReadAllBytes(path));
            Assert.Equal(Core, StateFiles.Read(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void RetroArch_container_gives_the_core_data()
    {
        Assert.Equal(Core, StateFiles.Unwrap(Container(Core)));
    }

    [Fact]
    public void RetroArch_compressed_files_are_unpacked_chunk_by_chunk()
    {
        var inner = Container(Core);
        var file = new MemoryStream();
        file.Write("#RZIPv\u0001#"u8);
        Span<byte> head = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(head, 2048);
        BinaryPrimitives.WriteUInt64LittleEndian(head[4..], (ulong)inner.Length);
        file.Write(head);
        for (var i = 0; i < inner.Length; i += 2048)
        {
            var z = new MemoryStream();
            using (var zs = new ZLibStream(z, CompressionLevel.Fastest, true)) zs.Write(inner, i, Math.Min(2048, inner.Length - i));
            var len = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(len, (uint)z.Length);
            file.Write(len);
            file.Write(z.ToArray());
        }
        Assert.Equal(Core, StateFiles.Unwrap(StateFiles.Decompress(file.ToArray())));
    }

    private static byte[] Container(byte[] data)
    {
        var m = new MemoryStream();
        m.Write("RASTATE\u0001"u8);
        Block(m, "MEM ", data);
        Block(m, "END ", []);
        return m.ToArray();
    }

    private static void Block(MemoryStream m, string id, byte[] data)
    {
        m.Write(Encoding.ASCII.GetBytes(id));
        var len = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(len, (uint)data.Length);
        m.Write(len);
        m.Write(data);
        m.Write(new byte[(8 - data.Length % 8) % 8]);
    }
}
