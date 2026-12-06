using KitSpc2Midi.Core.Conversion;

namespace KitSpc2Midi.Core.Notation;

/// <summary>How a note's pitch moves, written as a jazz-style articulation.</summary>
public enum PitchShape
{
    None,
    /// <summary>Slides up into the note.</summary>
    Scoop,
    /// <summary>Drops down into the note.</summary>
    Plop,
    /// <summary>Falls away at the end (a downward sweep).</summary>
    Falloff,
    /// <summary>Rises at the end (an upward sweep).</summary>
    Doit,
}

/// <summary>A note (or chord) on the grid.</summary>
public sealed class QNote
{
    public required int Start { get; set; }
    public required int Length { get; set; }
    /// <summary>MIDI keys; more than one makes a chord.</summary>
    public required List<int> Keys { get; init; }
    public int Volume { get; set; }
    /// <summary>The volume the chip played, before the parts were balanced.</summary>
    public int RawVolume { get; set; }
    public PitchShape Shape { get; init; }
    /// <summary>The upper note of a trill on this note, if it is one.</summary>
    public int? TrillUpper { get; init; }
    /// <summary>Grace notes played just before this one.</summary>
    public List<int> Grace { get; } = new();
    public int End => Start + Length;
    /// <summary>
    /// Keys held over the end-repeat bar line into the next pass: tied there, into the same key
    /// at the start of the loop (see <see cref="RepeatMarks"/>).
    /// </summary>
    public HashSet<int> TieOut { get; } = new();
    /// <summary>Keys tied into from the end of the loop on the repeat: not struck again.</summary>
    public HashSet<int> TieIn { get; } = new();
    /// <summary>Keys held over the end-repeat bar line with nothing of theirs at the loop's start: left ringing.</summary>
    public HashSet<int> LetRing { get; } = new();

    /// <summary>A copy of this note's repeat ties, for the keys a copy of it keeps.</summary>
    public void CopyRepeatTies(QNote to)
    {
        to.TieOut.UnionWith(TieOut.Intersect(to.Keys));
        to.TieIn.UnionWith(TieIn.Intersect(to.Keys));
        to.LetRing.UnionWith(LetRing.Intersect(to.Keys));
    }
}

public sealed class QPart
{
    public required string Name { get; set; }
    /// <summary>The arranger's name for the part, when it was renamed (to "Melody").</summary>
    public string? SourceName { get; set; }
    /// <summary>The part carrying the tune (see <see cref="MelodyFinder"/>).</summary>
    public bool IsMelody { get; set; }
    /// <summary>The second line that sings, against the melody (see <see cref="MelodyFinder"/>).</summary>
    public bool IsCountermelody { get; set; }
    public bool IsDrums { get; init; }
    public int MidiChannel { get; init; }
    /// <summary>The sound chip voice that plays it (-1: none, or the same as its MIDI channel).</summary>
    public int Voice { get; init; } = -1;
    public int Program { get; set; }
    /// <summary>Staff layout; Auto picks from the range when the score is written.</summary>
    public StaffMode Staff { get; set; } = StaffMode.Auto;
    public List<QNote> Notes { get; } = new();
    /// <summary>Words written over the part at a unit, e.g. the instrument a melody passes to ("Brass").</summary>
    public SortedDictionary<int, string> Cues { get; } = new();
}

public sealed class QSong
{
    public required string Title { get; init; }
    public string Composer { get; init; } = "";
    public required BeatGrid Grid { get; init; }
    public List<QPart> Parts { get; } = new();
    /// <summary>Key signature in fifths (-7..7, negative = flats).</summary>
    public int KeyFifths { get; set; }
    public bool KeyIsMinor { get; set; }
    /// <summary>Repetition score per bar length in beats, when the meter was sensed.</summary>
    public IReadOnlyDictionary<int, double>? MeterScores { get; init; }
    /// <summary>Notes that didn't sit well on the grid, for the summary.</summary>
    public int OffGridNotes { get; set; }
    /// <summary>Where whole steps were taken out or put in to keep the beat (see <see cref="BeatRealign"/>).</summary>
    public IReadOnlyList<BeatRealign.Shift> Shifts { get; init; } = Array.Empty<BeatRealign.Shift>();
    /// <summary>The written unit for a time in seconds (the grid's unit, after any shifts).</summary>
    public int UnitAt(double seconds) => BeatRealign.Map(Shifts, Grid.Quantize(seconds));
    /// <summary>When a written unit plays, in seconds.</summary>
    public double SecondsAt(int unit) => Grid.SecondsAt(BeatRealign.Unmap(Shifts, unit));

