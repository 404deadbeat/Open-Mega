using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace OpenMega.Hardware;

/// <summary>One track from the disc's table of contents.</summary>
public sealed record DiscTrack(int Number, bool IsData, int StartLba);

/// <summary>The disc's layout: its tracks, and where the last one ends (the lead-out).</summary>
public sealed record DiscLayout(IReadOnlyList<DiscTrack> Tracks, int LeadOutLba)
{
    public long TotalBytes => (long)LeadOutLba * DiscReader.RawSectorSize;
}

/// <summary>
/// Copies a game disc in a PC drive to a .bin/.cue image, the form emulators play.
/// Read-only: it uses Windows' standard CD functions (read the table of contents,
/// read raw 2352-byte sectors) and never writes to the drive.
/// </summary>
[SupportedOSPlatform("windows")]
public static unsafe partial class DiscReader
{
    public const int RawSectorSize = 2352;
    private const uint IoctlCdromReadToc = 0x00024000;
    private const uint IoctlCdromRawRead = 0x0002403E;
    private const int SectorsPerRead = 26; // under the 64 KB most USB drives allow per read
    [ThreadStatic] private static int _lastError;

    // TRACK_MODE_TYPE
    private const int YellowMode2 = 0, XaForm2 = 1, Cdda = 2, RawWithSubCode = 5;

    /// <summary>Reads the table of contents of the disc in a drive ("J:" or "J:\").</summary>
    public static DiscLayout ReadLayout(string drive)
    {
        using var h = Open(drive);
        return ReadLayout(h);
    }

