using System.IO;
using System.Runtime.InteropServices;

namespace SnipTen.Services;

/// <summary>
/// Plays a subtle, crisp mechanical camera-shutter click synthesized once in memory (zero external WAV assets,
/// zero UI blocking) using Windows built-in winmm.dll PlaySound.
/// </summary>
public static class ShutterSoundService
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;

    private static readonly Lazy<byte[]> ShutterWavBytes = new(BuildShutterWav);
    private static GCHandle _pinnedWav;
    private static readonly object _pinLock = new();

    [DllImport("winmm.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

    public static void PlayIfEnabled(bool enabled)
    {
        if (!enabled) return;
        try
        {
            IntPtr ptr = GetPinnedWavPointer();
            if (ptr != IntPtr.Zero)
                PlaySound(ptr, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch { }
    }

    private static IntPtr GetPinnedWavPointer()
    {
        lock (_pinLock)
        {
            if (!_pinnedWav.IsAllocated)
            {
                byte[] wav = ShutterWavBytes.Value;
                _pinnedWav = GCHandle.Alloc(wav, GCHandleType.Pinned);
            }
            return _pinnedWav.AddrOfPinnedObject();
        }
    }

    internal static byte[] BuildShutterWav()
    {
        const int sampleRate = 22050;
        const int durationMs = 48;
        int sampleCount = sampleRate * durationMs / 1000;
        var pcm = new short[sampleCount];
        var rng = new Random(1014);

        // Two tight damped transients ~16ms apart (curtain open + close) for a clean, quiet modern shutter click
        for (int i = 0; i < sampleCount; i++)
        {
            double t = i / (double)sampleRate;
            double env1 = Math.Exp(-t * 210.0);
            double t2 = t - 0.017;
            double env2 = t2 >= 0 ? Math.Exp(-t2 * 260.0) * 0.65 : 0.0;

            double noise = rng.NextDouble() * 2.0 - 1.0;
            double click1 = (Math.Sin(2.0 * Math.PI * 1650.0 * t) * 0.45 + noise * 0.55) * env1;
            double click2 = t2 >= 0
                ? (Math.Sin(2.0 * Math.PI * 1120.0 * t2) * 0.50 + noise * 0.50) * env2
                : 0.0;

            double sample = Math.Clamp((click1 + click2) * 0.34, -0.95, 0.95);
            pcm[i] = (short)(sample * short.MaxValue);
        }

        int dataBytes = sampleCount * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);
        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16); // PCM chunk size
        bw.Write((short)1); // PCM
        bw.Write((short)1); // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2); // ByteRate
        bw.Write((short)2); // BlockAlign
        bw.Write((short)16); // BitsPerSample
        bw.Write("data"u8);
        bw.Write(dataBytes);
        foreach (short s in pcm)
            bw.Write(s);
        return ms.ToArray();
    }
}