    /// <summary>Unit where a forward repeat sign goes (always a bar line), when the loop fits whole bars.</summary>
    public int? RepeatStartUnit { get; set; }
    /// <summary>Unit where the backward repeat sign goes (a bar line); the score stops here.</summary>
    public int? RepeatEndUnit { get; set; }
    /// <summary>Where the written music stops, if it was cut (at the loop end or the song's end).</summary>
    public int? EndUnit { get; set; }
    /// <summary>Text at the end, e.g. "Loops back to bar 5", when the loop doesn't fit repeat signs.</summary>
    public string? EndText { get; set; }
    /// <summary>The song ends rather than loops: finish with a final bar line.</summary>
    public bool FinalBarline { get; set; }

    /// <summary>The unit where bar 1 starts (the bar holding the first note).</summary>
    public int FirstBarUnit => Grid.BarStartAtOrBefore(Parts.SelectMany(p => p.Notes).Select(n => n.Start).DefaultIfEmpty(0).Min());
    /// <summary>Bar number (from 1) that a unit falls in.</summary>
    public int BarNumber(int unit) => (Grid.BarStartAtOrBefore(unit) - FirstBarUnit) / Grid.UnitsPerBar + 1;
}

/// <summary>
/// Turns extracted notes into notation-ready notes: on a grid, monophonic per channel,
/// with performance detail (vibrato, envelopes) dropped and sweeps written as articulations.
/// </summary>
public static class Quantizer
{
    public sealed class Options
    {
        public double? UnitFrames { get; init; }
        public int? UnitsPerQuarter { get; init; }
        public int? BeatsPerBar { get; init; }
        /// <summary>Bottom number of a forced time signature (4 or 8). Only used with BeatsPerBar.</summary>
        public int BeatType { get; init; } = 4;
        public int? BarPhase { get; init; }
        public ArpeggioStyle Arpeggios { get; init; } = ArpeggioStyle.Chord;
        /// <summary>Write fast two-note warbles as one note with a trill mark, instead of every note.</summary>
        public bool Trills { get; init; } = true;
        /// <summary>Write triplets in beats whose notes fall on triplet positions.</summary>
        public bool Triplets { get; init; } = true;
        /// <summary>Write swung (long-short) pairs as even notes with a "Swing" marking.</summary>
        public bool Swing { get; init; } = true;
        /// <summary>Let the grid follow a driver that now and then holds a step a frame longer.</summary>
        public bool Slips { get; init; } = true;
        /// <summary>Take out (or put in) whole steps where the song drifts off the beat.</summary>
        public bool Realign { get; init; } = true;
        /// <summary>
        /// How loosely notes may be pulled onto beats and half beats (0 to
        /// <see cref="BeatGrid.MaxTolerance"/>; see <see cref="BeatGrid.Tolerance"/>). Null: decide per
        /// song, loose only where the notes sit loosely around a steady beat.
        /// </summary>
        public double? TimingTolerance { get; init; }
        /// <summary>With an automatic tolerance: the grid fit below which a song counts as loosely placed.</summary>
        public double LooseBelowFit { get; init; } = LooseFit;
    }

    /// <summary>The tolerance for songs whose notes sit loosely around the beat, and for the Readable level.</summary>
    public const double LooseTolerance = 0.4;
    /// <summary>Below this grid fit, a song with one steady tempo counts as loosely placed (Balanced).</summary>
    public const double LooseFit = 0.8;
    /// <summary>Readable loosens every song that doesn't sit squarely on its grid.</summary>
    public const double ReadableLooseFit = 0.9;

    /// <summary>
    /// The automatic tolerance: loose for a steady beat that the notes fit loosely. A song that
    /// fits its grid well is left exact: its off-grid notes are real, or slips the realign
    /// already takes out (Shin Megami Tensei's "Cathedral").
    /// </summary>
    public static double AutoTolerance(BeatGrid g, double looseBelowFit = LooseFit) =>
        g.Fit < looseBelowFit && !g.HasTempoChanges ? LooseTolerance : 0;

