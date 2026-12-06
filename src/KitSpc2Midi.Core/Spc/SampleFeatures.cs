namespace KitSpc2Midi.Core.Spc;

/// <summary>What a sample sounds like, measured from its data and from how the song plays it.</summary>
public sealed class SampleFeatures
{
    public required int Index { get; init; }
    /// <summary>The sample has a steady pitch (YIN found a clear period).</summary>
    public required bool Pitched { get; init; }
    /// <summary>Share of the tone's energy in the fundamental (1 = a sine wave), for pitched samples.</summary>
    public double Fundamental { get; init; }
    /// <summary>Energy-weighted mean harmonic number, 1 = pure fundamental; higher is brighter.</summary>
    public double Brightness { get; init; }
    /// <summary>Energy in odd harmonics (3, 5, 7...) over even ones (2, 4, 6...). Squares and clarinets are high.</summary>
    public double OddEvenRatio { get; init; }
    /// <summary>
    /// <see cref="Brightness"/> measured at the period the loop really repeats at (the one whose
    /// harmonics hold the most energy, within a semitone of the tuned key), rather than at the key.
    /// </summary>
    public double TrueBrightness { get; init; }
    /// <summary>How much more of the loop's energy that true period's harmonics hold than the tuned key's (1 = the same).</summary>
    public double PeriodGain { get; init; } = 1;
    /// <summary>Zero crossings per second at the pitch the song mostly plays it; a rough measure of noisiness or brightness for drums.</summary>
    public double CrossingsPerSecond { get; init; }
    /// <summary>Length in seconds at the pitch the song mostly plays it (one-shot samples only; 0 for looped).</summary>
    public double ShotSeconds { get; init; }

    /// <summary>How many times the song keys it on.</summary>
    public int Uses { get; init; }
    /// <summary>Median key the song plays it at (null when not pitched).</summary>
    public int? MedianKey { get; init; }
    /// <summary>Median time (seconds) from key-on to 90 % of the note's peak level.</summary>
    public double AttackSeconds { get; init; }
    /// <summary>Median level 0.3 s into notes that last that long, as a share of their peak (1 = held flat, 0 = gone).</summary>
    public double? HeldLevel { get; init; }
    /// <summary>Median note length in seconds, key-on to the next key-on, key-off or silence.</summary>
    public double NoteSeconds { get; init; }

    public bool Loops { get; init; }
    /// <summary>
    /// Length of the loop in periods of the sample's pitch (looped, pitched samples; 0 otherwise).
    /// A single-cycle loop (1-4 periods) is a synthetic wave: organ, square, saw. A long loop
    /// (dozens of periods) holds a recorded tone that moves: strings, choir, ensembles.
    /// </summary>
    public double LoopPeriods { get; init; }
    /// <summary>
    /// Length of the part before the loop, in periods of the sample's pitch (pitched samples).
    /// A few periods means the tone starts steady at once (organ); a long one holds an attack
    /// transient (a pluck, a bow, a breath) recorded before the sustained part.
    /// </summary>
    public double PreLoopPeriods { get; init; }
    /// <summary>Share of its longer notes (0.3 s or more) whose pitch wavers by more than 10 cents: vibrato.</summary>
    public double Vibrato { get; init; }
    /// <summary>
    /// How far (semitones) a one-shot's pitch moves from its first half to its second; null when
    /// it doesn't glide steadily (or loops). A struck drum head drops as it dies away (Donkey
    /// Kong Country's congas fall almost two semitones); a string or a piano holds its pitch.
    /// </summary>
    public double? PitchGlide { get; init; }
    /// <summary>The keys the song plays it at, lowest first (pitched samples).</summary>
    public IReadOnlyList<int> Keys { get; init; } = Array.Empty<int>();

    /// <summary>Pitch drop (semitones) over a one-shot that makes it a drum, however clear its pitch.</summary>
    public const double DrumGlide = -1.5;
    /// <summary>A drum tuned to a pitch: a one-shot whose pitch drops as it dies away.</summary>
    public bool TunedDrum => !Loops && PitchGlide is <= DrumGlide;
    /// <summary>Fewer periods than this in a low one-shot make it a thump, not a note.</summary>
    public const double ThumpPeriods = 8;
    /// <summary>
    /// A low one-shot that holds only a few periods of its pitch: a kick or a low tom. YIN finds a
    /// period in the two or three swings of a drum head (Super Street Fighter II's "Blanka" kicks
    /// at A0, Final Fantasy IV's "Epilogue" at C1), but a bass string rings for dozens.
    /// </summary>
    /// <summary>
    /// Or one the song plays below C0 (16 Hz), under hearing: what sounds is the click of the
    /// attack and the swing of a slow wave, a synth kick (Fatal Fury Special's "Billy Kane"
    /// sweeps a single sine cycle down there).
    /// </summary>
    /// <summary>
    /// Or a one-shot the song strikes at one or two keys only, all below the lowest string of a
    /// bass: Chrono Trigger slows a bass pluck to an eighth of its speed for a kick, always at
    /// the same pitch. A bass line moves.
    /// </summary>
    public bool Thump => Pitched && (MedianKey is < SubsonicKey
        || !Loops && PreLoopPeriods is > 0 and < ThumpPeriods && MedianKey is < 48
        || !Loops && Keys.Count is > 0 and <= 2 && Keys[^1] < BassFloorKey && NoteSeconds < 0.5);
    /// <summary>E1, the open low string of a four-string bass.</summary>
    public const int BassFloorKey = 28;
    /// <summary>C0: a median key under this is below hearing.</summary>
    public const int SubsonicKey = 12;

