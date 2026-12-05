using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Core.Conversion;

/// <summary>Settings for turning a voice log into notes.</summary>
public sealed class ExtractionOptions
{
    /// <summary>A pitch change this big (semitones) between two ticks, without a key-on, starts a new note (a slur).</summary>
    public double JumpThreshold { get; init; } = 0.5;
    /// <summary>A note ends once the voice falls below this share of the song's loudest voice.</summary>
    public double SilenceLevel { get; init; } = 0.004;
    /// <summary>Notes shorter than this (seconds) that step the same way in a row are one sliding note.</summary>
    public double SweepNoteMax { get; init; } = 0.040;
    public int SweepMinRun { get; init; } = 3;
    /// <summary>
    /// Nudge each sample's detected pitch so the notes it plays land on whole keys. SNES samples
    /// are rarely tuned exactly, and drivers correct for it with a fine-tune table; without this
    /// a sample that sits 40 cents flat could have every note rounded to the key below.
    /// </summary>
    public bool SnapTuning { get; init; } = true;
    /// <summary>
    /// Take a sample's pitch from the part its notes actually play. A sample whose pitch drifts
    /// (Traverse's "A Snowy Mountain": a bass that starts near C4 and settles on A3 only in its
    /// loop) is heard at the pitch of its start when the notes are too short to reach the loop.
    /// </summary>
    public bool PlayedPitch { get; init; } = true;
    /// <summary>A pitch change this soon after a key-on (ticks of 1 ms) is the driver finishing the key-on, not a new note.</summary>
    public int SettleTicks { get; init; } = 8;
    /// <summary>
    /// A pitch change this soon before a key-on (ticks of 1 ms) is the driver setting up that
    /// key-on's note, not a new note of its own.
    /// </summary>
    public int SetUpTicks { get; init; } = 24;
    /// <summary>
    /// How long (ticks of 1 ms) a keyed-on voice may stay below <see cref="SilenceLevel"/> while its
    /// envelope rises before the key-on counts as silent. Slow ADSR/GAIN attacks (pads, drones)
    /// take hundreds of ms to become audible.
    /// </summary>
    public int MaxRiseTicks { get; init; } = 3000;
}

/// <summary>The key a sample sounds at, after any tuning correction.</summary>
/// <param name="BaseKey">Fractional MIDI key at pitch $1000, or null when the sample has no clear pitch.</param>
/// <param name="Correction">Semitones added to the detected pitch by tuning snap.</param>
public sealed record SampleTuning(int Index, double? BaseKey, double Correction);

/// <summary>Notes found in one voice, with which sample each note played.</summary>
public sealed record VoiceNotes(int Voice, List<ExtractedNote> Notes, List<int> NoteSamples, bool Noise);

/// <summary>
/// Turns what the DSP voices did into notes. Unlike the NES, the SNES tells us exactly when a
/// note starts: a key-on restarts the voice's sample. So:
///   - a note starts at each key-on;
///   - it ends at the voice's next key-on, at a key-off, or when its envelope dies away;
///   - a jump in pitch of at least <see cref="ExtractionOptions.JumpThreshold"/> without a
///     key-on starts a new note (drivers slur notes that way); smaller movement stays inside
///     the note as pitch bend (vibrato, slides);
///   - a run of very short notes stepping one way is merged into one note that bends (a sweep).
/// The pitch of a note is the voice's pitch register measured against the pitch its sample
/// sounds at (found by <see cref="PitchDetector"/>).
/// </summary>
public sealed class SpcNoteExtractor
{
    private readonly ExtractionOptions _o;
    public SpcNoteExtractor(ExtractionOptions? options = null) => _o = options ?? new ExtractionOptions();

    /// <summary>Semitones above the sample's own pitch for a pitch register value.</summary>
    public static double Semitones(int pitchRegister) => pitchRegister <= 0 ? -96 : 12 * Math.Log2(pitchRegister / 4096.0);