    /// <summary>How much better the pitched parts' own grid must fit to replace one the drums swayed.</summary>
    public const double TuneGridGain = 0.01;
    /// <summary>How much better half the step (with triplets) must fit to replace the detected step.</summary>
    public const double HalfStepGain = 0.05;
    /// <summary>How much worse swing may fit than triplets and still be chosen (it is easier to read).</summary>
    public const double SwingPreference = 0.01;

    public static QSong Quantize(SongNotes song, string title, string composer = "", Options? options = null)
    {
        options ??= new Options();
        // Trills first: a warble of tiny notes would otherwise pull the grid down to its speed.
        var trills = new Dictionary<ExtractedNote, int>();
        var tonal = song.Tonal.Select(ch => options.Trills ? ch with { Notes = CollapseTrills(ch.Notes, trills) } : ch).ToList();

        var onsets = CollectOnsets(tonal, song.Drums);
        // Triplets are per quarter-note beat, so a forced meter must be whole quarters.
        bool quarterMeter = options.BeatsPerBar == null || options.BeatsPerBar.Value * 4 % options.BeatType == 0;
        var detected = BeatGrid.Detect(onsets, song.FrameRate,
            options.UnitFrames, options.UnitsPerQuarter, null, options.BarPhase).SnapTempoChangesToBars();
        var (grid, plain) = Refine(detected);

        // The step scan takes the coarsest step that fits nearly as well as the best, so a few
        // heavy drum hits off the tune's grid can tip it to another reading (Final Fantasy IV's
        // song 11: its kick, on the triplets, turned 145 BPM in triplets into 72 straight). The
        // pitched parts' own step, worked out the same way, wins when it fits all the notes and
        // drums clearly better.
        if (options.UnitFrames == null && options.UnitsPerQuarter == null && song.Drums.Any(d => d.Hits.Count > 0))
        {
            var tonalOnsets = CollectOnsets(tonal, new List<DrumChannel>());
            if (tonalOnsets.Count > 0)
            {
                var fromTune = BeatGrid.Detect(tonalOnsets, song.FrameRate, null, null, null, options.BarPhase).SnapTempoChangesToBars();
                if (Math.Abs(fromTune.UnitSeconds / detected.UnitSeconds - 1) > 0.01)
                {
                    // Scored on every onset, as the grid was.
                    fromTune = fromTune.With(fit: BeatGrid.GridFit(onsets, fromTune));
                    var (g2, p2) = Refine(fromTune);
                    if (BeatGrid.GridFit(onsets, g2) >= BeatGrid.GridFit(onsets, grid) + TuneGridGain) (grid, plain, detected) = (g2, p2, fromTune);
                }
            }
        }

        // Slips, a half step, triplets and swing on top of a detected step. Returns the grid and
        // the straight grid under its triplets or swing.
        (BeatGrid Grid, BeatGrid Plain) Refine(BeatGrid detected)
        {
            var grid = detected;
            if (options.Slips) grid = grid.WithSlips(onsets);

            // A step that's really two (straight sixteenths plus triplets, swung notes or slips
            // between them) can look like one coarse step with notes off it, so half the step is
            // tried too; it has to fit clearly better.
            BeatGrid? half = null;
            if (options.UnitFrames == null && options.UnitsPerQuarter == null && !grid.HasTempoChanges && grid.Fit < 0.9
                && detected.UnitFrames / 2 >= 2.5)
            {
                half = BeatGrid.Detect(onsets, song.FrameRate, detected.UnitFrames / 2, null, null, options.BarPhase).WithAlternatives(grid.Alternatives);
                if (options.Slips)
                {
                    var slipped = half.WithSlips(onsets);
                    if (slipped.HasSlips && slipped.Fit >= grid.Fit + HalfStepGain) { grid = slipped; half = null; }
                    else half = slipped;
                }
            }
            var plain = grid;
            if ((options.Triplets && quarterMeter) || options.Swing)
            {
                BeatGrid Best(Func<BeatGrid, BeatGrid> refine, Func<BeatGrid, bool> took)
                {
                    var g = refine(grid);
                    if (half != null)
                    {
                        var h = refine(half);
                        if (took(h) && h.Fit >= g.Fit + HalfStepGain) g = h;
                    }
                    return g;
                }
                var triplets = options.Triplets && quarterMeter ? Best(g => g.WithTriplets(onsets), g => g.HasTriplets) : grid;
                var swing = options.Swing ? Best(g => g.WithSwing(onsets), g => g.HasSwing) : grid;
                // Swing reads more easily than a page of triplets, so it wins unless triplets fit clearly better.
                grid = swing.HasSwing && swing.Fit >= triplets.Fit - SwingPreference ? swing : triplets;
            }
            return (grid, plain);
        }

        List<QPart> Build(BeatGrid g, out int off)
        {
            off = 0;
            var list = new List<QPart>();
            foreach (var ch in tonal)
            {
                if (ch.Notes.Count == 0) continue; // e.g. Akumajou Densetsu never uses the triangle
                var part = new QPart { Name = ch.Name, MidiChannel = ch.MidiChannel, Voice = ch.Voice, Program = ch.Program };
                part.Notes.AddRange(QuantizeTonal(ch.Notes, g, options.Arpeggios, trills, ref off));
                list.Add(part);
            }
            foreach (var d in song.Drums)
            {
                if (d.Hits.Count == 0) continue;
                var part = new QPart { Name = d.Name, IsDrums = true, MidiChannel = 9 };
                part.Notes.AddRange(QuantizeDrums(d.Hits, g));
                list.Add(part);
            }
            return list;
        }
        static bool CanRealign(BeatGrid g) => g.StraightStep == 1 && !g.HasTriplets && !g.HasSwing && !g.HasSlips && !g.HasTempoChanges;

        double tolerance = options.TimingTolerance ?? AutoTolerance(grid, options.LooseBelowFit);
        if (tolerance > 0)
        {
            // The beats are where the most note weight lands, counted in quarters.
            int upq = grid.UnitsPerQuarter;
            var atPhase = new double[upq];
            foreach (var o in onsets) atPhase[((grid.QuantizeStrict(o.Seconds) % upq) + upq) % upq] += o.Weight;
            int beatPhase = Array.IndexOf(atPhase, atPhase.Max());
            grid = grid.WithTolerance(tolerance, beatPhase);
            plain = plain.WithTolerance(tolerance, beatPhase);
        }
        var parts = Build(grid, out int offGrid);
        var shifts = new List<BeatRealign.Shift>();
        if (options.Realign && CanRealign(grid))
            shifts = BeatRealign.Apply(parts, grid.UnitsPerQuarter);
        else if (options.Realign && grid != plain && CanRealign(plain) && grid.HasTriplets && !grid.HasSwing)
        {
            // A few "triplet" beats are often just where the song slips a step off the beat
            // (a held note a step too long). If the straight grid can be realigned there, use it.
            int beats = parts.SelectMany(p => p.Notes).Select(n => n.End).DefaultIfEmpty(0).Max() / Math.Max(1, grid.UnitsPerQuarter);
            if (grid.TripletBeats.Count <= Math.Max(2, beats / 25))
            {
                var straight = Build(plain, out int straightOff);
                var found = BeatRealign.Apply(straight, plain.UnitsPerQuarter);
                if (found.Count > 0) { grid = plain; parts = straight; offGrid = straightOff; shifts = found; }
            }
        }

        // Sense the meter from how the music repeats, then place bar lines for it.
        MeterFinder.Result? meter = null;
        int? barPhase = options.BarPhase * grid.StraightStep;   // given in grid steps
        // A voice the arranger split weighs as the voice it is (see CollectOnsets).
        var bassVoice = parts.Where(p => !p.IsDrums && p.Voice >= 0).GroupBy(p => p.Voice)
            .ToDictionary(g => g.Key, g => IsBassNotes(g.SelectMany(p => p.Notes)));
        bool Bass(QPart p) => !p.IsDrums && p.Voice >= 0 ? bassVoice[p.Voice] : IsBassPart(p);
        var weights = parts.SelectMany(p => p.Notes.Select(n =>
            (n.Start, Math.Min(n.Length, grid.UnitsPerQuarter * 2) * (0.5 + n.Volume / 15.0) * (Bass(p) ? 1.5 : 1)))).ToList();
        if (options.BeatsPerBar == null)
        {
            meter = MeterFinder.Find(parts, grid.UnitsPerQuarter);
            grid = grid.WithMeter(meter.BeatsPerBar, weights, barPhase);
        }
        else grid = grid.WithMeter(options.BeatsPerBar.Value, weights, barPhase, options.BeatType);

        var q = new QSong { Title = title, Composer = composer, Grid = grid, MeterScores = meter?.Scores, Shifts = shifts };
        q.Parts.AddRange(parts);
        q.OffGridNotes = offGrid;
        BalanceParts(q.Parts);

        (q.KeyFifths, q.KeyIsMinor) = KeyFinder.Find(q.Parts.Where(p => !p.IsDrums).SelectMany(p => p.Notes));
        return q;
    }

