namespace KitSpc2Midi.Core.Spc;

/// <summary>One BRR sample, decoded to 16-bit PCM at its own rate (32 kHz at pitch $1000).</summary>
public sealed class BrrSample
{
    /// <summary>The SRCN (sample number) the driver used for it.</summary>
    public required int Index { get; init; }
    public required int StartAddress { get; init; }
    public required int LoopAddress { get; init; }
    public required short[] Pcm { get; init; }
    /// <summary>Where the loop starts in <see cref="Pcm"/>, or -1 for a one-shot sample.</summary>
    public required int LoopStart { get; init; }
    public bool Loops => LoopStart >= 0;
    /// <summary>A fingerprint of the BRR data, the same for the same sample in any game or song.</summary>
    public required string Hash { get; init; }
    /// <summary>
    /// The pitch the sample sounds at when played at its own rate, in fractional MIDI keys
    /// (69 = A440), or null when no steady pitch was found (drums, noise bursts).
    /// </summary>
    public double? BaseKey { get; set; }
    /// <summary>How clear the detected pitch is, 0-1 (1 = perfectly periodic).</summary>
    public double Clarity { get; set; }
}

/// <summary>The samples a song keyed on, collected as it plays.</summary>
public sealed class SampleBank
{
    private readonly Dictionary<int, BrrSample> _byIndex = new();
    public IReadOnlyCollection<BrrSample> All => _byIndex.Values;

    public BrrSample? this[int index] => _byIndex.GetValueOrDefault(index);

    /// <summary>Decode sample <paramref name="srcn"/> from RAM the first time it's used.</summary>
    internal void Note(byte[] ram, int dirPage, int srcn)
    {
        int entry = (dirPage + 4 * srcn) & 0xffff;
        int start = ram[entry] | (ram[(entry + 1) & 0xffff] << 8);
        int loop = ram[(entry + 2) & 0xffff] | (ram[(entry + 3) & 0xffff] << 8);
        if (_byIndex.TryGetValue(srcn, out var known) && known.StartAddress == start && known.LoopAddress == loop) return;
        var s = Decode(ram, srcn, start, loop);
        (s.BaseKey, s.Clarity) = PitchDetector.Detect(s);
        _byIndex[srcn] = s;
    }

    /// <summary>Decode a BRR sample: 9-byte blocks (a header and 16 four-bit samples) up to the block flagged END.</summary>
    public static BrrSample Decode(byte[] ram, int srcn, int start, int loop)
    {
        var pcm = new List<short>();
        var hash = new System.IO.Hashing.XxHash64();
        int old = 0, older = 0;
        int adr = start;
        int loopStart = -1;
        for (int block = 0; block < 4096; block++) // 64 KB / 9 bytes at most
        {
            if (adr == loop && loopStart < 0) loopStart = pcm.Count;
            int header = ram[adr & 0xffff];
            hash.Append(new[] { (byte)header });
            int shift = header >> 4, filter = (header >> 2) & 3;
            for (int i = 0; i < 16; i++)
            {
                int b = ram[(adr + 1 + (i >> 1)) & 0xffff];
                if ((i & 1) == 0) hash.Append(new[] { (byte)b });
                int s = (i & 1) == 0 ? b >> 4 : b & 0xf;
                if (s > 7) s -= 16;
                s = shift <= 12 ? (s << shift) >> 1 : (s >> 3) << 12;
                switch (filter)
                {
                    case 1: s += old + (-old >> 4); break;
                    case 2: s += 2 * old + ((3 * -old) >> 5) - older + (older >> 4); break;
                    case 3: s += 2 * old + ((13 * -old) >> 6) - older + ((3 * older) >> 4); break;
                }
                s = Math.Clamp(s, -0x8000, 0x7fff);
                s = (short)(s * 2) >> 1; // the DSP keeps 15 bits
                pcm.Add((short)(s * 2));
                older = old;
                old = s;
            }
            if ((header & 1) != 0)
            {
                bool loops = (header & 2) != 0;
                return new BrrSample
                {
                    Index = srcn, StartAddress = start, LoopAddress = loop, Pcm = pcm.ToArray(),
                    LoopStart = loops && loopStart >= 0 ? loopStart : loops ? Math.Max(0, (loop - start) / 9 * 16) : -1,
                    Hash = Convert.ToHexString(hash.GetCurrentHash()),
                };
            }
            adr += 9;
        }
        return new BrrSample
        {
            Index = srcn, StartAddress = start, LoopAddress = loop, Pcm = pcm.ToArray(), LoopStart = -1,
            Hash = Convert.ToHexString(hash.GetCurrentHash()),
        };
    }
}