    /// <summary>Tuning for every sample used: its detected key, nudged so its notes sit on whole keys.</summary>
    public Dictionary<int, SampleTuning> Tune(VoiceLog log)
    {
        var tunings = new Dictionary<int, SampleTuning>();
        // Each sample's own pitch first: from its loop, or from the part its notes play when that
        // sounds different and fits the rest of the band better.
        var keys = log.Samples.All.ToDictionary(s => s.Index, s => s.BaseKey);
        if (_o.PlayedPitch)
        {
            var reference = log.Samples.All.Where(s => s.BaseKey != null && s.Clarity >= 0.7).ToDictionary(s => s.Index, s => s.BaseKey!.Value);
            foreach (var s in log.Samples.All)
            {
                if (s.BaseKey is not double loopKey) continue;
                if (PlayedKey(log, s, loopKey) is double played && FitsBetter(log, s.Index, played, loopKey, reference))
                    keys[s.Index] = played;
                // A pitch YIN wasn't sure of (an inharmonic hit) may be its loudest partial instead.
                else if (s.Clarity is >= 0.7 and < UnsureClarity && PitchDetector.StrongestPartialKey(s, loopKey) is double partial
                    && Math.Abs(partial - loopKey) >= 0.5 && PartialFits(log, s.Index, partial, loopKey, reference))
                    keys[s.Index] = partial;
            }
        }
        foreach (var s in log.Samples.All)
        {
            if (keys[s.Index] is not double key) { tunings[s.Index] = new SampleTuning(s.Index, null, 0); continue; }
            double correction = 0;
            if (_o.SnapTuning)
            {
                // The circular mean of where the played notes fall between two keys.
                double sx = 0, sy = 0;
                for (int v = 0; v < 8; v++)
                    foreach (var k in log.KeyOns[v])
                    {
                        if (k.Sample != s.Index) continue;
                        double p = key + Semitones(k.Pitch);
                        double frac = p - Math.Round(p);
                        sx += Math.Cos(2 * Math.PI * frac); sy += Math.Sin(2 * Math.PI * frac);
                    }
                if (sx != 0 || sy != 0) correction = -Math.Atan2(sy, sx) / (2 * Math.PI);
            }
            tunings[s.Index] = new SampleTuning(s.Index, key + correction, correction);
        }
        return tunings;
    }

    /// <summary>
    /// Whether a sample's notes, read with <paramref name="candidate"/> as its pitch, match what the
    /// other voices are sounding at the time more often than with <paramref name="current"/>.
    /// A misread pitch puts a part a semitone off the band: in tsp-63, none of the bass's notes
    /// read from its loop sound anywhere else at the time; read from its start, a third of them do.
    /// </summary>
    public static bool FitsBetter(VoiceLog log, int sample, double candidate, double current, IReadOnlyDictionary<int, double> reference)
    {
        var (counts, _) = HarmonyMatches(log, sample, new[] { candidate, current }, reference);
        return counts[0] >= 3 && counts[0] > counts[1] * 1.5;
    }

    /// <summary>
    /// Whether a sample's loudest partial (<paramref name="partial"/>), heard as its pitch instead
    /// of YIN's <paramref name="current"/>, is the reading that fits the band: of every whole
    /// semitone YIN's pitch could be off by, the partial's must put the most of the sample's notes
    /// on a pitch class another voice sounds, and at least <see cref="PartialShare"/> of them.
    /// Two independent signs agreeing, the spectrum and the harmony: an inharmonic hit has many
    /// partials, and some semitone shift always fits a little better by chance.
    /// </summary>
    public static bool PartialFits(VoiceLog log, int sample, double partial, double current, IReadOnlyDictionary<int, double> reference)
    {
        var keys = new List<double> { partial, current };
        // Every other pitch class, keeping the fraction the partial has (rounding goes the same way).
        for (int d = 1; d < 12; d++) keys.Add(partial + d);
        var (counts, heard) = HarmonyMatches(log, sample, keys, reference);
        return counts[0] >= 3 && counts[0] >= PartialShare * heard && counts[0] > counts[1] * PartialMargin
            && counts.Skip(2).All(c => counts[0] > c);
    }

