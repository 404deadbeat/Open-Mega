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
        _cookedWorks = false;
        using var h = Open(drive);
        var layout = ReadLayout(h);
        var crcs = new uint[layout.Tracks.Count];
        var modes = new int[layout.Tracks.Count]; // data tracks: 1 (Saturn, Sega CD, PC) or 2 (PlayStation)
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
                    if (lba == track.StartLba && track.IsData) modes[t] = SectorMode(buffer);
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
        File.WriteAllText(Path.ChangeExtension(binPath, ".cue"), Cue(Path.GetFileName(binPath), layout, modes));
        return (layout, crcs, Crc32.Finish(whole));
    }

    /// <summary>A cue sheet for one .bin holding every track.</summary>
    public static string Cue(string binName, DiscLayout layout, IReadOnlyList<int>? dataModes = null)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"FILE \"{binName}\" BINARY\r\n");
        for (var i = 0; i < layout.Tracks.Count; i++)
        {
            var t = layout.Tracks[i];
            var kind = !t.IsData ? "AUDIO" : dataModes is { } m && i < m.Count && m[i] == 1 ? "MODE1/2352" : "MODE2/2352";
            sb.Append($"  TRACK {t.Number:00} {kind}\r\n");
            var f = t.StartLba;
            sb.Append($"    INDEX 01 {f / 75 / 60:00}:{f / 75 % 60:00}:{f % 75:00}\r\n");
        }
        return sb.ToString();
    }

    /// <summary>A raw data sector's mode (byte 15, after the 12-byte sync), or 2 if it doesn't look like one.</summary>
    public static int SectorMode(ReadOnlySpan<byte> sector) =>
        sector.Length >= 16 && sector[0] == 0 && sector[1..11].IndexOfAnyExcept((byte)0xFF) < 0 && sector[11] == 0 && sector[15] is 1 or 2 ? sector[15] : 2;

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
        // Once a drive has refused raw mode-1 reads, go straight to the normal read (failed reads are slow).
        if (data && _cookedWorks && TryCooked(h, lba, count, buffer)) return;
        if (TryRaw(h, lba, count, data ? YellowMode2 : Cdda, buffer, 0)) return;
        // Saturn and other mode-1 discs: many drives refuse the mode-2 read, but read them whole with the subcode.
        if (data && TryRawStripped(h, lba, count, buffer)) return;
        // Drives that refuse raw mode-1 reads (Saturn): read the data normally and rebuild the full sectors.
        if (data && TryCooked(h, lba, count, buffer)) { _cookedWorks = true; return; }
        var one = new byte[RawSectorSize + 96];
        for (var i = 0; i < count; i++)
        {
            var ok = false;
            for (var attempt = 0; attempt < 3 && !ok; attempt++)
            {
                if (TryRaw(h, lba + i, 1, data ? YellowMode2 : Cdda, buffer, i * RawSectorSize)
                    || (data && TryRaw(h, lba + i, 1, XaForm2, buffer, i * RawSectorSize))
                    || (data && TryCooked(h, lba + i, 1, buffer, i * RawSectorSize))) ok = true;
                else if (TryRaw(h, lba + i, 1, RawWithSubCode, one, 0))
                {
                    Buffer.BlockCopy(one, 0, buffer, i * RawSectorSize, RawSectorSize);
                    ok = true;
                }
            }
            if (!ok) throw new IOException($"The disc couldn't be read at sector {lba + i} (error {_lastError}). Clean it and try again.");
        }
    }

    [ThreadStatic] private static byte[]? _withSub;
    [ThreadStatic] private static byte[]? _cooked;
    [ThreadStatic] private static bool _cookedWorks;

    private static bool TryCooked(SafeFileHandle h, int lba, int count, byte[] buffer, int offset = 0)
    {
        var cooked = _cooked ??= new byte[SectorsPerRead * 2048];
        try
        {
            var got = RandomAccess.Read(h, cooked.AsSpan(0, count * 2048), (long)lba * 2048);
            if (got != count * 2048) return false;
        }
        catch (IOException) { return false; }
        for (var i = 0; i < count; i++)
            Mode1Sector.Build(cooked.AsSpan(i * 2048, 2048), lba + i, buffer.AsSpan(offset + i * RawSectorSize, RawSectorSize));
        return true;
    }


    private static bool TryRawStripped(SafeFileHandle h, int lba, int count, byte[] buffer)
    {
        var big = _withSub ??= new byte[SectorsPerRead * (RawSectorSize + 96)];
        if (!TryRaw(h, lba, count, RawWithSubCode, big, 0)) return false;
        for (var i = 0; i < count; i++) Buffer.BlockCopy(big, i * (RawSectorSize + 96), buffer, i * RawSectorSize, RawSectorSize);
        return true;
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
