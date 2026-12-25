using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SnipTen.Services;

/// <summary>
/// Universal, zero-WMP video &amp; audio preview player powered by the verified FFmpeg Video Addon
/// and native Windows winmm.dll waveOut audio. Works identically on EVERY Windows 10/11 system
/// (including LTSC, N, and debloated builds without Windows Media Player) and supports MP4, WebM, MKV, MOV, and GIF
/// at crisp HD preview resolution (up to 1280×720) with instant seeking and zero file locking.
/// </summary>
internal sealed class FfmpegVideoPlayer : IDisposable
{
    private const int PlaybackFps = 30;
    private const int MaxPreviewWidth = 1280;
    private const int MaxPreviewHeight = 720;

    private readonly Dispatcher _dispatcher;
    private string _ffmpegPath = "";
    private string _videoPath = "";
    private double _durationSeconds = 1.0;
    private bool _hasAudio;

    private int _previewWidth;
    private int _previewHeight;
    private WriteableBitmap? _bitmap;
    private readonly object _frameBufferLock = new();
    private byte[]? _latestFramePixels;
    private int _frameRenderScheduled;

    // Playback state
    private CancellationTokenSource? _playCts;
    private Process? _videoProc;
    private Process? _audioProc;
    private WaveOutPcmStream? _waveOut;
    private volatile bool _isPlaying;
    private volatile bool _isMuted;
    private volatile float _playbackSpeed = 1.0f;
    private volatile bool _disposed;

    // Single-flight coalesced frame seek state
    private readonly object _seekLock = new();
    private double? _pendingSeekSeconds;
    private bool _seekLoopRunning;
    private Process? _activeSeekProc;
    private int _seekGeneration;

    public WriteableBitmap? FrameBitmap => _bitmap;
    public bool IsPlaying => _isPlaying;
    public int PreviewWidth => _previewWidth;
    public int PreviewHeight => _previewHeight;

    public event Action<double>? PositionChanged;
    public event Action? PlaybackEnded;