    /// <summary>
    /// For each of <paramref name="keys"/> read as the sample's pitch, how many of its notes land on
    /// a pitch class another voice is sounding at the time; and how many notes had one to land on.
    /// </summary>
    private static (int[] Counts, int Heard) HarmonyMatches(VoiceLog log, int sample, IReadOnlyList<double> keys, IReadOnlyDictionary<int, double> reference)
    {
        // Every key-on with the note it plays and how long it lasts (to the voice's next key-on or key-off).
        var notes = new List<(int voice, int start, int end, int sample, double semis)>();
        for (int v = 0; v < 8; v++)
        {
            var ons = log.KeyOns[v];
            var offs = log.KeyOffs[v];
            int o = 0;
            for (int i = 0; i < ons.Count; i++)
            {
                int end = i + 1 < ons.Count ? ons[i + 1].Tick : int.MaxValue;
                while (o < offs.Count && offs[o] <= ons[i].Tick) o++;
                if (o < offs.Count && offs[o] < end) end = offs[o];
                notes.Add((v, ons[i].Tick, end, ons[i].Sample, Semitones(ons[i].Pitch)));
            }
        }
        var counts = new int[keys.Count];
        int heard = 0;
        foreach (var n in notes.Where(n => n.sample == sample))
        {
            var around = new HashSet<int>();
            foreach (var m in notes)
                if (m.voice != n.voice && m.sample != sample && m.start <= n.start + 10 && m.end > n.start + 20
                    && reference.TryGetValue(m.sample, out double k))
                    around.Add(Mod12((int)Math.Round(k + m.semis)));
            if (around.Count == 0) continue;
            heard++;
            for (int i = 0; i < keys.Count; i++)
                if (around.Contains(Mod12((int)Math.Round(keys[i] + n.semis)))) counts[i]++;
        }
        return (counts, heard);
    }

    private static int Mod12(int k) => ((k % 12) + 12) % 12;

    /// <summary>Below this YIN clarity a sample's pitch is checked against its loudest partial.</summary>
    public const double UnsureClarity = 0.9;

    /// <summary>
    /// Share of a sample's notes its loudest partial must put in harmony with the band to replace
    /// YIN's pitch (Dancing Mad's piano: over four in ten, where YIN's reading fits a third).
    /// </summary>
    public const double PartialShare = 0.4;

    /// <summary>
    /// How much better than YIN's pitch the partial must fit. Readings a fourth, fifth or third
    /// apart both fit a bass or a chord tone (Dancing Mad's piano fits 285 notes at A#3, 247 at
    /// C#4); a closer race than this keeps YIN's (Chrono Trigger's 119 bass: 233 to 214).
    /// </summary>
    public const double PartialMargin = 1.1;

    /// <summary>Played pitch that differs from the loop's by at least this much (semitones) replaces it.</summary>
    public const double PlayedPitchMin = 0.3;

    /// <summary>
    /// The sample's pitch over the part of it the song's notes usually play, when they stop short
    /// of where the steady pitch was measured (the loop, or past the attack of a one-shot) and
    /// it sounds clearly different there. Null to keep the measured pitch.
    /// </summary>
    public static double? PlayedKey(VoiceLog log, BrrSample s, double key)
    {
        // How far into the sample each note gets: its length at the rate the DSP reads it.
        var reach = new List<double>();
        for (int v = 0; v < 8; v++)
        {
            var ons = log.KeyOns[v];
            var offs = log.KeyOffs[v];
            int o = 0;
            for (int i = 0; i < ons.Count; i++)
            {
                if (ons[i].Sample != s.Index || ons[i].Pitch <= 0) continue;
                int end = i + 1 < ons.Count ? ons[i + 1].Tick : ons[i].Tick + 2000;
                while (o < offs.Count && offs[o] <= ons[i].Tick) o++;
                if (o < offs.Count && offs[o] < end) end = offs[o];
                double seconds = Math.Min(2.0, (end - ons[i].Tick) * VoiceLog.TickSeconds);
                reach.Add(seconds * 32000 * ons[i].Pitch / 4096.0);
            }
        }
        if (reach.Count == 0) return null;
        reach.Sort();
        double usual = reach[reach.Count / 2];
        // Where the steady pitch was measured from (see PitchDetector): the loop, or the body of a one-shot.
        int measuredFrom = s.Loops ? s.LoopStart : Math.Min(s.Pcm.Length / 10, 512);
        if (usual >= measuredFrom * 0.9) return null;
        // The ear hears the body of the note, not the first instant.
        int from = (int)(usual * 0.2), to = (int)usual;
        if (PitchDetector.DetectStretch(s, from, to, key) is not double played) return null;
        return Math.Abs(played - key) >= PlayedPitchMin ? played : null;
    }