    /// <summary>The volume (0-15) a part's usual loud notes are written at: mf, about velocity 104.</summary>
    public const int PartLevel = 10;

    /// <summary>
    /// Bring every pitched part to the same level, keeping the dynamics inside it. The chip's
    /// volumes don't carry over to other instruments: a lead the driver plays quietly can be a
    /// loud, bright sample (Super Street Fighter II's "Balrog": the organ lead came out p under
    /// an f piano and was lost in MuseScore). The SNES MIDI keeps the chip's own levels.
    /// </summary>
    public static void BalanceParts(IEnumerable<QPart> parts)
    {
        foreach (var p in parts.Where(p => !p.IsDrums && p.Notes.Count > 0))
        {
            foreach (var n in p.Notes) n.RawVolume = n.Volume;
            // The part's usual loud note: the 90th percentile, so a few accents don't set it.
            var sorted = p.Notes.Select(n => n.Volume).OrderBy(v => v).ToList();
            int usual = sorted[(int)Math.Floor(0.9 * (sorted.Count - 1))];
            if (usual <= 0) continue;
            double gain = (double)PartLevel / usual;
            foreach (var n in p.Notes) n.Volume = Math.Clamp((int)Math.Round(n.Volume * gain), 1, 15);
        }
    }

    /// <summary>
    /// Finds trills: four or more back-to-back short notes alternating between two pitches a
    /// semitone or tone apart. Each becomes one note (the lower pitch) for its whole length;
    /// <paramref name="trills"/> records the upper pitch.
    /// </summary>
    public static List<ExtractedNote> CollapseTrills(List<ExtractedNote> notes, Dictionary<ExtractedNote, int> trills)
    {
        const double MaxNote = 0.1, MaxGap = 0.02;
        var result = new List<ExtractedNote>();
        int i = 0;
        while (i < notes.Count)
        {
            int j = i;
            while (j + 1 < notes.Count)
            {
                var a = notes[j]; var b = notes[j + 1];
                int step = Math.Abs(b.Key - a.Key);
                bool alternates = step is 1 or 2 && (j == i || b.Key == notes[j - 1].Key);
                if (!alternates || b.Start - a.End > MaxGap || a.End - a.Start > MaxNote || b.End - b.Start > MaxNote) break;
                j++;
            }
            if (j - i + 1 >= 4)
            {
                int lo = Math.Min(notes[i].Key, notes[i + 1].Key), hi = Math.Max(notes[i].Key, notes[i + 1].Key);
                var merged = new ExtractedNote { Start = notes[i].Start, End = notes[j].End, Key = lo, PeakVolume = notes.Skip(i).Take(j - i + 1).Max(n => n.PeakVolume) };
                trills[merged] = hi;
                result.Add(merged);
                i = j + 1;
            }
            else result.Add(notes[i++]);
        }
        return result;
    }

