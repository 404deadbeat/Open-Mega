using System.IO.Hashing;

namespace OpenMega.Libretro;

/// <summary>
/// Applies a patch (a translation or hack) to a game in memory; the game file itself is never changed.
/// IPS, UPS and BPS, the three kinds RetroArch applies.
/// </summary>
public static class Patcher
{
    public static byte[] Apply(byte[] game, string patchPath) => Apply(game, File.ReadAllBytes(patchPath), Path.GetExtension(patchPath));

    public static byte[] Apply(byte[] game, byte[] patch, string extension) => extension.ToLowerInvariant() switch
    {
        ".ips" => Ips(game, patch),
        ".ups" => Ups(game, patch),
        ".bps" => Bps(game, patch),
        _ => throw new InvalidDataException($"O-Mega can't apply {extension} patches."),
    };

    /// <summary>IPS: "PATCH", then records (offset: 3 bytes, size: 2; size 0 = a run of one byte), "EOF".</summary>
    public static byte[] Ips(byte[] game, byte[] p)
    {
        if (p.Length < 8 || p[0] != 'P' || p[1] != 'A' || p[2] != 'T' || p[3] != 'C' || p[4] != 'H')
            throw new InvalidDataException("Not an IPS patch.");
        var output = new List<byte>(game);
        var pos = 5;
        while (pos + 3 <= p.Length)
        {
            if (p[pos] == 'E' && p[pos + 1] == 'O' && p[pos + 2] == 'F')
            {
                pos += 3;
                // Some patches end with a new size (truncation).
                if (pos + 3 <= p.Length)
                {
                    var size = p[pos] << 16 | p[pos + 1] << 8 | p[pos + 2];
                    if (size < output.Count) output.RemoveRange(size, output.Count - size);
                }
                break;
            }
            var offset = p[pos] << 16 | p[pos + 1] << 8 | p[pos + 2];
            var length = p[pos + 3] << 8 | p[pos + 4];
            pos += 5;
            if (length == 0)
            {
                var run = p[pos] << 8 | p[pos + 1];
                var value = p[pos + 2];
                pos += 3;
                Write(output, offset, run, _ => value);
            }
            else
            {
                var start = pos;
                Write(output, offset, length, i => p[start + i]);
                pos += length;
            }
        }
        return output.ToArray();
    }

    private static void Write(List<byte> output, int offset, int count, Func<int, byte> value)
    {
        while (output.Count < offset + count) output.Add(0);
        for (var i = 0; i < count; i++) output[offset + i] = value(i);
    }

    /// <summary>UPS: "UPS1", sizes, then (skip, XOR bytes up to a 0) pairs; checksums at the end.</summary>
    public static byte[] Ups(byte[] game, byte[] p)
    {
        if (p.Length < 18 || p[0] != 'U' || p[1] != 'P' || p[2] != 'S' || p[3] != '1') throw new InvalidDataException("Not a UPS patch.");
        var pos = 4;
        var inSize = (long)Number(p, ref pos);
        var outSize = (long)Number(p, ref pos);
        // The patch works both ways: if this game is the "after", it gives the "before".
        if (game.Length != inSize && game.Length == outSize) (inSize, outSize) = (outSize, inSize);
        var output = new byte[outSize];
        Array.Copy(game, output, Math.Min(game.Length, output.Length));
        var o = 0L;
        while (pos < p.Length - 12)
        {
            o += (long)Number(p, ref pos);
            while (pos < p.Length - 12)
            {
                var x = p[pos++];
                if (o < output.Length) output[o] = (byte)((o < game.Length ? game[o] : 0) ^ x);
                o++;
                if (x == 0) break;
            }
        }
        return output;
    }

    /// <summary>BPS: "BPS1", sizes, metadata, then copy/read commands; checksums at the end.</summary>
    public static byte[] Bps(byte[] game, byte[] p)
    {
        if (p.Length < 19 || p[0] != 'B' || p[1] != 'P' || p[2] != 'S' || p[3] != '1') throw new InvalidDataException("Not a BPS patch.");
        var pos = 4;
        Number(p, ref pos); // source size
        var target = new byte[(long)Number(p, ref pos)];
        var metadata = (int)Number(p, ref pos);
        pos += metadata; // (not "pos += Number(ref pos)": that adds to pos as it was before the number)
        long o = 0, sourceRel = 0, targetRel = 0;
        var end = p.Length - 12;
        while (pos < end)
        {
            var data = Number(p, ref pos);
            var length = (long)(data >> 2) + 1;
            switch (data & 3)
            {
                case 0: // source read
                    for (; length > 0; length--, o++) target[o] = o < game.Length ? game[o] : (byte)0;
                    break;
                case 1: // target read
                    for (; length > 0; length--) target[o++] = p[pos++];
                    break;
                case 2: // source copy
                {
                    var d = Number(p, ref pos);
                    sourceRel += ((d & 1) != 0 ? -1 : 1) * (long)(d >> 1);
                    for (; length > 0; length--) target[o++] = game[sourceRel++];
                    break;
                }
                default: // target copy
                {
                    var d = Number(p, ref pos);
                    targetRel += ((d & 1) != 0 ? -1 : 1) * (long)(d >> 1);
                    for (; length > 0; length--) target[o++] = target[targetRel++];
                    break;
                }
            }
        }
        // Wrong game for this patch: say so instead of running a broken game.
        var want = BitConverter.ToUInt32(p, p.Length - 8);
        if (Crc32.HashToUInt32(target) != want)
            throw new InvalidDataException("This patch is for a different version of the game.");
        return target;
    }

    /// <summary>The variable-length numbers UPS and BPS use.</summary>
    private static ulong Number(byte[] p, ref int pos)
    {
        ulong data = 0, shift = 1;
        while (true)
        {
            var x = p[pos++];
            data += (ulong)(x & 0x7f) * shift;
            if ((x & 0x80) != 0) break;
            shift <<= 7;
            data += shift;
        }
        return data;
    }
}
