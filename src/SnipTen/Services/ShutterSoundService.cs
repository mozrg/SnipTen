using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace SnipTen.Services;

/// <summary>
/// Plays a calm, gentle, quiet confirmation sound (CC0 acoustic kalimba note embedded as WAV resource,
/// pinned once in memory, zero UI blocking) using Windows built-in winmm.dll PlaySound.
/// </summary>
public static class ShutterSoundService
{
    private const string EmbeddedWavName = "SnipTen.Assets.shutter_soft.wav";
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
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedWavName);
            if (stream != null)
            {
                using var ms = new MemoryStream((int)stream.Length);
                stream.CopyTo(ms);
                byte[] bytes = ms.ToArray();
                if (bytes.Length > 44 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F')
                    return bytes;
            }
        }
        catch { }

        return BuildFallbackSoftToneWav();
    }

    private static byte[] BuildFallbackSoftToneWav()
    {
        const int sampleRate = 22050;
        const int durationMs = 220;
        int sampleCount = sampleRate * durationMs / 1000;
        var pcm = new short[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            double t = i / (double)sampleRate;
            double attack = Math.Min(1.0, t / 0.008);
            double decay = Math.Exp(-t * 14.0);
            double wave = Math.Sin(2.0 * Math.PI * 660.0 * t) * 0.7 + Math.Sin(2.0 * Math.PI * 1320.0 * t) * 0.3;
            double sample = Math.Clamp(wave * attack * decay * 0.22, -0.95, 0.95);
            pcm[i] = (short)(sample * short.MaxValue);
        }

        int dataBytes = sampleCount * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var bw = new BinaryWriter(ms);
        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(dataBytes);
        foreach (short s in pcm)
            bw.Write(s);
        return ms.ToArray();
    }
}