    public FfmpegVideoPlayer(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public static (int Width, int Height) ComputePreviewDimensions(int sourceWidth, int sourceHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
            return (960, 540);

        double scale = Math.Min(1.0, Math.Min((double)MaxPreviewWidth / sourceWidth, (double)MaxPreviewHeight / sourceHeight));
        int w = Math.Max(64, ((int)Math.Round(sourceWidth * scale)) & ~1);
        int h = Math.Max(64, ((int)Math.Round(sourceHeight * scale)) & ~1);
        return (w, h);
    }

    public WriteableBitmap Initialize(
        string verifiedFfmpegPath,
        string videoPath,
        int sourceWidth,
        int sourceHeight,
        double durationSeconds,
        bool hasAudio)
    {
        Stop();
        _ffmpegPath = verifiedFfmpegPath;
        _videoPath = videoPath;
        _durationSeconds = Math.Max(0.2, durationSeconds);
        _hasAudio = hasAudio;

        (_previewWidth, _previewHeight) = ComputePreviewDimensions(sourceWidth, sourceHeight);
        _bitmap = new WriteableBitmap(_previewWidth, _previewHeight, 96, 96, PixelFormats.Bgra32, null);
        lock (_frameBufferLock)
        {
            _latestFramePixels = new byte[_previewWidth * _previewHeight * 4];
        }
        return _bitmap;
    }

    public void SetMuted(bool muted)
    {
        _isMuted = muted;
        _waveOut?.SetMuted(muted);
    }

    public void SetPlaybackSpeed(double speed)
    {
        _playbackSpeed = (float)Math.Clamp(speed, 0.5, 2.0);
    }

    /// <summary>
    /// Decodes a single sharp Lanczos-scaled HD frame at the exact timestamp.
    /// Rapid drags coalesce cleanly so FFmpeg never queues up stale frames.
    /// </summary>
    public void RequestSeekFrame(double seconds)
    {
        if (_disposed || string.IsNullOrEmpty(_ffmpegPath) || !File.Exists(_videoPath)) return;

        double clamped = Math.Clamp(seconds, 0, Math.Max(0, _durationSeconds - 0.04));
        lock (_seekLock)
        {
            _pendingSeekSeconds = clamped;
            if (_seekLoopRunning) return;
            _seekLoopRunning = true;
        }

        int gen = Volatile.Read(ref _seekGeneration);
        _ = Task.Run(() => RunSeekWorkerLoop(gen));
    }

    private void RunSeekWorkerLoop(int expectedGen)
    {
        while (!_disposed)
        {
            double targetSec;
            lock (_seekLock)
            {
                if (_pendingSeekSeconds == null || _isPlaying || Volatile.Read(ref _seekGeneration) != expectedGen)
                {
                    _seekLoopRunning = false;
                    return;
                }
                targetSec = _pendingSeekSeconds.Value;
                _pendingSeekSeconds = null;
            }

            try
            {
                DecodeSingleFrame(targetSec, expectedGen);
            }
            catch { }
        }

        lock (_seekLock) _seekLoopRunning = false;
    }

    private void DecodeSingleFrame(double sec, int expectedGen)
    {
        int w = _previewWidth;
        int h = _previewHeight;
        int frameBytes = w * h * 4;
        if (frameBytes <= 0) return;

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string a in new[]
        {
            "-hide_banner", "-loglevel", "error",
            "-ss", sec.ToString("0.###", CultureInfo.InvariantCulture),
            "-i", _videoPath,
            "-an", "-sn",
            "-frames:v", "1",
            "-vf", $"scale={w}:{h}:flags=lanczos",
            "-f", "rawvideo",
            "-pix_fmt", "bgra",
            "pipe:1"
        })
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = new Process { StartInfo = psi };
        _activeSeekProc = proc;
        try
        {
            proc.Start();
            byte[] buf = new byte[frameBytes];
            bool gotFrame = ReadExact(proc.StandardOutput.BaseStream, buf, frameBytes);
            try { proc.WaitForExit(1500); } catch { }

            if (gotFrame && !_disposed && !_isPlaying && Volatile.Read(ref _seekGeneration) == expectedGen)
            {
                PublishFrameBuffer(buf);
            }
        }
        finally
        {
            if (ReferenceEquals(_activeSeekProc, proc))
                _activeSeekProc = null;
            TryKill(proc);
        }
    }

    /// <summary>
    /// Starts smooth real-time HD video + synchronized WinMM audio playback from fromSeconds up to endSeconds.
    /// </summary>
    public void Play(double fromSeconds, double endSeconds)
    {
        if (_disposed || string.IsNullOrEmpty(_ffmpegPath) || !File.Exists(_videoPath)) return;

        Stop();
        Interlocked.Increment(ref _seekGeneration);
        _isPlaying = true;

        double start = Math.Clamp(fromSeconds, 0, Math.Max(0, _durationSeconds - 0.05));
        double limit = Math.Clamp(endSeconds, start + 0.1, _durationSeconds);
        double clipDur = Math.Max(0.1, limit - start);

        var cts = new CancellationTokenSource();
        _playCts = cts;
        var ct = cts.Token;

        int w = _previewWidth;
        int h = _previewHeight;
        double speed = Math.Clamp(_playbackSpeed, 0.5, 2.0);

        Task.Run(() => RunPlaybackLoop(start, clipDur, w, h, speed, ct), ct);

        if (_hasAudio)
        {
            Task.Run(() => RunAudioPlaybackLoop(start, clipDur, speed, ct), ct);
        }
    }

    private void RunPlaybackLoop(double startSec, double clipDurSec, int w, int h, double speed, CancellationToken ct)
    {
        int frameBytes = w * h * 4;
        bool hasSpeed = Math.Abs(speed - 1.0) > 0.01;
        string vf = hasSpeed
            ? $"scale={w}:{h}:flags=bilinear,setpts=PTS/{speed.ToString("0.###", CultureInfo.InvariantCulture)},fps={PlaybackFps}"
            : $"scale={w}:{h}:flags=bilinear,fps={PlaybackFps}";

        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string a in new[]
        {
            "-hide_banner", "-loglevel", "error",
            "-ss", startSec.ToString("0.###", CultureInfo.InvariantCulture),
            "-t", clipDurSec.ToString("0.###", CultureInfo.InvariantCulture),
            "-i", _videoPath,
            "-an", "-sn",
            "-vf", vf,
            "-f", "rawvideo",
            "-pix_fmt", "bgra",
            "pipe:1"
        })
        {
            psi.ArgumentList.Add(a);
        }

