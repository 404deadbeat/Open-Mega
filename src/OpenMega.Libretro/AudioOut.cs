using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenMega.Libretro;

/// <summary>
/// Sound out through Windows' own waveOut (no extra download): 48 kHz stereo, fed from a ring buffer.
/// The core's sound is resampled to 48 kHz, nudged a little faster or slower to keep the buffer level,
/// and the game thread waits while the buffer is full: the sound card's clock sets the game's speed.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed unsafe class AudioOut : IDisposable
{
    public const int Rate = 48000;
    private const int BufferFrames = 512;       // ~10.7 ms per waveOut buffer
    private const int BufferCount = 6;
    private const int RingFrames = Rate / 2;    // half a second of room

    private readonly nint _wave;
    private readonly nint _event;
    private readonly WaveHeader*[] _headers = new WaveHeader*[BufferCount];
    private readonly short[] _ring = new short[RingFrames * 2];
    private int _read, _write, _count; // in frames
    private readonly object _lock = new();
    private readonly Thread _feeder;
    private volatile bool _stop;
    private float _volume = 1f;

    // Resampler state.
    private double _pos;            // fraction between the previous input frame and the next
    private short _lastL, _lastR;

    public bool IsOpen => _wave != 0;
    /// <summary>How much sound is waiting to be played, in milliseconds.</summary>
    public double BufferedMs { get { lock (_lock) return _count * 1000.0 / Rate; } }
    /// <summary>Wanted buffer level: enough to never run dry, small enough not to lag behind the picture.</summary>
    public double TargetMs { get; set; } = 64;

    public AudioOut()
    {
        _event = CreateEvent(0, false, false, null);
        var fmt = new WaveFormat { Tag = 1, Channels = 2, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 4, BlockAlign = 4, BitsPerSample = 16 };
        if (waveOutOpen(out _wave, -1, ref fmt, _event, 0, 0x50000 /* CALLBACK_EVENT */) != 0) { _wave = 0; return; }
        for (var i = 0; i < BufferCount; i++)
        {
            var h = (WaveHeader*)NativeMemory.AllocZeroed((nuint)sizeof(WaveHeader));
            h->Data = (nint)NativeMemory.AllocZeroed(BufferFrames * 4);
            h->BufferLength = BufferFrames * 4;
            waveOutPrepareHeader(_wave, h, sizeof(WaveHeader));
            h->Flags |= 1; // WHDR_DONE: free to fill
            _headers[i] = h;
        }
        _feeder = new Thread(Feed) { IsBackground = true, Name = "O-Mega sound", Priority = ThreadPriority.AboveNormal };
        _feeder.Start();
    }

    public void SetVolume(float v) => _volume = Math.Clamp(v, 0, 1);

    /// <summary>Adds the core's sound (interleaved stereo at <paramref name="inRate"/>).</summary>
    public void Write(ReadOnlySpan<short> stereo, double inRate)
    {
        if (!IsOpen || stereo.Length < 2) return;
        // Keep the buffer near its target: up to 0.5% faster or slower, which no one can hear.
        var fill = BufferedMs;
        var adjust = 1 + Math.Clamp((fill - TargetMs) / TargetMs, -1, 1) * 0.005;
        var step = inRate / Rate * adjust; // input frames per output frame
        lock (_lock)
        {
            var frames = stereo.Length / 2;
            while (true)
            {
                var i = (int)_pos;
                if (i >= frames) break;
                double t = _pos - i;
                short l0 = i == 0 ? _lastL : stereo[(i - 1) * 2], r0 = i == 0 ? _lastR : stereo[(i - 1) * 2 + 1];
                short l1 = stereo[i * 2], r1 = stereo[i * 2 + 1];
                // _pos counts from the previous frame: index i is "the next one".
                var l = (short)Math.Clamp((l0 + (l1 - l0) * t) * _volume, short.MinValue, short.MaxValue);
                var r = (short)Math.Clamp((r0 + (r1 - r0) * t) * _volume, short.MinValue, short.MaxValue);
                if (_count < RingFrames)
                {
                    _ring[_write * 2] = l;
                    _ring[_write * 2 + 1] = r;
                    _write = (_write + 1) % RingFrames;
                    _count++;
                }
                _pos += step;
            }
            _pos -= frames;
            _lastL = stereo[(frames - 1) * 2];
            _lastR = stereo[(frames - 1) * 2 + 1];
        }
    }

    /// <summary>Waits while more than the target is buffered (paces the game to the sound card).</summary>
    public void WaitForRoom(CancellationToken stop)
    {
        while (IsOpen && !stop.IsCancellationRequested && BufferedMs > TargetMs) Thread.Sleep(1);
    }

    /// <summary>Sound frames played as silence because the game fell behind (a gap you can hear).</summary>
    public long DryFrames { get; private set; }

    /// <summary>Drops what's buffered (after a pause, so old sound doesn't play late).</summary>
    public void Clear() { lock (_lock) { _read = _write = _count = 0; } }

    private void Feed()
    {
        while (!_stop)
        {
            WaitForSingleObject(_event, 20);
            foreach (var h in _headers)
            {
                if (_stop) return;
                if ((h->Flags & 1) == 0) continue; // still playing
                var dst = (short*)h->Data;
                lock (_lock)
                {
                    for (var i = 0; i < BufferFrames; i++)
                    {
                        if (_count > 0)
                        {
                            dst[i * 2] = _ring[_read * 2];
                            dst[i * 2 + 1] = _ring[_read * 2 + 1];
                            _read = (_read + 1) % RingFrames;
                            _count--;
                        }
                        else { dst[i * 2] = dst[i * 2 + 1] = 0; DryFrames++; } // ran dry: silence, not a click
                    }
                }
                h->Flags &= ~1u;
                waveOutWrite(_wave, h, sizeof(WaveHeader));
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        if (_wave == 0) return;
        _feeder.Join(500);
        waveOutReset(_wave);
        foreach (var h in _headers)
        {
            waveOutUnprepareHeader(_wave, h, sizeof(WaveHeader));
            NativeMemory.Free((void*)h->Data);
            NativeMemory.Free(h);
        }
        waveOutClose(_wave);
        CloseHandle(_event);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public nint Data;
        public uint BufferLength, BytesRecorded;
        public nint User;
        public uint Flags, Loops;
        public nint Next, Reserved;
    }

    [DllImport("winmm.dll")] private static extern int waveOutOpen(out nint hwo, int device, ref WaveFormat fmt, nint callback, nint instance, int flags);
    [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(nint hwo, WaveHeader* h, int size);
    [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(nint hwo, WaveHeader* h, int size);
    [DllImport("winmm.dll")] private static extern int waveOutWrite(nint hwo, WaveHeader* h, int size);
    [DllImport("winmm.dll")] private static extern int waveOutReset(nint hwo);
    [DllImport("winmm.dll")] private static extern int waveOutClose(nint hwo);
    [DllImport("kernel32.dll")] private static extern nint CreateEvent(nint attributes, bool manualReset, bool initialState, string? name);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