    /// <summary>A bass line: most of its notes below C3. Bass notes say the most about where the beat is.</summary>
    public static bool IsBass(IReadOnlyList<ExtractedNote> notes) =>
        notes.Count > 0 && notes.Count(n => n.Key < 48) * 2 > notes.Count;

    private static bool IsBassPart(QPart p) => !p.IsDrums && IsBassNotes(p.Notes);

    private static bool IsBassNotes(IEnumerable<QNote> notes)
    {
        int count = 0, low = 0;
        foreach (var n in notes) { count++; if (n.Keys.Count > 0 && n.Keys[0] < 48) low++; }
        return count > 0 && low * 2 > count;
    }

    public static List<Onset> CollectOnsets(List<TonalChannel> tonalChannels, List<DrumChannel> drums)
    {
        var list = new List<Onset>();
        // Whether a voice plays the bass is the voice's, not the score part's: a voice the
        // arranger split in two (its bass line, its tune) weighs as it sounds.
        var bassVoice = tonalChannels.GroupBy(c => c.Voice).ToDictionary(g => g.Key, g => IsBass(g.SelectMany(c => c.Notes).ToList()));
        foreach (var ch in tonalChannels)
        {
            bool bass = bassVoice[ch.Voice];
            foreach (var n in ch.Notes)
            {
                double dur = n.End - n.Start;
                if (dur < 0.03) continue; // grace notes and arpeggio flicker say little about the beat
                double w = Math.Min(dur, 0.5) * (0.5 + n.PeakVolume / 15.0) * (bass ? 1.5 : 1);
                list.Add(new Onset(n.Start, w));
            }
        }
        foreach (var d in drums)
            foreach (var h in d.Hits)
                list.Add(new Onset(h.Start, h.Key is 35 or 36 ? 0.4 : 0.25));
        return list;
    }

