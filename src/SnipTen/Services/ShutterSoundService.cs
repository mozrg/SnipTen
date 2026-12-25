using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using SnipTen.Models;

namespace SnipTen.Services;

/// <summary>
/// Plays a calm, gentle, quiet confirmation sound for screenshots (3 curated open-source presets +
/// optional custom .wav file), pinned in memory with zero UI blocking via Windows built-in winmm.dll PlaySound.
/// </summary>
public static class ShutterSoundService
{
    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;
    private const uint SND_FILENAME = 0x00020000;
    private const long MaxCustomWavBytes = 4L * 1024 * 1024;

    private static readonly ConcurrentDictionary<ShutterSoundPreset, IntPtr> PinnedPresetPtrs = new();
    private static readonly List<GCHandle> PinnedHandles = [];
    private static readonly object PinLock = new();

    [DllImport("winmm.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

    [DllImport("winmm.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);

    public static void PlayIfEnabled(bool enabled)
    {
        if (!enabled) return;
        PlayPreview(ShutterSoundPreset.SoftShutter, null);
    }

    public static void PlayIfEnabled(AppSettings settings)
    {
        if (!settings.PlayShutterSound) return;
        PlayPreview(settings.ShutterSoundPreset, settings.CustomShutterSoundPath);
    }

    public static void PlayPreview(ShutterSoundPreset preset, string? customWavPath)
    {
        try
        {
            if (preset == ShutterSoundPreset.CustomFile && IsValidCustomWav(customWavPath))
            {
                PlaySound(customWavPath!, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
                return;
            }

            var effectivePreset = preset == ShutterSoundPreset.CustomFile
                ? ShutterSoundPreset.SoftShutter
                : preset;

            IntPtr ptr = GetPinnedPresetPointer(effectivePreset);
            if (ptr != IntPtr.Zero)
                PlaySound(ptr, IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch { }
    }

    public static bool IsValidCustomWav(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) return false;
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length <= 44 || fi.Length > MaxCustomWavBytes) return false;
            byte[] header = new byte[12];
            using var fs = File.OpenRead(path);
            if (fs.Read(header, 0, 12) < 12) return false;
            return header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F'
                && header[8] == 'W' && header[9] == 'A' && header[10] == 'V' && header[11] == 'E';
        }
        catch { return false; }
    }

    private static IntPtr GetPinnedPresetPointer(ShutterSoundPreset preset)
    {
        if (PinnedPresetPtrs.TryGetValue(preset, out IntPtr existing))
            return existing;

        lock (PinLock)
        {
            if (PinnedPresetPtrs.TryGetValue(preset, out existing))
                return existing;

            byte[] wav = BuildShutterWav(preset);
            var handle = GCHandle.Alloc(wav, GCHandleType.Pinned);
            PinnedHandles.Add(handle);
            IntPtr ptr = handle.AddrOfPinnedObject();
            PinnedPresetPtrs[preset] = ptr;
            return ptr;
        }
    }

    internal static byte[] BuildShutterWav() => BuildShutterWav(ShutterSoundPreset.SoftShutter);

    internal static byte[] BuildShutterWav(ShutterSoundPreset preset)
    {
        string resName = preset switch
        {
            ShutterSoundPreset.CalmClick => "SnipTen.Assets.shutter_click.wav",
            ShutterSoundPreset.SoftTap => "SnipTen.Assets.shutter_tap.wav",
            _ => "SnipTen.Assets.shutter_soft.wav"
        };

        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resName);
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

        return BuildFallbackSoftWav();
    }

    private static byte[] BuildFallbackSoftWav()
    {
        const int sampleRate = 22050;
        const int durationMs = 70;
        int sampleCount = sampleRate * durationMs / 1000;
        var pcm = new short[sampleCount];

        for (int i = 0; i < sampleCount; i++)
        {
            double t = i / (double)sampleRate;
            double attack = Math.Min(1.0, t / 0.004);
            double decay = Math.Exp(-t * 58.0);
            double wave = Math.Sin(2.0 * Math.PI * 520.0 * t) * 0.65 + Math.Sin(2.0 * Math.PI * 1040.0 * t) * 0.35;
            double sample = Math.Clamp(wave * attack * decay * 0.18, -0.95, 0.95);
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
