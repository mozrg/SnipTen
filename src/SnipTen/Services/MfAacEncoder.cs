using System.Runtime.InteropServices;

namespace SnipTen.Services;

/// <summary>
/// Lightweight direct wrapper around Windows Inbox AAC-LC Media Foundation Transform (CLSID_AACMFTEncoder).
/// Encodes 48 kHz 16-bit Stereo PCM chunks into raw AAC-LC frames (1024 PCM samples/frame) for NativeMp4Muxer
/// without pulling in IMFSinkWriter's MP4 sink overhead.
/// </summary>
internal sealed unsafe class MfAacEncoder : IDisposable
{
    private const uint CLSCTX_INPROC_SERVER = 1;
    private const uint MFT_MESSAGE_NOTIFY_BEGIN_STREAMING = 0x10000000;
    private const uint MFT_MESSAGE_NOTIFY_START_OF_STREAM = 0x10000003;
    private const uint MFT_MESSAGE_COMMAND_DRAIN = 0x00000001;
    private const int MF_E_TRANSFORM_NEED_MORE_INPUT = unchecked((int)0xC00D6D72);
    private const int MF_E_TRANSFORM_STREAM_CHANGE = unchecked((int)0xC00D6D61);

    private static readonly Guid CLSID_AACMFTEncoder = new("93AF0C51-2275-45d2-A35B-F2BA21CAED00");
    private static readonly Guid IID_IMFTransform = new("bf94c121-5b05-4e6f-8000-ba598961414d");

    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00AA00389B71");
    private static readonly Guid MFAudioFormat_AAC = new("00001610-0000-0010-8000-00AA00389B71");
    private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid MF_MT_AUDIO_AVG_BYTES_PER_SECOND = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    private static readonly Guid MF_MT_AUDIO_BLOCK_ALIGNMENT = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    private static readonly Guid MF_MT_AAC_PAYLOAD_TYPE = new("bfbabe79-7434-4d1c-94f0-72a3b9e17188");
    private static readonly Guid MF_MT_USER_DATA = new("b6bc765f-4c3b-40a4-bd51-2535b66fe09d");

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid rclsid, IntPtr pUnkOuter, uint dwClsContext, ref Guid riid, out IntPtr ppv);
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr ppMFType);
    [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IntPtr ppIMFSample);
    [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(uint cbMaxLength, out IntPtr ppBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MFT_OUTPUT_STREAM_INFO
    {
        public uint dwFlags;
        public uint cbSize;
        public uint cbAlignment;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MFT_OUTPUT_DATA_BUFFER
    {
        public uint dwStreamID;
        public IntPtr pSample;
        public uint dwStatus;
        public IntPtr pEvents;
    }

    private IntPtr _mft;
    private readonly uint _outBufCapacity;
    private readonly byte[] _outScratch;
    private bool _disposed;

    public byte[] AudioSpecificConfig { get; }
    public int BitrateBps { get; }

    public delegate void AacFrameHandler(ReadOnlySpan<byte> frame);

    private MfAacEncoder(IntPtr mft, byte[] asc, int bitrateBps, uint outBufCap)
    {
        _mft = mft;
        AudioSpecificConfig = asc;
        BitrateBps = bitrateBps;
        _outBufCapacity = Math.Max(4096u, outBufCap);
        _outScratch = new byte[_outBufCapacity];
    }

    public static bool TryCreate(int sampleRate, int channels, int requestedKbps, out MfAacEncoder? encoder)
    {
        encoder = null;
        IntPtr mft = IntPtr.Zero;
        IntPtr inType = IntPtr.Zero;
        IntPtr outType = IntPtr.Zero;
        try
        {
            Guid clsid = CLSID_AACMFTEncoder;
            Guid iid = IID_IMFTransform;
            int hr = CoCreateInstance(ref clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, ref iid, out mft);
            if (hr < 0 || mft == IntPtr.Zero) return false;

            uint bytesPerSec = NativeDxgiVideoRecorder.ComputeMfAacBytesPerSecond(requestedKbps);

            // Configure PCM 16-bit input media type
            if (MFCreateMediaType(out inType) < 0) return false;
            SetGuid(inType, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
            SetGuid(inType, MF_MT_SUBTYPE, MFAudioFormat_PCM);
            SetUInt32(inType, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            SetUInt32(inType, MF_MT_AUDIO_SAMPLES_PER_SECOND, (uint)sampleRate);
            SetUInt32(inType, MF_MT_AUDIO_NUM_CHANNELS, (uint)channels);
            SetUInt32(inType, MF_MT_AUDIO_BLOCK_ALIGNMENT, (uint)(channels * 2));
            SetUInt32(inType, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, (uint)(sampleRate * channels * 2));

            // IMFTransform::SetInputType = slot 15
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, uint, int>)Vt(mft, 15))(mft, 0, inType, 0);
            if (hr < 0) return false;

            // Configure Raw AAC-LC output media type (PayloadType=0 = raw MP4 frames without ADTS headers)
            if (MFCreateMediaType(out outType) < 0) return false;
            SetGuid(outType, MF_MT_MAJOR_TYPE, MFMediaType_Audio);
            SetGuid(outType, MF_MT_SUBTYPE, MFAudioFormat_AAC);
            SetUInt32(outType, MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
            SetUInt32(outType, MF_MT_AUDIO_SAMPLES_PER_SECOND, (uint)sampleRate);
            SetUInt32(outType, MF_MT_AUDIO_NUM_CHANNELS, (uint)channels);
            SetUInt32(outType, MF_MT_AUDIO_AVG_BYTES_PER_SECOND, bytesPerSec);
            SetUInt32(outType, MF_MT_AAC_PAYLOAD_TYPE, 0);

            // IMFTransform::SetOutputType = slot 16
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, uint, int>)Vt(mft, 16))(mft, 0, outType, 0);
            if (hr < 0) return false;

            // Read back exact AudioSpecificConfig from IMFTransform::GetOutputCurrentType (slot 18) -> MF_MT_USER_DATA
            byte[] asc = NativeMp4Muxer.BuildDefaultAacLcAudioSpecificConfig(sampleRate, channels);
            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, out IntPtr, int>)Vt(mft, 18))(mft, 0, out IntPtr curOut) == 0 && curOut != IntPtr.Zero)
            {
                try
                {
                    Guid kUserData = MF_MT_USER_DATA;
                    byte[] userData = new byte[64];
                    fixed (byte* pUd = userData)
                    {
                        // IMFAttributes::GetBlob = slot 15
                        if (((delegate* unmanaged[Stdcall]<IntPtr, Guid*, byte*, uint, out uint, int>)Vt(curOut, 15))(
                                curOut, &kUserData, pUd, (uint)userData.Length, out uint actualLen) == 0 && actualLen >= 14)
                        {
                            // Windows MF_MT_USER_DATA for AAC = 12-byte HEAACWAVEINFO header followed by AudioSpecificConfig
                            int ascLen = (int)actualLen - 12;
                            if (ascLen is >= 2 and <= 16)
                                asc = userData.AsSpan(12, ascLen).ToArray();
                        }
                    }
                }
                finally { Marshal.Release(curOut); }
            }

            // IMFTransform::GetOutputStreamInfo = slot 7
            MFT_OUTPUT_STREAM_INFO osi = default;
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, MFT_OUTPUT_STREAM_INFO*, int>)Vt(mft, 7))(mft, 0, &osi);

            // IMFTransform::ProcessMessage = slot 23
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, UIntPtr, int>)Vt(mft, 23))(mft, MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, UIntPtr.Zero);
            ((delegate* unmanaged[Stdcall]<IntPtr, uint, UIntPtr, int>)Vt(mft, 23))(mft, MFT_MESSAGE_NOTIFY_START_OF_STREAM, UIntPtr.Zero);

            encoder = new MfAacEncoder(mft, asc, (int)(bytesPerSec * 8), osi.cbSize);
            mft = IntPtr.Zero; // Ownership transferred
            return true;
        }
        finally
        {
            if (outType != IntPtr.Zero) Marshal.Release(outType);
            if (inType != IntPtr.Zero) Marshal.Release(inType);
            if (mft != IntPtr.Zero) Marshal.Release(mft);
        }
    }

    public void EncodePcm(short[] pcmInterleaved, int sampleCount, long pts100Ns, long dur100Ns, AacFrameHandler onAacFrame)
    {
        if (_disposed || _mft == IntPtr.Zero || sampleCount <= 0) return;

        uint byteLen = (uint)(sampleCount * 2);
        IntPtr buf = IntPtr.Zero, sample = IntPtr.Zero;
        try
        {
            if (MFCreateMemoryBuffer(byteLen, out buf) < 0) return;
            if (((delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, IntPtr, IntPtr, int>)Vt(buf, 3))(buf, out IntPtr pDst, IntPtr.Zero, IntPtr.Zero) == 0)
            {
                fixed (short* pSrc = pcmInterleaved)
                    Buffer.MemoryCopy(pSrc, (void*)pDst, byteLen, byteLen);
                ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(buf, 4))(buf);
                ((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Vt(buf, 6))(buf, byteLen);
            }

            if (MFCreateSample(out sample) < 0) return;
            ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vt(sample, 42))(sample, buf);
            ((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Vt(sample, 36))(sample, pts100Ns);
            ((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Vt(sample, 38))(sample, dur100Ns);

            // IMFTransform::ProcessInput = slot 24
            int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, uint, int>)Vt(_mft, 24))(_mft, 0, sample, 0);
            if (hr >= 0)
            {
                DrainOutputs(onAacFrame);
            }
        }
        finally
        {
            if (sample != IntPtr.Zero) Marshal.Release(sample);
            if (buf != IntPtr.Zero) Marshal.Release(buf);
        }
    }

    public void Flush(AacFrameHandler onAacFrame)
    {
        if (_disposed || _mft == IntPtr.Zero) return;
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, UIntPtr, int>)Vt(_mft, 23))(_mft, MFT_MESSAGE_COMMAND_DRAIN, UIntPtr.Zero);
        DrainOutputs(onAacFrame);
    }

    private void DrainOutputs(AacFrameHandler onAacFrame)
    {
        for (int guard = 0; guard < 16; guard++)
        {
            IntPtr outBuf = IntPtr.Zero, outSample = IntPtr.Zero;
            try
            {
                if (MFCreateMemoryBuffer(_outBufCapacity, out outBuf) < 0) break;
                if (MFCreateSample(out outSample) < 0) break;
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vt(outSample, 42))(outSample, outBuf);

                var odb = new MFT_OUTPUT_DATA_BUFFER { dwStreamID = 0, pSample = outSample };
                // IMFTransform::ProcessOutput = slot 25
                int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, MFT_OUTPUT_DATA_BUFFER*, out uint, int>)Vt(_mft, 25))(
                    _mft, 0, 1, &odb, out _);

                if (odb.pEvents != IntPtr.Zero) Marshal.Release(odb.pEvents);
                if (hr == MF_E_TRANSFORM_NEED_MORE_INPUT || hr == MF_E_TRANSFORM_STREAM_CHANGE || hr < 0)
                    break;

                if (((delegate* unmanaged[Stdcall]<IntPtr, out IntPtr, out uint, out uint, int>)Vt(outBuf, 3))(
                        outBuf, out IntPtr pData, out _, out uint curLen) == 0)
                {
                    try
                    {
                        if (curLen > 0 && curLen <= _outScratch.Length && pData != IntPtr.Zero)
                        {
                            Marshal.Copy(pData, _outScratch, 0, (int)curLen);
                            onAacFrame(_outScratch.AsSpan(0, (int)curLen));
                        }
                    }
                    finally
                    {
                        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vt(outBuf, 4))(outBuf);
                    }
                }
            }
            finally
            {
                if (outSample != IntPtr.Zero) Marshal.Release(outSample);
                if (outBuf != IntPtr.Zero) Marshal.Release(outBuf);
            }
        }
    }

    private static IntPtr Vt(IntPtr obj, int index) => (*(IntPtr**)obj)[index];
    private static void SetUInt32(IntPtr a, Guid k, uint v) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Vt(a, 21))(a, &k, v);
    private static void SetGuid(IntPtr a, Guid k, Guid v) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Vt(a, 24))(a, &k, &v);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_mft != IntPtr.Zero)
        {
            Marshal.Release(_mft);
            _mft = IntPtr.Zero;
        }
    }
}