    public static Dictionary<int, SampleFeatures> Measure(VoiceLog log, IReadOnlyDictionary<int, double?> baseKeys)
    {
        var result = new Dictionary<int, SampleFeatures>();
        var notes = NoteShapes(log);
        foreach (var s in log.Samples.All)
        {
            var shapes = notes.Where(n => n.Sample == s.Index).ToList();
            double? key = baseKeys.GetValueOrDefault(s.Index);
            bool pitched = key != null && s.Clarity >= 0.7;
            double medianSemis = shapes.Count == 0 ? 0 : Median(shapes.Select(n => n.Semitones));
            double rate = 32000 * Math.Pow(2, medianSemis / 12);

            double fund = 0, bright = 0, oddEven = 1, trueBright = 0, gain = 1;
            if (pitched && s.Loops) (fund, bright, oddEven, trueBright, gain) = Harmonics(s, key!.Value);

            double period = key is double bk ? 32000 / (440 * Math.Pow(2, (bk - 69) / 12)) : 0;
            var held = shapes.Where(n => n.Held != null).Select(n => n.Held!.Value).ToList();
            double? glide = null;
            if (pitched && !s.Loops
                && PitchDetector.DetectStretch(s, 0, s.Pcm.Length / 2, key!.Value) is double first
                && PitchDetector.DetectStretch(s, s.Pcm.Length / 2, s.Pcm.Length, key.Value) is double second)
                glide = second - first;
            result[s.Index] = new SampleFeatures
            {
                Index = s.Index,
                Pitched = pitched,
                Fundamental = fund,
                Brightness = bright,
                OddEvenRatio = oddEven,
                TrueBrightness = trueBright,
                PeriodGain = gain,
                CrossingsPerSecond = Crossings(s) * rate,
                ShotSeconds = s.Loops ? 0 : s.Pcm.Length / rate,
                Uses = shapes.Count,
                MedianKey = pitched && shapes.Count > 0 ? (int)Math.Round(key!.Value + medianSemis) : null,
                AttackSeconds = shapes.Count == 0 ? 0 : Median(shapes.Select(n => n.Attack)),
                HeldLevel = held.Count == 0 ? null : Median(held),
                NoteSeconds = shapes.Count == 0 ? 0 : Median(shapes.Select(n => n.Length)),
                Loops = s.Loops,
                LoopPeriods = pitched && s.Loops && period > 0 ? (s.Pcm.Length - s.LoopStart) / period : 0,
                PreLoopPeriods = pitched && period > 0 ? (s.Loops ? s.LoopStart : s.Pcm.Length) / period : 0,
                Vibrato = shapes.Count(n => n.Vibrato != null) is int longNotes and > 0
                    ? (double)shapes.Count(n => n.Vibrato == true) / longNotes : 0,
                PitchGlide = glide,
                Keys = pitched ? shapes.Select(n => (int)Math.Round(key!.Value + n.Semitones)).Distinct().OrderBy(k => k).ToList() : Array.Empty<int>(),
            };
        }
        return result;
    }

    private record NoteShape(int Sample, double Semitones, double Attack, double? Held, double Length, bool? Vibrato);

    private static List<NoteShape> NoteShapes(VoiceLog log)
    {
        var list = new List<NoteShape>();
        const double dt = VoiceLog.TickSeconds;
        int heldTick = (int)Math.Round(0.3 / dt);
        for (int v = 0; v < 8; v++)
        {
            var ons = log.KeyOns[v];
            var offs = log.KeyOffs[v];
            for (int i = 0; i < ons.Count; i++)
            {
                int start = ons[i].Tick;
                int end = i + 1 < ons.Count ? ons[i + 1].Tick : log.Ticks;
                int off = offs.FirstOrDefault(t => t > start, int.MaxValue);
                end = Math.Min(end, off);
                // Peak and attack within the first second.
                double peak = 0; int peakAt = start;
                for (int t = start; t < Math.Min(end, start + 1000); t++)
                    if (log.States[v][t].Level > peak) { peak = log.States[v][t].Level; peakAt = t; }
                if (peak <= 0) continue;
                int attackAt = start;
                while (attackAt < peakAt && log.States[v][attackAt].Level < 0.9 * peak) attackAt++;
                int silentAt = end;
                for (int t = peakAt; t < end; t++) if (log.States[v][t].Level < 0.01 * peak) { silentAt = t; break; }
                double? held = silentAt - start > heldTick ? log.States[v][start + heldTick].Level / peak
                    : silentAt - start > heldTick / 2 && silentAt < end ? 0 : null; // died away before 0.3 s on its own
                bool? vibrato = null;
                if (silentAt - start > heldTick)
                {
                    int lo = int.MaxValue, hi = 0;
                    for (int t = start + 20; t < start + heldTick; t++)
                    {
                        int p = log.States[v][t].Pitch;
                        lo = Math.Min(lo, p); hi = Math.Max(hi, p);
                    }
                    vibrato = lo > 0 && 1200 * Math.Log2((double)hi / lo) > 10;
                }
                list.Add(new NoteShape(ons[i].Sample, Extract.Semitones(ons[i].Pitch), (attackAt - start) * dt, held, (silentAt - start) * dt, vibrato));
            }
        }
        return list;
    }

