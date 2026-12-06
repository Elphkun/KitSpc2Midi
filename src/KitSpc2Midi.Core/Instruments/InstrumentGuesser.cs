using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Core.Instruments;

/// <summary>How one sample is written: a General MIDI instrument, or a drum key.</summary>
public sealed record SampleInstrument
{
    public required int Index { get; init; }
    public required string Hash { get; init; }
    public required string Name { get; init; }
    /// <summary>General MIDI program (tonal samples).</summary>
    public int Program { get; init; }
    public bool IsDrum { get; init; }
    /// <summary>General MIDI drum key (drum samples).</summary>
    public int DrumKey { get; init; }
    /// <summary>
    /// For a tuned drum played at several pitches (congas, toms): the drum key for each key the
    /// song plays it at, so its high and low hits land on high and low drums.
    /// </summary>
    public IReadOnlyDictionary<int, int>? DrumKeysByPitch { get; init; }

    /// <summary>The drum key a note at <paramref name="key"/> is written on.</summary>
    public int DrumKeyFor(int key)
    {
        if (DrumKeysByPitch is not { Count: > 0 } map) return DrumKey;
        if (map.TryGetValue(key, out int k)) return k;
        return map.MinBy(e => Math.Abs(e.Key - key)).Value;
    }
    /// <summary>Semitones added to every note (a library fix for an octave error).</summary>
    public double Transpose { get; init; }
    /// <summary>True when a library entry decided this, false when it's the built-in guess.</summary>
    public bool FromLibrary { get; init; }
    /// <summary>Why the guess came out this way, in a few words.</summary>
    public string Reason { get; init; } = "";
    /// <summary>What the guess would be without the library (for showing beside a person's pick).</summary>
    public string Guessed { get; init; } = "";

    public string Describe() => IsDrum ? $"drum {DrumKey} {GeneralMidi.DrumName(DrumKey)}" : $"program {Program} {GeneralMidi.ProgramName(Program)}";
}

/// <summary>
/// Suggests an instrument for each sample from what it sounds like (<see cref="SampleFeatures"/>),
/// unless a library entry says what it is. The guesses are broad strokes: families
/// (organ, strings, bass, flute, brass, plucked) rather than exact instruments. The library is
/// where a person makes them right.
/// </summary>
public static class InstrumentGuesser
{
    public static Dictionary<int, SampleInstrument> Assign(SampleBank bank, IReadOnlyDictionary<int, SampleFeatures> features, InstrumentLibrary? library)
    {
        var result = new Dictionary<int, SampleInstrument>();
        var usedDrumKeys = new HashSet<int>();
        // Library entries first, so guessed drums don't take keys the library gave out.
        foreach (var s in bank.All.OrderBy(s => s.Index))
        {
            var e = library?.Find(s.Hash);
            if (e == null) continue;
            var guess = Guess(s, features[s.Index], usedDrumKeys, reserve: false);
            bool drum = e.DrumKey != null || (guess.IsDrum && e.Tonal != true);
            var inst = guess with
            {
                Name = e.Name ?? guess.Name,
                Program = e.Program ?? guess.Program,
                IsDrum = drum,
                DrumKey = e.DrumKey ?? guess.DrumKey,
                // A drum key from the library is the one to use, whatever the pitch.
                DrumKeysByPitch = e.DrumKey != null || !drum ? null : guess.DrumKeysByPitch,
                Transpose = e.Transpose ?? 0,
                FromLibrary = true,
                Reason = "library",
                Guessed = guess.IsDrum ? guess.Describe() : guess.Name,
            };
            if (inst.IsDrum) usedDrumKeys.UnionWith((inst.DrumKeysByPitch?.Values ?? Enumerable.Empty<int>()).Append(inst.DrumKey));
            result[s.Index] = inst;
        }
        foreach (var s in bank.All.OrderBy(s => s.Index))
        {
            if (result.ContainsKey(s.Index)) continue;
            result[s.Index] = Guess(s, features[s.Index], usedDrumKeys, reserve: true);
        }
        OrganPedals(result, features);
        return result;
    }

