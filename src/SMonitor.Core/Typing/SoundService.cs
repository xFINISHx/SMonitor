using System.Runtime.InteropServices;
using SMonitor.Core.Settings;

namespace SMonitor.Core.Typing;

/// <summary>Synthesises short UI sounds in memory (no asset files) and plays them through winmm.</summary>
public sealed class SoundService : IDisposable
{
    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
    private static extern bool PlaySound(IntPtr data, IntPtr hmod, uint flags);
    private const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4, SND_PURGE = 0x40;

    private readonly Dictionary<(SoundStyle, int), (byte[] data, GCHandle pin)> _cache = new();

    public static byte[] Synthesize(SoundStyle style, int volumePercent)
    {
        const int rate = 44100;
        double dur = style switch { SoundStyle.Click => 0.045, SoundStyle.Tick => 0.030, _ => 0.085 };
        int n = (int)(rate * dur);
        double gain = Math.Clamp(volumePercent, 0, 100) / 100.0 * 0.85;
        var rnd = new Random(7);
        var samples = new short[n];
        double lp = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            double v = style switch
            {
                SoundStyle.Click =>
                    // high-passed noise burst + short body tone = mechanical "click"
                    HighPass(ref lp, rnd.NextDouble() * 2 - 1) * Math.Exp(-t / 0.0035) * 0.9 +
                    Math.Sin(2 * Math.PI * 1900 * t) * Math.Exp(-t / 0.006) * 0.5,
                SoundStyle.Tick =>
                    Math.Sin(2 * Math.PI * 3200 * t) * Math.Exp(-t / 0.005),
                _ => // soft "pop": sine whose pitch falls from 700 Hz to 220 Hz
                    Math.Sin(2 * Math.PI * (220 * t + 480 * 0.02 * (1 - Math.Exp(-t / 0.02)))) * Math.Exp(-t / 0.025),
            };
            // tiny fade-in avoids a speaker "thump"
            double fade = Math.Min(1.0, i / 24.0);
            samples[i] = (short)Math.Clamp(v * fade * gain * short.MaxValue, short.MinValue, short.MaxValue);
        }
        return ToWav(samples, rate);
    }

    private static double HighPass(ref double state, double x)
    {
        state += (x - state) * 0.15;
        return x - state;
    }

    private static byte[] ToWav(short[] pcm, int rate)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int dataLen = pcm.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dataLen);
        foreach (var s in pcm) w.Write(s);
        return ms.ToArray();
    }

    public void Play(SoundStyle style, int volume)
    {
        if (volume <= 0) return;
        volume = (volume + 2) / 5 * 5; // limit the number of cached variants
        try
        {
            (byte[] data, GCHandle pin) entry;
            lock (_cache)
            {
                if (!_cache.TryGetValue((style, volume), out entry))
                {
                    var data = Synthesize(style, volume);
                    entry = (data, GCHandle.Alloc(data, GCHandleType.Pinned));
                    _cache[(style, volume)] = entry;
                }
            }
            PlaySound(entry.pin.AddrOfPinnedObject(), IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
        }
        catch { /* sound is a nicety, never fatal */ }
    }

    public void Dispose()
    {
        PlaySound(IntPtr.Zero, IntPtr.Zero, SND_PURGE);
        lock (_cache) { foreach (var e in _cache.Values) if (e.pin.IsAllocated) e.pin.Free(); _cache.Clear(); }
    }
}