    public List<VoiceNotes> Extract(VoiceLog log, IReadOnlyDictionary<int, SampleTuning> tunings)
    {
        // Loudness is measured against the song's loudest voice, so a quiet mix still uses the whole velocity range.
        double max = 1e-9;
        for (int v = 0; v < 8; v++)
            foreach (var st in log.States[v]) max = Math.Max(max, st.Level);

        var result = new List<VoiceNotes>();
        for (int v = 0; v < 8; v++) result.Add(ExtractVoice(log, v, tunings, max));
        return result;
    }

    private VoiceNotes ExtractVoice(VoiceLog log, int v, IReadOnlyDictionary<int, SampleTuning> tunings, double max)
    {
        var notes = new List<ExtractedNote>();
        var samples = new List<int>();
        var states = log.States[v];
        // Two key-ons can land in one tick (a driver re-keying a voice at once); the later one sounds.
        var keyOnAt = new Dictionary<int, KeyOn>();
        foreach (var k in log.KeyOns[v]) keyOnAt[k.Tick] = k;
        var keyOffAt = new HashSet<int>(log.KeyOffs[v]);
        const double dt = VoiceLog.TickSeconds;
        int noiseTicks = 0, soundingTicks = 0;

        ExtractedNote? cur = null;
        int curSample = -1, startTick = 0, lastVol = -1;
        double lastPitch = 0;
        bool heard = false;

        void Close(int tick)
        {
            if (cur == null) return;
            if (!heard) { cur = null; return; } // keyed on but never rose above silence: no note
            cur.End = tick * dt;
            if (cur.End > cur.Start && cur.Points.Count > 0)
            {
                cur.Key = WeightedKey(cur);
                notes.Add(cur);
                samples.Add(curSample);
            }
            cur = null;
        }

        double PitchOf(VoiceState s)
        {
            double? baseKey = tunings.TryGetValue(s.Sample, out var t) ? t.BaseKey : null;
            // A sample with no clear pitch (a drum) is written around middle C, so its rhythm still shows.
            return (baseKey ?? 60) + Semitones(s.Pitch);
        }

        int Volume(VoiceState s) => Math.Clamp((int)Math.Round(15 * s.Level / max), 1, 15);

        var keyOnTicks = log.KeyOns[v].Select(k => k.Tick).ToArray();
        bool KeyOnSoon(int t)
        {
            int i = Array.BinarySearch(keyOnTicks, t + 1);
            if (i < 0) i = ~i;
            return i < keyOnTicks.Length && keyOnTicks[i] <= t + _o.SetUpTicks;
        }

        for (int t = 0; t < log.Ticks; t++)
        {
            var s = states[t];
            if (keyOnAt.ContainsKey(t))
            {
                Close(t);
                cur = new ExtractedNote { Start = t * dt };
                curSample = keyOnAt[t].Sample;
                startTick = t; lastVol = -1; heard = false;
                lastPitch = PitchOf(s);
            }
            if (cur == null) continue;

            if (keyOffAt.Contains(t)) { Close(t); continue; }
            // Give the attack time to rise from zero before deciding the voice is silent: a couple of
            // ticks normally, longer for a slow attack that hasn't been heard yet.
            bool silent = s.Level / max < _o.SilenceLevel;
            if (!silent) heard = true;
            if (silent && t - startTick > 2 && (heard || t - startTick > _o.MaxRiseTicks)) { Close(t); continue; }

            if (s.Noise) noiseTicks++;
            soundingTicks++;

            double pitch = PitchOf(s);
            if (cur.Points.Count > 0 && Math.Abs(pitch - lastPitch) >= _o.JumpThreshold && !s.Noise && t - startTick <= _o.SettleTicks)
            {
                // Drivers often key on first and set the pitch a moment later: the note starts at the key-on, at the new pitch.
                cur.Points.Clear();
                cur.PeakVolume = 0;
            }
            else if (cur.Points.Count > 0 && Math.Abs(pitch - lastPitch) >= _o.JumpThreshold && !s.Noise && KeyOnSoon(t))
            {
                // Drivers also set the next note's pitch just before keying it on: the old note ends at that key-on.
                // Super Street Fighter II does it 10-15 ms ahead, which wrote a 3 ms note before nearly
                // every note of the lead. (A new sample number alone doesn't mean that: Secret of
                // Evermore plays legato lines by changing sample and pitch with no key-on.)
                continue;
            }
            else if (cur.Points.Count > 0 && Math.Abs(pitch - lastPitch) >= _o.JumpThreshold && !s.Noise)
            {
                // A slur: same key-on, new note.
                Close(t);
                cur = new ExtractedNote { Start = t * dt };
                startTick = t; lastVol = -1;
            }
            int vol = Volume(s);
            if (cur.Points.Count == 0 || pitch != lastPitch || vol != lastVol)
                cur.Points.Add(new NotePoint(t * dt, pitch, vol));
            cur.PeakVolume = Math.Max(cur.PeakVolume, vol);
            lastPitch = pitch; lastVol = vol;
        }
        Close(log.Ticks);

        var merged = MergeSweeps(notes, samples);
        return new VoiceNotes(v, merged.Notes, merged.Samples, soundingTicks > 0 && noiseTicks * 2 > soundingTicks);
    }