    private static List<QNote> QuantizeTonal(List<ExtractedNote> notes, BeatGrid grid, ArpeggioStyle arpeggios, Dictionary<ExtractedNote, int> trills, ref int offGrid)
    {
        // Group notes by the grid unit they start on.
        var groups = new SortedDictionary<int, List<ExtractedNote>>();
        // A note pulled onto a beat by the timing tolerance must not land on another note.
        var nearest = notes.Select(n => grid.QuantizeStrict(n.Start)).ToList();
        var taken = grid.Tolerance > 0 ? nearest.ToHashSet() : null;
        for (int i = 0; i < notes.Count; i++)
        {
            var n = notes[i];
            int k = grid.Quantize(n.Start);
            if (taken != null && k != nearest[i] && (taken.Contains(k) || groups.ContainsKey(k))) k = nearest[i];
            if (!grid.IsOnGrid(n.Start)) offGrid++;
            if (!groups.TryGetValue(k, out var g)) groups[k] = g = new List<ExtractedNote>();
            g.Add(n);
        }

        var result = new List<QNote>();
        foreach (var (start, g) in groups)
        {
            var main = g[^1];
            double unitLen = grid.StepSecondsAt(start);
            int minLen = grid.StepAt(start);
            int key = main.Key;
            var shape = trills.ContainsKey(main) ? PitchShape.None : ShapeOf(main, out key);
            var q = new QNote
            {
                Start = start,
                Length = Math.Max(minLen, grid.Quantize(main.End) - start),
                Keys = new List<int>(),
                Volume = g.Max(n => n.PeakVolume),
                Shape = shape,
                TrillUpper = trills.TryGetValue(main, out int upper) ? upper : null,
            };

            if (g.Count == 1)
            {
                q.Keys.Add(key);
                if (main.ChordKeys != null) q.Keys.AddRange(main.ChordKeys.Where(k => k != key));
                q.Keys.Sort();
            }
            else if (main.End - main.Start >= 0.75 * unitLen || IsOrnament(g, unitLen))
            {
                // Short notes leading into a held one are grace notes.
                q.Keys.Add(key);
                foreach (var n in g.Take(g.Count - 1)) q.Grace.Add(n.Key);
            }
            else if (arpeggios == ArpeggioStyle.LastNote)
            {
                q.Keys.Add(key);
                q.Length = Math.Max(minLen, grid.Quantize(g.Max(n => n.End)) - start);
            }
            else
            {
                // Several short notes inside one unit: a fast arpeggio. Write the chord.
                q.Keys.AddRange(g.Select(n => n.Key).Distinct().OrderBy(k => k));
                q.Length = Math.Max(minLen, grid.Quantize(g.Max(n => n.End)) - start);
            }
            result.Add(q);
        }

        // Merge runs of identical arpeggio chords into one longer chord.
        var merged = new List<QNote>();
        foreach (var n in result)
        {
            var prev = merged.Count > 0 ? merged[^1] : null;
            if (prev != null && prev.Keys.Count > 1 && n.Keys.Count > 1 && prev.End >= n.Start
                && prev.Keys.SequenceEqual(n.Keys) && n.Grace.Count == 0)
            {
                prev.Length = n.End - prev.Start;
                continue;
            }
            merged.Add(n);
        }

        // One voice per channel: a note ends where the next one starts. With a timing tolerance,
        // a gap of one step or less is the looseness too, not a rest worth writing.
        for (int i = 0; i + 1 < merged.Count; i++)
            if (merged[i].End > merged[i + 1].Start
                || (grid.Tolerance > 0 && merged[i + 1].Start - merged[i].End <= grid.StepAt(merged[i].End)))
                merged[i].Length = merged[i + 1].Start - merged[i].Start;
        return merged;
    }