    // Kept here so the Spc namespace doesn't depend on Conversion.
    private static class Extract
    {
        public static double Semitones(int p) => p <= 0 ? -96 : 12 * Math.Log2(p / 4096.0);
    }

    private static double Median(IEnumerable<double> xs)
    {
        var s = xs.OrderBy(x => x).ToList();
        return s.Count == 0 ? 0 : s[s.Count / 2];
    }

    /// <summary>Zero crossings per sample of the sample's data (the part after the attack, looped if it loops).</summary>
    private static double Crossings(BrrSample s)
    {
        var pcm = s.Pcm;
        if (pcm.Length < 2) return 0;
        int from = s.Loops ? s.LoopStart : 0;
        int n = 0, count = 0;
        double mean = 0;
        for (int i = from; i < pcm.Length; i++) mean += pcm[i];
        mean /= Math.Max(1, pcm.Length - from);
        for (int i = from + 1; i < pcm.Length; i++)
        {
            n++;
            if ((pcm[i - 1] - mean < 0) != (pcm[i] - mean < 0)) count++;
        }
        return n == 0 ? 0 : (double)count / n;
    }

    /// <summary>
    /// Harmonic content of the loop, from a DFT over a whole number of periods at the tuned key;
    /// with the brightness at the loop's true period and how much better that period fits.
    /// </summary>
    private static (double Fundamental, double Brightness, double OddEven, double TrueBrightness, double Gain) Harmonics(BrrSample s, double baseKey)
    {
        double period = 32000 / (440 * Math.Pow(2, (baseKey - 69) / 12));
        int loopLen = s.Pcm.Length - s.LoopStart;
        if (loopLen < 8 || period < 4) return (0, 0, 1, 0, 1);
        var atKey = Spectrum(s, period, loopLen);
        double total = atKey.Sum();
        if (total <= 0) return (0, 0, 1, 0, 1);
        double odd = 0, even = 0;
        for (int h = 2; h <= 16; h++) { if (h % 2 == 1) odd += atKey[h]; else even += atKey[h]; }

        // The base key is tuned to the nearest note the song plays (a third of a semitone off, at
        // times), and a cycle a few cents off smears its upper harmonics over a few thousand
        // samples: Chrono Trigger's trumpet reads a shade duller in some songs than in others.
        // The true period is the one whose harmonics hold the most of the loop's energy; look
        // for it within a semitone. A loop of whole cycles repeats exactly at a whole fraction
        // of its length: try those too.
        var tries = Enumerable.Range(-24, 49).Select(i => period * (1 + i * 0.0025)).ToList();
        for (int k = Math.Max(1, (int)(loopLen / period / 1.06)); k <= loopLen / period / 0.94 + 1; k++)
            if (Math.Abs(loopLen / (double)k / period - 1) <= 0.06) tries.Add(loopLen / (double)k);
        double best = period, bestEnergy = total;
        foreach (double p in tries)
        {
            double e = Spectrum(s, p, loopLen).Sum();
            if (e > bestEnergy * (1 + 1e-9)) { bestEnergy = e; best = p; }
        }
        var atBest = best == period ? atKey : Spectrum(s, best, loopLen);
        return (atKey[1] / total, Bright(atKey), even <= 0 ? 99 : odd / even, Bright(atBest), bestEnergy / total);
    }

    private static double Bright(double[] energy)
    {
        double total = energy.Sum(), b = 0;
        for (int h = 1; h <= 16; h++) b += h * energy[h] / total;
        return b;
    }

    /// <summary>Energy in harmonics 1-16 of <paramref name="period"/>, over about 4096 samples of the loop played round.</summary>
    private static double[] Spectrum(BrrSample s, double period, int loopLen)
    {
        int periods = Math.Max(1, (int)(4096 / period));
        int n = (int)Math.Round(periods * period);
        var x = new double[n];
        for (int i = 0; i < n; i++) x[i] = s.Pcm[s.LoopStart + i % loopLen];
        double mean = x.Average();
        var energy = new double[17];
        for (int h = 1; h <= 16; h++)
        {
            double re = 0, im = 0, w = 2 * Math.PI * h * periods / n;
            for (int i = 0; i < n; i++) { re += (x[i] - mean) * Math.Cos(w * i); im += (x[i] - mean) * Math.Sin(w * i); }
            energy[h] = (re * re + im * im) / ((double)n * n);
        }
        return energy;
    }
}
