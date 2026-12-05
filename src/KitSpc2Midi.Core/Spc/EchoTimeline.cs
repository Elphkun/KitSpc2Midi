namespace KitSpc2Midi.Core.Spc;

/// <summary>
/// The DSP's echo settings over a song: which voices feed the echo, how loud it comes back, how
/// much of it feeds back and the delay. SNES music leans on the echo as its reverb; with strong
/// feedback a short note keeps sounding for half a second after the voice stops (Traverse's
/// "A Snowy Mountain": a 0.15 s stab rings into a held note).
/// </summary>
public sealed class EchoTimeline
{
    /// <summary>The echo registers, as <see cref="Register"/> reads them.</summary>
    public static readonly int[] Registers = { 0x0C, 0x1C, 0x2C, 0x3C, 0x0D, 0x4D, 0x6C, 0x7D, 0x0F, 0x1F, 0x2F, 0x3F, 0x4F, 0x5F, 0x6F, 0x7F };

    private readonly byte[] initial = new byte[128];
    // Per register, its writes in tick order (only changes are kept).
    private readonly Dictionary<int, List<(int Tick, byte Value)>> writes = new();

    public static EchoTimeline None { get; } = new();

    public EchoTimeline() { }

    /// <summary>Starts from the register values in the SPC file.</summary>
    public EchoTimeline(byte[] dspRegisters) => Array.Copy(dspRegisters, initial, Math.Min(128, dspRegisters.Length));

    /// <summary>Record a write to a DSP register (ignored unless it's an echo register).</summary>
    public void Write(int tick, int reg, int value)
    {
        if (Array.IndexOf(Registers, reg) < 0) return;
        if (!writes.TryGetValue(reg, out var list)) writes[reg] = list = new();
        if (Register(reg, int.MaxValue) == (byte)value) return;
        list.Add((tick, (byte)value));
    }

    /// <summary>A register's value at a tick.</summary>
    public int Register(int reg, int tick)
    {
        if (!writes.TryGetValue(reg, out var list) || list.Count == 0 || list[0].Tick > tick) return initial[reg & 0x7F];
        int lo = 0, hi = list.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (list[mid].Tick <= tick) lo = mid; else hi = mid - 1;
        }
        return list[lo].Value;
    }

    /// <summary>
    /// How long (seconds) the echo keeps a voice's note audible after the voice stops: until the
    /// echo tail falls to <paramref name="floor"/> of the note's own level. Zero when the voice
    /// doesn't feed the echo, the echo is off or too quiet to carry it.
    /// </summary>
    /// <remarks>
    /// Each pass round the echo comes back <c>f</c> times as loud (feedback times the filter's
    /// gain), every <c>D</c> seconds; it is heard at <c>g</c> of the dry level (echo volume over
    /// main volume, times the filter's gain). Echoes of a note longer than the delay overlap, so
    /// while it plays the tail builds to about <c>g / sqrt(1 - f²)</c>; after it stops that falls
    /// by <c>f</c> every <c>D</c>.
    /// </remarks>
    public double RingSeconds(int voice, int tick, double floor = 0.1)
    {
        if ((Register(0x4D, tick) & (1 << voice)) == 0) return 0;
        if ((Register(0x6C, tick) & 0x20) != 0) return 0;          // echo writes off: the buffer doesn't take new sound
        int edl = Register(0x7D, tick) & 0x0F;
        if (edl == 0) return 0;
        double delay = edl * 0.016;
        double main = (Math.Abs((sbyte)Register(0x0C, tick)) + Math.Abs((sbyte)Register(0x1C, tick))) / 2.0;
        double echo = (Math.Abs((sbyte)Register(0x2C, tick)) + Math.Abs((sbyte)Register(0x3C, tick))) / 2.0;
        if (main < 1) return 0;
        double fir = 0;
        for (int i = 0; i < 8; i++) fir += (sbyte)Register(i * 16 + 0x0F, tick);
        fir = Math.Abs(fir) / 128.0;
        double f = Math.Min(0.98, Math.Abs((sbyte)Register(0x0D, tick)) / 128.0 * fir);
        double g = echo / main * fir;
        double tail = g / Math.Sqrt(1 - f * f);
        if (tail <= floor) return 0;
        if (f < 0.01) return delay;                                  // one echo, no feedback
        return Math.Min(MaxRing, delay * (1 + Math.Log(floor / tail) / Math.Log(f)));
    }

    /// <summary>The longest ring credited to a note.</summary>
    public const double MaxRing = 1.0;
}