    /// <summary>
    /// Quick notes leading into a longer one in the same step (a harpsichord-style grace
    /// note or mordent: 3 frames then 5 on an 8-frame step), as opposed to an arpeggio of
    /// equally short notes. Each leading note is at most 40% of the step and shorter than
    /// the main note, which lasts at least half the step.
    /// </summary>
    private static bool IsOrnament(List<ExtractedNote> g, double unitLen)
    {
        var main = g[^1];
        double mainLen = main.End - main.Start;
        if (mainLen < 0.5 * unitLen) return false;
        return g.Take(g.Count - 1).All(n => n.End - n.Start <= 0.4 * unitLen && n.End - n.Start < mainLen);
    }

    /// <summary>Decide the written pitch and articulation from how the pitch moves.</summary>
    private static PitchShape ShapeOf(ExtractedNote n, out int key)
    {
        key = n.Key;
        var pts = n.Points;
        if (pts.Count < 4) return PitchShape.None;

        int edge = Math.Max(1, pts.Count / 8);
        double startP = pts.Take(edge).Average(p => p.Pitch);
        double endP = pts.Skip(pts.Count - edge).Average(p => p.Pitch);
        double stable = pts.Count(p => Math.Abs(p.Pitch - n.Key) <= 0.5) / (double)pts.Count;

        if (stable < 0.4 && Math.Abs(endP - startP) >= 3)
        {
            // Mostly moving: a sweep. Write the pitch it starts from.
            key = (int)Math.Round(startP);
            return endP < startP ? PitchShape.Falloff : PitchShape.Doit;
        }
        if (startP - n.Key <= -2) return PitchShape.Scoop;
        if (startP - n.Key >= 2) return PitchShape.Plop;
        if (endP - n.Key <= -2) return PitchShape.Falloff;
        if (endP - n.Key >= 2) return PitchShape.Doit;
        return PitchShape.None;
    }

    private static List<QNote> QuantizeDrums(List<DrumHit> hits, BeatGrid grid)
    {
        var byUnit = new SortedDictionary<int, QNote>();
        foreach (var h in hits)
        {
            int k = grid.Quantize(h.Start);
            if (byUnit.TryGetValue(k, out var existing))
            {
                if (!existing.Keys.Contains(h.Key)) existing.Keys.Add(h.Key);
                continue;
            }
            byUnit[k] = new QNote { Start = k, Length = grid.StepAt(k), Keys = new List<int> { h.Key }, Volume = h.Velocity };
        }

        // Drum notes last until the next hit, at most a quarter note.
        var list = byUnit.Values.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            int next = i + 1 < list.Count ? list[i + 1].Start : int.MaxValue;
            int start = list[i].Start;
            list[i].Length = Math.Max(1, Math.Min(next, grid.Snap(start + grid.UnitsPerQuarter)) - start);
            list[i].Keys.Sort();
        }
        return list;
    }
}

/// <summary>Krumhansl-Kessler key finding over duration-weighted pitch classes.</summary>
public static class KeyFinder
{
    private static readonly double[] Major = { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 };
    private static readonly double[] Minor = { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 };

    public static (int fifths, bool minor) Find(IEnumerable<QNote> notes)
    {
        var hist = new double[12];
        foreach (var n in notes)
            foreach (var k in n.Keys)
                hist[((k % 12) + 12) % 12] += n.Length;
        if (hist.Sum() == 0) return (0, false);

        double best = double.NegativeInfinity; int bestTonic = 0; bool bestMinor = false;
        for (int tonic = 0; tonic < 12; tonic++)
            foreach (bool minor in new[] { false, true })
            {
                var prof = minor ? Minor : Major;
                double r = Correlation(hist, i => prof[((i - tonic) % 12 + 12) % 12]);
                if (r > best) { best = r; bestTonic = tonic; bestMinor = minor; }
            }

        int majorTonic = bestMinor ? (bestTonic + 3) % 12 : bestTonic;
        int fifths = (majorTonic * 7) % 12;
        if (fifths > 6) fifths -= 12;           // prefer flats past F#/Gb
        return (fifths, bestMinor);
    }

    private static double Correlation(double[] x, Func<int, double> y)
    {
        double mx = x.Average(), my = Enumerable.Range(0, 12).Average(y);
        double num = 0, dx = 0, dy = 0;
        for (int i = 0; i < 12; i++)
        {
            double a = x[i] - mx, b = y(i) - my;
            num += a * b; dx += a * a; dy += b * b;
        }
        return num / Math.Sqrt(dx * dy);
    }
}