    /// <summary>
    /// Copies the whole disc into <paramref name="binPath"/> and writes a .cue next to it
    /// (same name). Reports (bytes done, bytes total). Returns the layout and the CRC-32 of each track.
    /// </summary>
    public static (DiscLayout Layout, uint[] TrackCrcs, uint WholeCrc) Copy(
        string drive, string binPath, Action<long, long>? progress, CancellationToken ct)
    {
        using var h = Open(drive);
        var layout = ReadLayout(h);
        var crcs = new uint[layout.Tracks.Count];
        var whole = Crc32.Start;
        var buffer = new byte[SectorsPerRead * RawSectorSize];
        var tmp = binPath + ".part";

        using (var output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        {
            for (var t = 0; t < layout.Tracks.Count; t++)
            {
                var track = layout.Tracks[t];
                var end = t + 1 < layout.Tracks.Count ? layout.Tracks[t + 1].StartLba : layout.LeadOutLba;
                var crc = Crc32.Start;
                for (var lba = track.StartLba; lba < end; lba += SectorsPerRead)
                {
                    ct.ThrowIfCancellationRequested();
                    var count = Math.Min(SectorsPerRead, end - lba);
                    ReadSectors(h, lba, count, track.IsData, buffer);
                    var span = buffer.AsSpan(0, count * RawSectorSize);
                    output.Write(span);
                    crc = Crc32.Update(crc, span);
                    whole = Crc32.Update(whole, span);
                    progress?.Invoke((long)(lba + count) * RawSectorSize, layout.TotalBytes);
                }
                crcs[t] = Crc32.Finish(crc);
            }
        }

        File.Move(tmp, binPath, overwrite: true);
        File.WriteAllText(Path.ChangeExtension(binPath, ".cue"), Cue(Path.GetFileName(binPath), layout));
        return (layout, crcs, Crc32.Finish(whole));
    }

    /// <summary>A cue sheet for one .bin holding every track.</summary>
    public static string Cue(string binName, DiscLayout layout)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"FILE \"{binName}\" BINARY\r\n");
        foreach (var t in layout.Tracks)
        {
            sb.Append($"  TRACK {t.Number:00} {(t.IsData ? "MODE2/2352" : "AUDIO")}\r\n");
            var f = t.StartLba;
            sb.Append($"    INDEX 01 {f / 75 / 60:00}:{f / 75 % 60:00}:{f % 75:00}\r\n");
        }
        return sb.ToString();
    }

    private static SafeFileHandle Open(string drive)
    {
        var letter = drive.TrimEnd('\\', '/');
        return File.OpenHandle($@"\\.\{letter}", FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    }

    private static DiscLayout ReadLayout(SafeFileHandle h)
    {
        var toc = new byte[4 + 100 * 8];
        fixed (byte* p = toc)
            if (!DeviceIoControl(h, IoctlCdromReadToc, null, 0, p, toc.Length, out _, 0))
                throw new IOException("The drive didn't report the disc's contents. Is a disc in it?", Marshal.GetLastPInvokeError());

        int first = toc[2], last = toc[3];
        if (last < first) throw new IOException("The disc has no tracks.");
        var tracks = new List<DiscTrack>();
        var leadOut = 0;
        for (var i = 0; i <= last - first + 1; i++)
        {
            var e = 4 + i * 8;
            var control = toc[e + 1] & 0x0F;
            var number = toc[e + 2];
            var lba = (toc[e + 5] * 60 + toc[e + 6]) * 75 + toc[e + 7] - 150;
            if (number == 0xAA) { leadOut = lba; break; }
            tracks.Add(new DiscTrack(number, (control & 0x04) != 0, lba));
        }
        if (leadOut <= 0 || tracks.Count == 0) throw new IOException("The disc's table of contents is incomplete.");
        return new DiscLayout(tracks, leadOut);
    }

    /// <summary>
    /// Reads raw sectors. A read that fails (often the last sectors before a data/audio
    /// change) is retried one sector at a time, in a second mode if needed.
    /// </summary>
    private static void ReadSectors(SafeFileHandle h, int lba, int count, bool data, byte[] buffer)
    {
        // "Yellow Mode 2" returns the whole 2352-byte sector for PlayStation discs on every drive tried;
        // some drives refuse XA reads unless the drive is already in that mode.
        if (TryRaw(h, lba, count, data ? YellowMode2 : Cdda, buffer, 0)) return;
        var one = new byte[RawSectorSize + 96];
        for (var i = 0; i < count; i++)
        {
            var ok = false;
            for (var attempt = 0; attempt < 3 && !ok; attempt++)
            {
                if (TryRaw(h, lba + i, 1, data ? YellowMode2 : Cdda, buffer, i * RawSectorSize)
                    || (data && TryRaw(h, lba + i, 1, XaForm2, buffer, i * RawSectorSize))) ok = true;
                else if (TryRaw(h, lba + i, 1, RawWithSubCode, one, 0))
                {
                    Buffer.BlockCopy(one, 0, buffer, i * RawSectorSize, RawSectorSize);
                    ok = true;
                }
            }
            if (!ok) throw new IOException($"The disc couldn't be read at sector {lba + i} (error {_lastError}). Clean it and try again.");
        }
    }

    private static bool TryRaw(SafeFileHandle h, int lba, int count, int mode, byte[] buffer, int offset)
    {
        var info = stackalloc byte[16];
        *(long*)info = (long)lba * 2048;
        *(int*)(info + 8) = count;
        *(int*)(info + 12) = mode;
        var size = count * (mode == RawWithSubCode ? RawSectorSize + 96 : RawSectorSize);
        if (offset + size > buffer.Length) return false;
        fixed (byte* p = &buffer[offset])
        {
            if (DeviceIoControl(h, IoctlCdromRawRead, info, 16, p, size, out var got, 0) && got == size) return true;
            _lastError = Marshal.GetLastPInvokeError();
            return false;
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, void* inBuffer, int inSize,
        void* outBuffer, int outSize, out int returned, nint overlapped);
}

/// <summary>CRC-32 (the one in redump's lists), computed as the copy is written.</summary>
public static class Crc32
{
    public const uint Start = 0xFFFFFFFF;
    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data) crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    public static uint Finish(uint crc) => crc ^ 0xFFFFFFFF;
}