    private static SampleInstrument Guess(BrrSample s, SampleFeatures f, HashSet<int> usedDrumKeys, bool reserve)
    {
        SampleInstrument Tonal(int program, string why) => new()
        {
            Index = s.Index, Hash = s.Hash, Name = GeneralMidi.ProgramName(program), Program = program, Reason = why, Guessed = GeneralMidi.ProgramName(program),
        };

        if (!f.Pitched || f.Thump)
        {
            int key = DrumKey(f, usedDrumKeys);
            if (reserve) usedDrumKeys.Add(key);
            return new SampleInstrument
            {
                Index = s.Index, Hash = s.Hash, Name = GeneralMidi.DrumName(key), IsDrum = true, DrumKey = key, Program = 0,
                Reason = (f.Thump ? ThumpReason(f) : "no steady pitch") + $"; {f.CrossingsPerSecond:F0} crossings/s, {(s.Loops ? "looped" : $"{f.ShotSeconds:F2} s one-shot")}",
            };
        }

        if (f.TunedDrum)
        {
            var (key, byPitch) = TunedDrumKeys(f, usedDrumKeys);
            if (reserve) usedDrumKeys.UnionWith(byPitch.Values.Append(key));
            return new SampleInstrument
            {
                Index = s.Index, Hash = s.Hash, Name = GeneralMidi.DrumName(key), IsDrum = true, DrumKey = key, Program = 0,
                DrumKeysByPitch = byPitch,
                Reason = $"pitch drops {-f.PitchGlide!.Value:F1} semitones as it dies away: a tuned drum"
                    + (byPitch.Values.Distinct().Count() > 1 ? $", {f.Keys.Count} pitches over {byPitch.Values.Distinct().Count()} drums" : ""),
            };
        }

        int median = f.MedianKey ?? 60;
        bool slowAttack = f.AttackSeconds >= 0.06;
        // Held: still at least 60 % of its peak 0.3 s in. Decaying: under 35 % (or gone).
        bool held = f.HeldLevel is double h1 && h1 >= 0.6;
        bool decays = !s.Loops || (f.HeldLevel is double h2 && h2 < 0.35);
        bool pure = f.Fundamental >= 0.8;
        bool hollow = f.OddEvenRatio >= 4 && f.Brightness >= 1.8;
        bool bright = f.Brightness >= 3.5;
        // A synthetic wave: a loop of a cycle or two that starts at once. Organ pipes, squares and
        // saws are stored that way; recorded instruments keep their attack before the loop (a
        // pluck, a bow stroke) or loop a long stretch so the tone keeps moving (ensembles).
        bool singleCycle = s.Loops && f.LoopPeriods is > 0 and <= 4.5 && f.PreLoopPeriods <= 2.5;
        bool longLoop = f.LoopPeriods >= 20;
        // Organ: a synthetic wave that holds dead steady (no vibrato) from the first moment.
        bool organ = singleCycle && f.HeldLevel >= 0.9 && f.AttackSeconds < 0.03 && f.Vibrato < 0.2 && !bright;

        if (median < 48)
        {
            if (decays) return Tonal(33, "low, plucked");
            // A bass holds one wave or a few; a long loop that keeps moving, or a bowed swell, is a
            // section of low strings (Super Metroid's "Brinstar Overgrowth"), however deep it plays.
            if (longLoop || slowAttack) return Tonal(48, longLoop ? "low, long moving loop: low strings" : "low, slow attack: low strings");
            // Pure: the flue pipe of an organ pedal. With harmonics, the same kind of wave is a synth bass.
            if (organ && pure) return Tonal(19, "low, steady pure single-cycle tone: organ pedal");
            if (hollow || bright || singleCycle) return Tonal(38, singleCycle ? "low, synthetic wave" : "low, sustained, buzzy");
            if (f.PreLoopPeriods > 2.5) return Tonal(33, "low, plucked attack then held");
            return Tonal(32, "low, sustained");
        }
        if (decays)
        {
            if (pure) return Tonal(median >= 72 ? 9 : 11, "plucked/struck, nearly pure tone");
            if (f.NoteSeconds < 0.25 && median >= 60 && !s.Loops) return Tonal(45, "short plucked notes");
            return Tonal(bright ? 6 : 0, bright ? "plucked, bright" : "plucked/struck");
        }
        if (slowAttack)
        {
            if (pure) return Tonal(89, "slow attack, soft tone");
            return Tonal(48, "slow attack, sustained");
        }
        if (organ && pure) return Tonal(19, "sustained, pure, steady single-cycle wave: organ-like");
        // A flute reaches no lower than middle C. Short, round notes below it are a bass line low
        // down (the "Snowy Mountain" of tsp-63), and plucked strings between.
        if (pure && median < 60 && f.NoteSeconds < 0.25)
            return median < 53 ? Tonal(33, "short pure notes low down: bass line") : Tonal(45, "short pure notes under middle C: pizzicato");
        if (pure) return Tonal(73, "sustained, nearly pure tone");
        if (hollow) return Tonal(median >= 72 ? 80 : 71, "sustained, hollow (odd harmonics)");
        // An organ doesn't sing with vibrato; a synthesizer lead does (Super Street Fighter II's "Balrog").
        if (singleCycle && held && f.Vibrato >= 0.5) return Tonal(81, "sustained single-cycle wave with vibrato: synth lead");
        if (singleCycle && held) return Tonal(16, "sustained single-cycle wave with harmonics: drawbar organ");
        if (bright) return Tonal(median >= 66 ? 56 : 61, "sustained, bright");
        // Read at the tuned key, a bright tone a few cents off smears its upper harmonics and can
        // fall just short of bright (Chrono Trigger's trumpet in "Courage and Pride", taken for
        // strings). Where the loop's true period is barely different (it holds about as much of
        // the energy) and the tone there is clearly bright, it's brass.
        if (f.PeriodGain <= TruePeriodGain && f.TrueBrightness >= TrueBright)
            return Tonal(median >= 66 ? 56 : 61, "sustained, bright at its true period");
        if (longLoop) return Tonal(48, "sustained, long moving loop: ensemble");
        if (held) return Tonal(48, "sustained, recorded attack");
        return Tonal(48, "sustained");
    }

