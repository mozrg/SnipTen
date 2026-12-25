using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SnipTen.Services;

public sealed record AudioDeviceOption(string Id, string FriendlyName);

/// <summary>
/// Zero-dependency native Windows Core Audio (WASAPI) recorder supporting BOTH:
/// - System Audio Loopback (captures desktop/game/browser sound without Stereo Mix or virtual cables)
/// - Any specific user-selected Microphone input (or default microphone)
/// Outputs standard 16-bit Stereo PCM WAV kept in continuous wall-clock sync (writing silence during quiet desktop moments)
/// with clean Pause / Resume support.
/// </summary>
public sealed class WasapiAudioRecorder : IDisposable
{
    private const int CLSCTX_ALL = 23;
    private const int DEVICE_STATE_ACTIVE = 0x00000001;
    private const int STGM_READ = 0;
    private const int AUDCLNT_SHAREMODE_SHARED = 0;
    private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x00000002;
    private const ushort WAVE_FORMAT_PCM = 1;
    private const ushort WAVE_FORMAT_IEEE_FLOAT = 3;
    private const ushort WAVE_FORMAT_EXTENSIBLE = 0xFFFE;
    private static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new("00000003-0000-0010-8000-00aa00389b71");
    private static readonly Guid IID_IAudioClient = new("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
    private static readonly Guid IID_IAudioCaptureClient = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
    private static readonly PROPERTYKEY PKEY_Device_FriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    private readonly bool _loopback;
    private readonly string _wavPath;
    private readonly string? _deviceId;
    private readonly Action<short[], int, int>? _onStereoPcmReady;
    private Thread? _captureThread;
    private volatile bool _stopRequested;
    private volatile bool _isPaused;
    private bool _disposed;

    public bool HasCapturedAudio { get; private set; }
    public string WavPath => _wavPath;

    public WasapiAudioRecorder(string wavPath, bool loopback, string? deviceId = null)
    {
        _wavPath = wavPath;
        _loopback = loopback;
        _deviceId = deviceId;
    }

    /// <summary>
    /// Live in-memory PCM streaming mode (zero disk I/O): invokes <paramref name="onStereoPcmReady"/>
    /// with (interleavedStereoPcm16, frameCount, sampleRate) on every captured audio packet.
    /// </summary>
    public WasapiAudioRecorder(Action<short[], int, int> onStereoPcmReady, bool loopback, string? deviceId = null)
    {
        _wavPath = string.Empty;
        _loopback = loopback;
        _deviceId = deviceId;
        _onStereoPcmReady = onStereoPcmReady ?? throw new ArgumentNullException(nameof(onStereoPcmReady));
    }

    /// <summary>
    /// Enumerates all active Windows microphone / capture audio endpoints using native WASAPI COM.
    /// </summary>
    public static List<AudioDeviceOption> ListCaptureMicrophones()
    {
        var result = new List<AudioDeviceOption>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDeviceCollection? collection = null;
        try
        {
            var enumeratorType = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            if (enumeratorType == null) return result;
            enumerator = Activator.CreateInstance(enumeratorType) as IMMDeviceEnumerator;
            if (enumerator == null) return result;

            if (enumerator.EnumAudioEndpoints(1 /* eCapture */, DEVICE_STATE_ACTIVE, out collection) != 0 || collection == null)
                return result;

            if (collection.GetCount(out uint count) != 0)
                return result;

            for (uint i = 0; i < count; i++)
            {
                IMMDevice? dev = null;
                IPropertyStore? store = null;
                try
                {
                    if (collection.Item(i, out dev) != 0 || dev == null) continue;
                    if (dev.GetId(out string id) != 0 || string.IsNullOrWhiteSpace(id)) continue;

                    string name = id;
                    if (dev.OpenPropertyStore(STGM_READ, out store) == 0 && store != null)
                    {
                        var key = PKEY_Device_FriendlyName;
                        if (store.GetValue(ref key, out PROPVARIANT pv) == 0)
                        {
                            try
                            {
                                if (pv.vt == 31 /* VT_LPWSTR */ && pv.ptr != IntPtr.Zero)
                                {
                                    string? s = Marshal.PtrToStringUni(pv.ptr);
                                    if (!string.IsNullOrWhiteSpace(s))
                                        name = s;
                                }
                            }
                            finally
                            {
                                PropVariantClear(ref pv);
                            }
                        }
                    }

                    result.Add(new AudioDeviceOption(id, name));
                }
                catch { }
                finally
                {
                    if (store != null) Marshal.ReleaseComObject(store);
                    if (dev != null) Marshal.ReleaseComObject(dev);
                }
            }
        }
        catch { }
        finally
        {
            if (collection != null) Marshal.ReleaseComObject(collection);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }

        return result;
    }

    public bool Start()
    {
        if (_disposed) return false;
        _stopRequested = false;
        _isPaused = false;

        using var ready = new ManualResetEventSlim(false);
        bool startedOk = false;

        _captureThread = new Thread(() =>
        {
            RunCaptureLoop(ready, out startedOk);
        })
        {
            IsBackground = true,
            Name = _loopback ? "SnipTen-WasapiLoopback" : "SnipTen-WasapiMic"
        };
        _captureThread.SetApartmentState(ApartmentState.MTA);
        _captureThread.Start();

        ready.Wait(1500);
        return startedOk;
    }

    public void SetPaused(bool paused) => _isPaused = paused;

    public void Stop()
    {
        _stopRequested = true;
        try { _captureThread?.Join(2500); } catch { }
        _captureThread = null;
    }

    private void RunCaptureLoop(ManualResetEventSlim ready, out bool startedOk)
    {
        startedOk = false;
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? audioClient = null;
        IAudioCaptureClient? captureClient = null;
        IntPtr formatPtr = IntPtr.Zero;
        FileStream? wavStream = null;
        long totalDataBytes = 0;
        int sampleRate = 48000;
        const int outChannels = 2;
        const int outBits = 16;

        try
        {
            var enumeratorType = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            if (enumeratorType == null) return;
            enumerator = Activator.CreateInstance(enumeratorType) as IMMDeviceEnumerator;
            if (enumerator == null) return;

            int dataFlow = _loopback ? 0 : 1; // 0 = eRender (Loopback), 1 = eCapture (Mic)
            if (!_loopback && !string.IsNullOrWhiteSpace(_deviceId))
            {
                if (enumerator.GetDevice(_deviceId, out device) != 0)
                    device = null;
            }
            if (device == null)
            {
                if (enumerator.GetDefaultAudioEndpoint(dataFlow, 1 /* eMultimedia */, out device) != 0 || device == null)
                    return;
            }

            Guid iidClient = IID_IAudioClient;
            if (device.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out object clientObj) != 0)
                return;
            audioClient = clientObj as IAudioClient;
            if (audioClient == null) return;

            if (audioClient.GetMixFormat(out formatPtr) != 0 || formatPtr == IntPtr.Zero)
                return;

            var wf = Marshal.PtrToStructure<WAVEFORMATEX>(formatPtr);
            sampleRate = Math.Max(8000, wf.nSamplesPerSec);
            int srcChannels = Math.Max(1, (int)wf.nChannels);
            int srcBits = wf.wBitsPerSample;
            bool isFloat = wf.wFormatTag == WAVE_FORMAT_IEEE_FLOAT;
            if (wf.wFormatTag == WAVE_FORMAT_EXTENSIBLE && wf.cbSize >= 22)
            {
                var ext = Marshal.PtrToStructure<WAVEFORMATEXTENSIBLE>(formatPtr);
                isFloat = ext.SubFormat == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT;
            }

            uint flags = _loopback ? AUDCLNT_STREAMFLAGS_LOOPBACK : 0;
            const long bufferDuration100Ns = 1_000_000; // 100 ms
            if (audioClient.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, bufferDuration100Ns, 0, formatPtr, IntPtr.Zero) != 0)
                return;

            Guid iidCapture = IID_IAudioCaptureClient;
            if (audioClient.GetService(ref iidCapture, out object capObj) != 0)
                return;
            captureClient = capObj as IAudioCaptureClient;
            if (captureClient == null) return;

            bool liveMode = _onStereoPcmReady != null;
            if (!liveMode)
            {
                wavStream = new FileStream(_wavPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read, bufferSize: 65536);
                WriteWavHeader(wavStream, sampleRate, outChannels, outBits, 0);
            }

            if (audioClient.Start() != 0)
                return;

            startedOk = true;
            ready.Set();

            var activeClock = Stopwatch.StartNew();
            long framesWritten = 0;
            bool wasPaused = false;
            byte[] silenceScratch = new byte[sampleRate / 20 * outChannels * 2]; // 50ms silence chunk
            byte[] convertByteBuf = new byte[Math.Max(8192, sampleRate / 10 * outChannels * 2)];
            short[] convertShortBuf = new short[Math.Max(4096, sampleRate / 10 * outChannels)];

            while (!_stopRequested)
            {
                bool paused = _isPaused;
                if (paused && !wasPaused)
                {
                    activeClock.Stop();
                    wasPaused = true;
                }
                else if (!paused && wasPaused)
                {
                    activeClock.Start();
                    wasPaused = false;
                }

                bool readAny = false;
                while (captureClient.GetNextPacketSize(out uint packetFrames) == 0 && packetFrames > 0)
                {
                    if (captureClient.GetBuffer(out IntPtr dataPtr, out uint numFrames, out uint bufFlags, out _, out _) != 0)
                        break;

                    try
                    {
                        if (!paused && numFrames > 0)
                        {
                            readAny = true;
                            bool isSilent = (bufFlags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || dataPtr == IntPtr.Zero;
                            int frameCount = (int)numFrames;
                            int sampleCount = frameCount * outChannels;
                            int outBytes = sampleCount * 2;

                            if (liveMode)
                            {
                                if (convertShortBuf.Length < sampleCount)
                                    convertShortBuf = new short[sampleCount];

                                if (isSilent)
                                    Array.Clear(convertShortBuf, 0, sampleCount);
                                else
                                    ConvertToStereo16PcmShorts(dataPtr, frameCount, srcChannels, srcBits, isFloat, convertShortBuf);

                                _onStereoPcmReady!(convertShortBuf, frameCount, sampleRate);
                                totalDataBytes += outBytes;
                                framesWritten += frameCount;
                            }
                            else
                            {
                                if (convertByteBuf.Length < outBytes)
                                    convertByteBuf = new byte[outBytes];

                                if (isSilent)
                                    Array.Clear(convertByteBuf, 0, outBytes);
                                else
                                    ConvertToStereo16Pcm(dataPtr, frameCount, srcChannels, srcBits, isFloat, convertByteBuf);

                                wavStream!.Write(convertByteBuf, 0, outBytes);
                                totalDataBytes += outBytes;
                                framesWritten += frameCount;
                            }
                        }
                    }
                    finally
                    {
                        captureClient.ReleaseBuffer(numFrames);
                    }
                }

                // For WASAPI Loopback on quiet desktop (file mode), pad silence so audio stays in exact wall-clock sync with video
                if (!liveMode && !paused && !readAny)
                {
                    long expectedFrames = (long)(activeClock.Elapsed.TotalSeconds * sampleRate);
                    long missing = expectedFrames - framesWritten;
                    if (missing >= sampleRate / 40) // >= 25ms gap
                    {
                        while (missing > 0 && !_stopRequested && !_isPaused)
                        {
                            int chunkFrames = (int)Math.Min(missing, silenceScratch.Length / (outChannels * 2));
                            int chunkBytes = chunkFrames * outChannels * 2;
                            wavStream!.Write(silenceScratch, 0, chunkBytes);
                            totalDataBytes += chunkBytes;
                            framesWritten += chunkFrames;
                            missing -= chunkFrames;
                        }
                    }
                }

                Thread.Sleep(10);
            }

            audioClient.Stop();
            HasCapturedAudio = totalDataBytes > 0;
        }
        catch
        {
            // Audio device unavailable or disconnected — recording continues cleanly with video only
        }
        finally
        {
            if (!ready.IsSet) ready.Set();

            if (wavStream != null)
            {
                try
                {
                    wavStream.Position = 0;
                    WriteWavHeader(wavStream, sampleRate, outChannels, outBits, totalDataBytes);
                    wavStream.Flush();
                    wavStream.Dispose();
                }
                catch { }
            }

            if (formatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(formatPtr);
            if (captureClient != null) Marshal.ReleaseComObject(captureClient);
            if (audioClient != null) Marshal.ReleaseComObject(audioClient);
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }

    private static unsafe void ConvertToStereo16PcmShorts(
        IntPtr srcPtr, int frames, int srcChannels, int srcBits, bool isFloat, short[] dst)
    {
        fixed (short* outPcm = dst)
        {
            if (isFloat && srcBits == 32)
            {
                float* src = (float*)srcPtr;
                for (int i = 0; i < frames; i++)
                {
                    int idx = i * srcChannels;
                    float l = src[idx];
                    float r = srcChannels > 1 ? src[idx + 1] : l;
                    outPcm[i * 2] = FloatToInt16(l);
                    outPcm[i * 2 + 1] = FloatToInt16(r);
                }
            }
            else if (!isFloat && srcBits == 16)
            {
                short* src = (short*)srcPtr;
                for (int i = 0; i < frames; i++)
                {
                    int idx = i * srcChannels;
                    short l = src[idx];
                    short r = srcChannels > 1 ? src[idx + 1] : l;
                    outPcm[i * 2] = l;
                    outPcm[i * 2 + 1] = r;
                }
            }
            else if (!isFloat && srcBits == 32)
            {
                int* src = (int*)srcPtr;
                for (int i = 0; i < frames; i++)
                {
                    int idx = i * srcChannels;
                    short l = (short)(src[idx] >> 16);
                    short r = srcChannels > 1 ? (short)(src[idx + 1] >> 16) : l;
                    outPcm[i * 2] = l;
                    outPcm[i * 2 + 1] = r;
                }
            }
        }
    }

    /// <summary>
    /// Linearly resamples interleaved stereo 16-bit PCM from <paramref name="srcRate"/> to <paramref name="dstRate"/>
    /// (zero-allocation copy when rates already match).
    /// </summary>
    public static int ResampleStereoPcm(
        ReadOnlySpan<short> src,
        int srcFrames,
        int srcRate,
        int dstRate,
        short[] dst)
    {
        if (srcFrames <= 0 || srcRate <= 0 || dstRate <= 0) return 0;
        if (srcRate == dstRate)
        {
            int count = Math.Min(srcFrames, dst.Length / 2);
            src[..(count * 2)].CopyTo(dst);
            return count;
        }

        int outFrames = (int)Math.Round(srcFrames * (double)dstRate / srcRate);
        outFrames = Math.Min(outFrames, dst.Length / 2);
        if (outFrames <= 0) return 0;

        double step = (double)srcRate / dstRate;
        for (int i = 0; i < outFrames; i++)
        {
            double pos = i * step;
            int idx0 = (int)pos;
            int idx1 = Math.Min(idx0 + 1, srcFrames - 1);
            double frac = pos - idx0;

            double l = src[idx0 * 2] * (1.0 - frac) + src[idx1 * 2] * frac;
            double r = src[idx0 * 2 + 1] * (1.0 - frac) + src[idx1 * 2 + 1] * frac;
            dst[i * 2] = (short)Math.Clamp((int)Math.Round(l), short.MinValue, short.MaxValue);
            dst[i * 2 + 1] = (short)Math.Clamp((int)Math.Round(r), short.MinValue, short.MaxValue);
        }

        return outFrames;
    }

    /// <summary>
    /// Mixes optional system &amp; microphone stereo PCM buffers with independent percentage gains (10%–200%)
    /// and applies a smooth soft-clip limiter so loud peaks never distort.
    /// </summary>
    public static void MixStereoPcmWithLimiter(
        ReadOnlySpan<short> sys,
        ReadOnlySpan<short> mic,
        int sampleCount,
        int sysVolumePercent,
        int micVolumePercent,
        Span<short> output)
    {
        float sysGain = Math.Clamp(sysVolumePercent, 10, 200) / 100f;
        float micGain = Math.Clamp(micVolumePercent, 10, 200) / 100f;
        bool hasSys = sys.Length >= sampleCount;
        bool hasMic = mic.Length >= sampleCount;

        for (int i = 0; i < sampleCount; i++)
        {
            float v = 0f;
            if (hasSys) v += (sys[i] / 32768f) * sysGain;
            if (hasMic) v += (mic[i] / 32768f) * micGain;

            // Smooth soft limiter above 0.90 to mirror FFmpeg alimiter=limit=0.95 without harsh digital clipping
            float absV = MathF.Abs(v);
            if (absV > 0.90f)
            {
                float excess = absV - 0.90f;
                float limited = 0.90f + 0.08f * MathF.Tanh(excess / 0.08f);
                v = v < 0f ? -limited : limited;
            }

            int scaled = (int)MathF.Round(v * 32767f);
            output[i] = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
        }
    }

    private static unsafe void ConvertToStereo16Pcm(
        IntPtr srcPtr, int frames, int srcChannels, int srcBits, bool isFloat, byte[] dst)
    {
        fixed (byte* dstBase = dst)
        {
            short* outPcm = (short*)dstBase;
            if (isFloat && srcBits == 32)
            {
                float* src = (float*)srcPtr;
                for (int i = 0; i < frames; i++)
                {
                    int idx = i * srcChannels;
                    float l = src[idx];
                    float r = srcChannels > 1 ? src[idx + 1] : l;
                    outPcm[i * 2] = FloatToInt16(l);
                    outPcm[i * 2 + 1] = FloatToInt16(r);
                }
            }
            else if (!isFloat && srcBits == 16)
            {
                short* src = (short*)srcPtr;
                for (int i = 0; i < frames; i++)
                {
                    int idx = i * srcChannels;
                    short l = src[idx];
                    short r = srcChannels > 1 ? src[idx + 1] : l;
                    outPcm[i * 2] = l;
                    outPcm[i * 2 + 1] = r;
                }
            }
            else if (!isFloat && srcBits == 32)
            {
                int* src = (int*)srcPtr;
                for (int i = 0; i < frames; i++)
                {
                    int idx = i * srcChannels;
                    short l = (short)(src[idx] >> 16);
                    short r = srcChannels > 1 ? (short)(src[idx + 1] >> 16) : l;
                    outPcm[i * 2] = l;
                    outPcm[i * 2 + 1] = r;
                }
            }
        }
    }

    private static short FloatToInt16(float sample)
    {
        if (sample >= 1.0f) return short.MaxValue;
        if (sample <= -1.0f) return short.MinValue;
        return (short)(sample * 32767.0f);
    }

    private static void WriteWavHeader(Stream s, int sampleRate, short channels, short bitsPerSample, long dataLength)
    {
        uint clampedData = (uint)Math.Min(uint.MaxValue - 36, Math.Max(0, dataLength));
        using var bw = new BinaryWriter(s, System.Text.Encoding.ASCII, leaveOpen: true);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(clampedData + 36);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
        bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
        bw.Write(16);
        bw.Write(WAVE_FORMAT_PCM);
        bw.Write(channels);
        bw.Write(sampleRate);
        bw.Write(sampleRate * channels * (bitsPerSample / 8));
        bw.Write((short)(channels * (bitsPerSample / 8)));
        bw.Write(bitsPerSample);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        bw.Write(clampedData);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public int nSamplesPerSec;
        public int nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct WAVEFORMATEXTENSIBLE
    {
        public WAVEFORMATEX Format;
        public ushort Samples;
        public uint dwChannelMask;
        public Guid SubFormat;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
        public PROPERTYKEY(Guid g, uint p) { fmtid = g; pid = p; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public IntPtr ptr;
        public IntPtr ptr2;
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IMMDeviceCollection ppDevices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint pcDevices);
        [PreserveSig] int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        [PreserveSig] int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PROPERTYKEY pkey);
        [PreserveSig] int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint streamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr audioSessionGuid);
        [PreserveSig] int GetBufferSize(out uint pNumBufferFrames);
        [PreserveSig] int GetStreamLatency(out long phnsLatency);
        [PreserveSig] int GetCurrentPadding(out uint pNumPaddingFrames);
        [PreserveSig] int IsFormatSupported(int shareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        [PreserveSig] int GetMixFormat(out IntPtr ppDeviceFormat);
        [PreserveSig] int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr eventHandle);
        [PreserveSig] int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        [PreserveSig] int ReleaseBuffer(uint numFramesRead);
        [PreserveSig] int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }
}