        Process? proc = null;
        bool reachedNaturalEnd = false;
        try
        {
            proc = new Process { StartInfo = psi };
            _videoProc = proc;
            proc.Start();

            var stream = proc.StandardOutput.BaseStream;
            byte[] frameBuf = new byte[frameBytes];
            var clock = Stopwatch.StartNew();
            long frameIdx = 0;

            while (!ct.IsCancellationRequested)
            {
                if (!ReadExact(stream, frameBuf, frameBytes))
                {
                    reachedNaturalEnd = !ct.IsCancellationRequested;
                    break;
                }

                double targetSec = frameIdx / (double)PlaybackFps;
                double elapsed = clock.Elapsed.TotalSeconds;
                double aheadMs = (targetSec - elapsed) * 1000.0;

                if (aheadMs > 2.0)
                {
                    int sleepMs = (int)Math.Min(aheadMs, 60.0);
                    if (sleepMs > 0)
                        Thread.Sleep(sleepMs);
                }

                // Skip painting if we fell behind by > 90ms so playback stays tightly in real-time sync
                if (clock.Elapsed.TotalSeconds - targetSec <= 0.095 || frameIdx == 0)
                {
                    PublishFrameBuffer(frameBuf);
                    double curPos = Math.Min(_durationSeconds, startSec + targetSec * speed);
                    _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                    {
                        if (_isPlaying && !ct.IsCancellationRequested)
                            PositionChanged?.Invoke(curPos);
                    });
                }

                frameIdx++;
            }
        }
        catch { }
        finally
        {
            if (proc != null)
            {
                TryKill(proc);
                try { proc.Dispose(); } catch { }
                if (ReferenceEquals(_videoProc, proc))
                    _videoProc = null;
            }

            if (reachedNaturalEnd && !ct.IsCancellationRequested && !_disposed)
            {
                _dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
                {
                    if (_isPlaying && !ct.IsCancellationRequested)
                    {
                        Stop();
                        PlaybackEnded?.Invoke();
                    }
                });
            }
        }
    }

    private void RunAudioPlaybackLoop(double startSec, double clipDurSec, double speed, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "error",
            "-ss", startSec.ToString("0.###", CultureInfo.InvariantCulture),
            "-t", clipDurSec.ToString("0.###", CultureInfo.InvariantCulture),
            "-i", _videoPath,
            "-vn", "-sn"
        };
        if (Math.Abs(speed - 1.0) > 0.01)
            args.AddRange(["-af", $"atempo={speed.ToString("0.###", CultureInfo.InvariantCulture)}"]);
        args.AddRange(["-ac", "2", "-ar", "48000", "-f", "s16le", "pipe:1"]);
        foreach (string a in args)
        {
            psi.ArgumentList.Add(a);
        }

        Process? proc = null;
        WaveOutPcmStream? wave = null;
        try
        {
            wave = new WaveOutPcmStream(sampleRate: 48000, channels: 2, bitsPerSample: 16);
            if (!wave.Open()) return;
            wave.SetMuted(_isMuted);
            _waveOut = wave;

            proc = new Process { StartInfo = psi };
            _audioProc = proc;
            proc.Start();

            var stream = proc.StandardOutput.BaseStream;
            byte[] chunk = new byte[7680]; // 40ms of 48kHz 16-bit stereo PCM (48000 * 4 * 0.04)

            while (!ct.IsCancellationRequested)
            {
                int total = 0;
                while (total < chunk.Length && !ct.IsCancellationRequested)
                {
                    int n = stream.Read(chunk, total, chunk.Length - total);
                    if (n <= 0) break;
                    total += n;
                }
                if (total <= 0) break;

                wave.WritePcm(chunk, total, ct);
            }
        }
        catch { }
        finally
        {
            if (proc != null)
            {
                TryKill(proc);
                try { proc.Dispose(); } catch { }
                if (ReferenceEquals(_audioProc, proc))
                    _audioProc = null;
            }
            if (wave != null)
            {
                try { wave.Dispose(); } catch { }
                if (ReferenceEquals(_waveOut, wave))
                    _waveOut = null;
            }
        }
    }

    public void Stop()
    {
        _isPlaying = false;
        Interlocked.Increment(ref _seekGeneration);

        try { _playCts?.Cancel(); } catch { }
        try { _playCts?.Dispose(); } catch { }
        _playCts = null;

        var vProc = _videoProc;
        _videoProc = null;
        if (vProc != null) TryKill(vProc);

        var aProc = _audioProc;
        _audioProc = null;
        if (aProc != null) TryKill(aProc);

        var sProc = _activeSeekProc;
        _activeSeekProc = null;
        if (sProc != null) TryKill(sProc);

        var w = _waveOut;
        _waveOut = null;
        try { w?.Dispose(); } catch { }
    }

    private void PublishFrameBuffer(byte[] pixels)
    {
        lock (_frameBufferLock)
        {
            if (_latestFramePixels == null || _latestFramePixels.Length != pixels.Length)
                _latestFramePixels = new byte[pixels.Length];
            Buffer.BlockCopy(pixels, 0, _latestFramePixels, 0, pixels.Length);
        }

        if (Interlocked.Exchange(ref _frameRenderScheduled, 1) == 0)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Render, FlushFrameToBitmap);
        }
    }

    private void FlushFrameToBitmap()
    {
        Interlocked.Exchange(ref _frameRenderScheduled, 0);
        if (_disposed || _bitmap == null) return;

        lock (_frameBufferLock)
        {
            if (_latestFramePixels == null) return;
            int expected = _bitmap.PixelWidth * _bitmap.PixelHeight * 4;
            if (_latestFramePixels.Length != expected) return;

            _bitmap.WritePixels(
                new Int32Rect(0, 0, _bitmap.PixelWidth, _bitmap.PixelHeight),
                _latestFramePixels,
                _bitmap.PixelWidth * 4,
                0);
        }
    }

    private static bool ReadExact(Stream stream, byte[] buffer, int count)
    {
        int offset = 0;
        while (offset < count)
        {
            int n = stream.Read(buffer, offset, count - offset);
            if (n <= 0) return false;
            offset += n;
        }
        return true;
    }

    private static void TryKill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill();
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    /// <summary>
    /// Minimal zero-dependency native WinMM waveOut PCM ring-buffer streamer (built into all Windows editions).
    /// </summary>
    private sealed class WaveOutPcmStream : IDisposable
    {
        private const int BufferCount = 6;
        private const uint WHDR_DONE = 0x00000001;
        private const uint CALLBACK_NULL = 0;
        private const int WAVE_MAPPER = -1;

        private readonly int _sampleRate;
        private readonly short _channels;
        private readonly short _bitsPerSample;
        private IntPtr _hWaveOut = IntPtr.Zero;
        private readonly object _lock = new();
        private bool _disposed;

        private sealed class Slot
        {
            public GCHandle BufferHandle;
            public GCHandle HeaderHandle;
            public WAVEHDR Header;
            public byte[] Data = [];
            public bool Prepared;
        }

        private readonly Slot[] _slots = new Slot[BufferCount];
        private int _nextSlot;

        public WaveOutPcmStream(int sampleRate, short channels, short bitsPerSample)
        {
            _sampleRate = sampleRate;
            _channels = channels;
            _bitsPerSample = bitsPerSample;
            for (int i = 0; i < BufferCount; i++) _slots[i] = new Slot();
        }

        public bool Open()
        {
            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1, // WAVE_FORMAT_PCM
                nChannels = (ushort)_channels,
                nSamplesPerSec = (uint)_sampleRate,
                wBitsPerSample = (ushort)_bitsPerSample,
                nBlockAlign = (ushort)(_channels * (_bitsPerSample / 8)),
                cbSize = 0
            };
            fmt.nAvgBytesPerSec = fmt.nSamplesPerSec * fmt.nBlockAlign;

            return waveOutOpen(out _hWaveOut, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, CALLBACK_NULL) == 0
                   && _hWaveOut != IntPtr.Zero;
        }

        public void SetMuted(bool muted)
        {
            lock (_lock)
            {
                if (_disposed || _hWaveOut == IntPtr.Zero) return;
                waveOutSetVolume(_hWaveOut, muted ? 0u : 0xFFFFFFFFu);
            }
        }

        public void WritePcm(byte[] pcmData, int count, CancellationToken ct)
        {
            if (_disposed || _hWaveOut == IntPtr.Zero || count <= 0) return;

            var slot = _slots[_nextSlot];
            _nextSlot = (_nextSlot + 1) % BufferCount;

            // Wait until this ring slot finishes playing
            while (slot.Prepared && !ct.IsCancellationRequested && !_disposed)
            {
                var hdr = Marshal.PtrToStructure<WAVEHDR>(slot.HeaderHandle.AddrOfPinnedObject());
                if ((hdr.dwFlags & WHDR_DONE) != 0)
                    break;
                Thread.Sleep(6);
            }

            if (ct.IsCancellationRequested || _disposed) return;

            lock (_lock)
            {
                if (_disposed || _hWaveOut == IntPtr.Zero) return;
                UnprepareSlot(slot);

                if (slot.Data.Length < count)
                    slot.Data = new byte[count];
                Buffer.BlockCopy(pcmData, 0, slot.Data, 0, count);

                slot.BufferHandle = GCHandle.Alloc(slot.Data, GCHandleType.Pinned);
                slot.Header = new WAVEHDR
                {
                    lpData = slot.BufferHandle.AddrOfPinnedObject(),
                    dwBufferLength = (uint)count,
                    dwFlags = 0
                };
                slot.HeaderHandle = GCHandle.Alloc(slot.Header, GCHandleType.Pinned);
                IntPtr hdrPtr = slot.HeaderHandle.AddrOfPinnedObject();

                if (waveOutPrepareHeader(_hWaveOut, hdrPtr, (uint)Marshal.SizeOf<WAVEHDR>()) == 0)
                {
                    slot.Prepared = true;
                    waveOutWrite(_hWaveOut, hdrPtr, (uint)Marshal.SizeOf<WAVEHDR>());
                }
                else
                {
                    ReleaseSlotHandles(slot);
                }
            }
        }

        private void UnprepareSlot(Slot slot)
        {
            if (slot.Prepared && _hWaveOut != IntPtr.Zero && slot.HeaderHandle.IsAllocated)
            {
                waveOutUnprepareHeader(_hWaveOut, slot.HeaderHandle.AddrOfPinnedObject(), (uint)Marshal.SizeOf<WAVEHDR>());
                slot.Prepared = false;
            }
            ReleaseSlotHandles(slot);
        }

        private static void ReleaseSlotHandles(Slot slot)
        {
            if (slot.HeaderHandle.IsAllocated) slot.HeaderHandle.Free();
            if (slot.BufferHandle.IsAllocated) slot.BufferHandle.Free();
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                if (_hWaveOut != IntPtr.Zero)
                {
                    try { waveOutReset(_hWaveOut); } catch { }
                    foreach (var s in _slots) UnprepareSlot(s);
                    try { waveOutClose(_hWaveOut); } catch { }
                    _hWaveOut = IntPtr.Zero;
                }
                else
                {
                    foreach (var s in _slots) ReleaseSlotHandles(s);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")]
        private static extern uint waveOutOpen(out IntPtr phwo, int uDeviceID, ref WAVEFORMATEX pwfx, IntPtr dwCallback, IntPtr dwInstance, uint fdwOpen);

        [DllImport("winmm.dll")]
        private static extern uint waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        private static extern uint waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        private static extern uint waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);

        [DllImport("winmm.dll")]
        private static extern uint waveOutReset(IntPtr hwo);

        [DllImport("winmm.dll")]
        private static extern uint waveOutClose(IntPtr hwo);

        [DllImport("winmm.dll")]
        private static extern uint waveOutSetVolume(IntPtr hwo, uint dwVolume);
    }
}