    /// <summary>The true period holds at most this much more energy than the tuned key's: the same reading, sharpened.</summary>
    private const double TruePeriodGain = 1.1;
    /// <summary>Brightness at the true period that counts as bright with a margin (the plain line is 3.5).</summary>
    private const double TrueBright = 3.6;

    /// <summary>
    /// In a song led by organ (most tonal key-ons on organ samples), a low sample that holds
    /// steady without dying away is the organ's pedal, not a bass guitar.
    /// </summary>
    private static void OrganPedals(Dictionary<int, SampleInstrument> result, IReadOnlyDictionary<int, SampleFeatures> features)
    {
        int tonal = 0, organ = 0;
        foreach (var (i, inst) in result)
        {
            if (inst.IsDrum) continue;
            int uses = features[i].Uses;
            tonal += uses;
            if (inst.Program is >= 16 and <= 20) organ += uses;
        }
        if (tonal == 0 || organ * 2 < tonal) return;
        foreach (var (i, inst) in result.ToList())
        {
            var f = features[i];
            if (inst.FromLibrary || inst.IsDrum || inst.Program is not (32 or 33 or 38) || f.MedianKey is not < 48) continue;
            if (f.HeldLevel is not >= 0.9 || f.Vibrato >= 0.2 || !f.Loops) continue;
            result[i] = inst with { Program = 19, Name = GeneralMidi.ProgramName(19), Reason = "low, held steady in an organ-led song: organ pedal" };
        }
    }

    /// <summary>Toms, low to high: where a tuned drum's hits go, spread by the pitch they're played at.</summary>
    private static readonly int[] Toms = { 41, 43, 45, 47, 48, 50 };

    /// <summary>
    /// Drum keys for a tuned drum: its played pitches spread over the toms, low to high, about
    /// a tom for every two semitones (closer pitches share a drum), the whole set placed where
    /// its register puts it (under C3 the floor toms, over C5 the high tom). Its main key is the
    /// one for its usual pitch.
    /// </summary>
    private static (int Key, Dictionary<int, int> ByPitch) TunedDrumKeys(SampleFeatures f, HashSet<int> used)
    {
        var keys = f.Keys.Count > 0 ? f.Keys : new[] { f.MedianKey ?? 48 };
        // Toms other samples haven't taken; all of them if every one has.
        var free = Toms.Where(t => !used.Contains(t)).ToArray();
        if (free.Length == 0) free = Toms;
        int n = free.Length, lo = keys[0], hi = keys[^1];
        int median = f.MedianKey ?? keys[keys.Count / 2];
        double step = Math.Max(2.0, (hi - lo) / Math.Max(1.0, n - 1));
        int Step(int k) => Math.Min(n - 1, (int)Math.Round((k - lo) / step, MidpointRounding.AwayFromZero));
        int Register(int k) => Math.Clamp((k - 36) * n / 36, 0, n - 1);
        int first = Math.Clamp(Register(median) - Step(median), 0, n - 1 - Step(hi));
        var map = keys.ToDictionary(k => k, k => free[first + Step(k)]);
        return (free[first + Step(Math.Clamp(median, lo, hi))], map);
    }

    private static string ThumpReason(SampleFeatures f) =>
        f.MedianKey < SampleFeatures.SubsonicKey ? $"played at key {f.MedianKey}, under hearing: a thump"
        : f.PreLoopPeriods < SampleFeatures.ThumpPeriods ? $"only {f.PreLoopPeriods:F1} periods long, low: a thump"
        : $"struck at {string.Join(" and ", f.Keys)} only, under a bass's low E: a thump";

    /// <summary>A General MIDI drum key for an unpitched sample, kept distinct from keys already used.</summary>
    private static int DrumKey(SampleFeatures f, HashSet<int> used)
    {
        double z = f.CrossingsPerSecond;
        int[] choices;
        if (!f.Loops && f.ShotSeconds > 0 && z < 1500) choices = new[] { 36, 35, 45, 41, 47 };        // low thud: kick, then toms
        else if (z < 5000) choices = f.ShotSeconds > 0.6 ? new[] { 49, 57, 52 } : new[] { 38, 40, 39, 37 }; // mid noise: snare (long = crash)
        else if (f.Loops || f.ShotSeconds > 0.4) choices = new[] { 49, 51, 57, 55, 46 };                  // bright and long: cymbals, open hat
        else choices = new[] { 42, 44, 46, 54, 70 };                                                   // bright and short: hats, shakers
        foreach (int k in choices) if (!used.Contains(k)) return k;
        for (int k = 60; k < 82; k++) if (!used.Contains(k)) return k; // percussion keys
        return choices[0];
    }
}