    /// <summary>The key heard most of the note's length (points mark changes, so each lasts until the next).</summary>
    private static int WeightedKey(ExtractedNote n)
    {
        var weight = new Dictionary<int, double>();
        for (int i = 0; i < n.Points.Count; i++)
        {
            double until = i + 1 < n.Points.Count ? n.Points[i + 1].Seconds : n.End;
            int k = (int)Math.Round(n.Points[i].Pitch);
            weight[k] = weight.GetValueOrDefault(k) + Math.Max(until - n.Points[i].Seconds, 1e-6);
        }
        return Math.Clamp(weight.MaxBy(kv => kv.Value).Key, 0, 127);
    }

    private (List<ExtractedNote> Notes, List<int> Samples) MergeSweeps(List<ExtractedNote> notes, List<int> samples)
    {
        var outNotes = new List<ExtractedNote>();
        var outSamples = new List<int>();
        int i = 0;
        while (i < notes.Count)
        {
            int j = i, dir = 0;
            while (j + 1 < notes.Count)
            {
                var a = notes[j]; var b = notes[j + 1];
                if (a.End - a.Start > _o.SweepNoteMax || Math.Abs(b.Start - a.End) > 1e-9 || samples[j] != samples[j + 1]) break;
                int d = Math.Sign(b.Key - a.Key);
                if (d == 0 || (dir != 0 && d != dir)) break;
                dir = d;
                j++;
            }
            if (j - i + 1 >= _o.SweepMinRun)
            {
                var m = new ExtractedNote { Start = notes[i].Start, End = notes[j].End };
                for (int k = i; k <= j; k++)
                {
                    m.Points.AddRange(notes[k].Points);
                    m.PeakVolume = Math.Max(m.PeakVolume, notes[k].PeakVolume);
                }
                m.Key = WeightedKey(m);
                outNotes.Add(m); outSamples.Add(samples[i]);
                i = j + 1;
            }
            else
            {
                outNotes.Add(notes[i]); outSamples.Add(samples[i]);
                i++;
            }
        }
        return (outNotes, outSamples);
    }
}
