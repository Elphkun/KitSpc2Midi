namespace KitSpc2Midi.Core.Notation;

/// <summary>
/// Finds the part that carries a song's tune, and brings it forward in the score: first in the
/// list, named "Melody", played a step louder than the band. SNES songs often give the tune to
/// a soft voice under busy accompaniment, so a player hunting for it in a score of
/// "String Ensemble 1 / String Ensemble 2 / Flute" has to listen for it first.
/// </summary>
/// <remarks>
/// The tune is the high line that sings: one note at a time, mostly steps and small skips over
/// a good range of pitches, at a walking pace, present through most of the song, among the
/// loudest voices. Arpeggios (fast, leaping, few pitches), ostinatos (the same few notes over
/// and over), basses, pads (long chords) and echoes (a quieter copy) each fail one of those.
/// </remarks>
public static class MelodyFinder
{
    public const string MelodyName = "Melody";
    /// <summary>The melody's usual loud note: f (velocity about 118).</summary>
    public const int MelodyLevel = 13;
    /// <summary>Everything else when a melody stands out: mp (velocity about 87).</summary>
    public const int AccompanimentLevel = 7;

    public sealed record Candidate(QPart Part, double Score, string Why, double Coverage = 0, int Median = 0);

    /// <summary>Every pitched part with enough notes to judge, best melody first.</summary>
    public static List<Candidate> Rank(QSong q)
    {
        var parts = q.Parts.Where(p => !p.IsDrums && p.Notes.Count >= 8).ToList();
        if (parts.Count == 0) return new();
        int songEnd = q.Parts.SelectMany(p => p.Notes).Select(n => n.End).DefaultIfEmpty(1).Max();
        int upq = Math.Max(1, q.Grid.UnitsPerQuarter);
        var stats = parts.ToDictionary(p => p, p => Stats.Of(p, songEnd, upq));
        int loudest = Math.Max(1, stats.Values.Max(s => s.Level));
        int highest = stats.Values.Max(s => s.Median), lowest = stats.Values.Min(s => s.Median);
        double busiest = stats.Values.Max(s => Math.Min(s.Rate, BusyRate));

        var result = new List<Candidate>();
        var raw = new Dictionary<QPart, double>();
        foreach (var (p, s) in stats)
        {
            // Register: among this song's parts, and absolutely (a tune is rarely under the bass clef's top).
            double relative = highest > lowest ? (double)(s.Median - lowest) / (highest - lowest) : 1;
            double pitch = (0.6 + 0.4 * relative) * Low(s.Median);
            // Contour: a tune moves mostly by steps and small skips; an arpeggio leaps, an ostinato repeats.
            double contour = Math.Clamp(0.25 + s.Steps + 0.6 * s.Skips - 0.6 * s.Repeats - 0.5 * Math.Max(0, s.Leaps - 0.25), 0.05, 1.2);
            double variety = Math.Min(1, s.Pitches / 9.0);
            double presence = Math.Sqrt(Math.Min(1, s.Coverage / 0.5));
            // Chords count a little against: a tune doubled in thirds is still the tune, a pad isn't.
            double single = 1 - 0.3 * s.Chords;
            // Pace: notes per quarter while playing. Above three it's figuration, below a third a pad.
            double pace = s.Rate > 3 ? 3 / s.Rate : s.Rate < 0.35 ? s.Rate / 0.35 : 1;
            // Activity: the tune has the most to say. A held counterline under it (Balrog's flute,
            // sounding with the lead's downbeats) moves half as often.
            double activity = Math.Sqrt(Math.Min(s.Rate, BusyRate) / Math.Max(0.01, busiest));
            // The chip's level is no guide to what stands out (it leaves out how loud the sample
            // is: Balrog's lead is played quietly), so it only breaks ties, e.g. a lead and its echo.
            double loud = 0.95 + 0.05 * s.Level / loudest;
            // A harmony line: moves in step with a higher part, note for note (Dancing Mad's second
            // organ voice a third under the tune). The tune is the one on top.
            var (under, share) = Shadowing(p, s, stats);
            double harmony = share > HarmonyShare ? 1 - (share - HarmonyShare) / (1 - HarmonyShare) * 0.8 : 1;
            double score = pitch * contour * variety * presence * single * pace * activity * loud * harmony;
            raw[p] = score / Low(s.Median);
            string why = $"key {s.Median}, steps {s.Steps:P0} skips {s.Skips:P0} repeats {s.Repeats:P0} leaps {s.Leaps:P0}, "
                + $"{s.Pitches} pitches, plays {s.Coverage:P0}, chords {s.Chords:P0}, {s.Rate:F1}/quarter, level {s.Level}"
                + (under != null ? $", {share:P0} in step under {under.Name}" : "");
            result.Add(new Candidate(p, score, why, s.Coverage, s.Median));
        }
        // A tune can lie low: when the line that sings best is under the treble and nothing
        // above it comes close (The Farm's deep strings, under a flute that plays a phrase now
        // and then), it is the tune, low as it is. Not the bass itself: a bass instrument, or the
        // lowest part, is the song's bass line however well it moves.
        var best = result.MaxBy(c => raw[c.Part])!;
        int bestKey = stats[best.Part].Median;
        bool bassLine = best.Part.Program is >= 32 and <= 39 || stats.Values.All(t => t.Median >= bestKey);
        if (Low(bestKey) < 1 && !bassLine && raw[best.Part] >= MinScore
            && result.Where(c => stats[c.Part].Median > bestKey).All(c => raw[c.Part] * LowTuneMargin <= raw[best.Part]))
        {
            result.Remove(best);
            result.Add(best with { Score = raw[best.Part], Why = best.Why + ", the tune though low" });
        }
        return result.OrderByDescending(c => c.Score).ToList();
    }

    /// <summary>Under the treble a line is rarely the tune: it counts for less (a bass, a cello line).</summary>
    private static double Low(int median) => median < 52 ? 0.3 : median < 57 ? 0.7 : 1;

    /// <summary>How much better than every higher part a low line must sing to be the tune.</summary>
    private const double LowTuneMargin = 1.5;

    /// <summary>The melody part, or null when no part clearly sings (a drum loop, a pad wash).</summary>
    public static QPart? Find(QSong q)
    {
        var ranked = Rank(q);
        if (ranked.Count == 0 || ranked[0].Score < MinScore) return null;
        return ranked[0].Part;
    }

    /// <summary>Share of notes in step with a higher part above which a part counts as its harmony.</summary>
    private const double HarmonyShare = 0.5;

    /// <summary>
    /// The higher part this one most often moves in step with (starting its notes on the same
    /// unit, the other part sounding above it), and the share of notes that do: of this part's
    /// and of the other's, whichever is less.
    /// </summary>
    private static (QPart? Part, double Share) Shadowing(QPart p, Stats s, Dictionary<QPart, Stats> all)
    {
        QPart? best = null;
        double bestShare = 0;
        var mine = p.Notes.Where(n => n.Keys.Count > 0).ToList();
        if (mine.Count == 0) return (null, 0);
        foreach (var (q, t) in all)
        {
            if (q == p || t.Median <= s.Median) continue;
            var above = q.Notes.Where(n => n.Keys.Count > 0).GroupBy(n => n.Start).ToDictionary(g => g.Key, g => g.Max(n => n.Keys.Max()));
            if (above.Count == 0) continue;
            var together = mine.Where(n => above.TryGetValue(n.Start, out int top) && top > n.Keys.Max()).Select(n => n.Start).ToHashSet();
            // Both ways: a harmony line and its tune move together note for note. A held line under
            // an arpeggio (Mega Man X's boss strings under the glockenspiel) starts its notes on the
            // arpeggio's too, but the arpeggio's notes mostly start alone: that line is the tune.
            double mineShare = mine.Count(n => together.Contains(n.Start)) / (double)mine.Count;
            double theirs = together.Count / (double)above.Count;
            double share = theirs > HarmonyShare ? mineShare : Math.Min(mineShare, theirs);
            if (share > bestShare) { bestShare = share; best = q; }
        }
        return (best, bestShare);
    }

    /// <summary>Notes per quarter past which more notes don't make a part more of a tune.</summary>
    private const double BusyRate = 2.5;

    /// <summary>Below this a song has no tune worth leading with.</summary>
    public const double MinScore = 0.08;

    /// <summary>
    /// Lead with the melody: <paramref name="chosen"/> (a part name, as the arranger named it) when
    /// given, else the one found. It goes first, is named "Melody", plays at f over an mp band,
    /// and a pad or string section carrying it becomes a solo voice. Returns the melody part.
    /// </summary>
    public static QPart? Apply(QSong q, string? chosen = null, string? counterChosen = null)
    {
        var ranked = Rank(q);
        QPart? Named(string name) => q.Parts.FirstOrDefault(p => !p.IsDrums && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        QPart? melody = chosen != null ? Named(chosen) : ranked.Count > 0 && ranked[0].Score >= MinScore ? ranked[0].Part : null;
        if (melody == null) return null;
        if (chosen == null) { PhraseHandOff(q, melody, ranked); HandOff(q, melody, ranked); }
        // The countermelody is picked before the melody's name changes, from the parts as ranked.
        QPart? counter = counterChosen == null ? FindCountermelody(q, melody, ranked)
            : counterChosen.Length == 0 ? null : Named(counterChosen);
        if (counter == melody) counter = null;
        melody.SourceName = melody.Name;
        melody.Name = MelodyName;
        melody.IsMelody = true;
        melody.Program = SoloProgram(melody);
        q.Parts.Remove(melody);
        q.Parts.Insert(0, melody);
        if (counter != null)
        {
            counter.SourceName = counter.Name;
            counter.Name = CountermelodyName;
            counter.IsCountermelody = true;
            // A section playing a wide line (strings in octaves) keeps its section: one violin can't reach it.
            int solo = SoloProgram(counter);
            var (lo, hi) = KitSpc2Midi.Core.Instruments.GeneralMidi.Range(solo);
            if (counter.Notes.All(n => n.Keys.All(k => k >= lo && k <= hi))) counter.Program = solo;
            q.Parts.Remove(counter);
            q.Parts.Insert(1, counter);
        }
        foreach (var p in q.Parts.Where(p => !p.IsDrums))
            Scale(p, p == melody ? MelodyLevel : p == counter ? CountermelodyLevel : AccompanimentLevel);
        return melody;
    }

    public const string CountermelodyName = "Countermelody";
    /// <summary>The countermelody's usual loud note: mf, between the melody and the band.</summary>
    public const int CountermelodyLevel = 10;
    /// <summary>A countermelody must sing at least this share as well as the melody.</summary>
    public const double CounterShare = 0.5;
    /// <summary>And sound through at least this share of the song.</summary>
    public const double CounterCoverage = 0.35;
    /// <summary>Above this share of its notes struck with the melody's, a line is the melody's harmony, not a line of its own.</summary>
    public const double CounterTogether = 0.6;

    /// <summary>
    /// The second line that sings (Mystic Quest's battle guitars under the organ tune): the next
    /// most tune-like part that is no bass (a bass instrument, or the lowest part), plays through
    /// a good part of the song, and moves on its own rather than note for note with the melody
    /// (a harmony a third under it) or as its copy.
    /// </summary>
    public static QPart? FindCountermelody(QSong q, QPart melody, List<Candidate> ranked)
    {
        var top = ranked.FirstOrDefault(c => c.Part == melody);
        if (top == null) return null;
        int lowest = ranked.Min(c => c.Median);
        var starts = melody.Notes.Where(n => n.Keys.Count > 0).Select(n => n.Start).ToHashSet();
        foreach (var c in ranked)
        {
            if (c.Part == melody || c.Part.IsDrums) continue;
            if (c.Score < Math.Max(MinScore, CounterShare * top.Score)) break;
            if (c.Part.Program is >= 32 and <= 39 || c.Median == lowest && ranked.Count > 2) continue;
            if (c.Coverage < CounterCoverage) continue;
            var notes = c.Part.Notes.Where(n => n.Keys.Count > 0).ToList();
            if (notes.Count == 0) continue;
            double together = notes.Count(n => starts.Contains(n.Start)) / (double)notes.Count;
            if (together > CounterTogether) continue;
            return c.Part;
        }
        return null;
    }

    /// <summary>A part must score this share of the melody's to take the tune over while it rests.</summary>
    public const double HandOffShare = 0.6;
    /// <summary>
    /// Bars the melody must rest for another part to take the tune. One: Gogo's brass answers
    /// the flute for a bar at a time.
    /// </summary>
    private const int HandOffBars = 1;
    /// <summary>Of a rest it fills, the share a part must play through to take the tune over.</summary>
    private const double HandOffCover = 0.5;

    /// <summary>
    /// A tune that passes between parts (Gogo: one phrase on strings, the answer on the flute)
    /// is one melody. Where the melody part rests for a bar or more between its phrases, the
    /// part that sings there (one that ranks close to it, plays through the rest, and isn't
    /// below it by more than an octave) lends the melody its notes, with the instrument's name
    /// written where it takes over and where the melody's own instrument comes back.
    /// </summary>
    private static void HandOff(QSong q, QPart melody, List<Candidate> ranked)
    {
        var notes = melody.Notes.Where(n => n.Keys.Count > 0).OrderBy(n => n.Start).ToList();
        if (notes.Count < 2) return;
        int upb = q.Grid.UnitsPerBar;
        double top = ranked[0].Score;
        int median = Median(melody);
        var others = ranked.Where(c => c.Part != melody && !c.Part.IsDrums && c.Score >= HandOffShare * top && Median(c.Part) >= median - 12)
            .Select(c => c.Part).ToList();
        if (others.Count == 0) return;
        var borrowed = new List<(QPart From, QNote Note)>();
        // The rests between the melody's phrases; in a loop, also from the repeat sign to its
        // first phrase and from its last to the end of the pass (Gogo's loop opens on the strings).
        var gaps = new List<(int From, int To)>();
        for (int i = 0; i + 1 < notes.Count; i++) gaps.Add((notes[i].End, notes[i + 1].Start));
        if (q.RepeatStartUnit is int rs && q.RepeatEndUnit is int re)
        {
            var inLoop = notes.Where(n => n.Start >= rs && n.Start < re).ToList();
            if (inLoop.Count > 0)
            {
                gaps.Add((rs, inLoop[0].Start));
                gaps.Add((inLoop[^1].End, re));
            }
        }
        var score = ranked.ToDictionary(c => c.Part, c => c.Score);
        foreach (var (from, to) in gaps.Distinct())
        {
            if (to - from < HandOffBars * upb) continue;
            // The part that sings there: plays through most of the rest, by steps and small skips
            // rather than an accompaniment's leaps and repeated notes.
            QPart? best = null;
            double bestValue = 0;
            foreach (var p in others)
            {
                var inside = p.Notes.Where(n => n.Start >= from && n.Start < to && n.Keys.Count > 0).ToList();
                if (inside.Count < 4) continue;
                // Plays through the rest: from its first note to the end of its last (short,
                // detached notes count; a held accompaniment doesn't win by its length).
                double cover = (Math.Min(inside.Max(n => n.End), to) - inside[0].Start) / (double)(to - from);
                if (cover < HandOffCover) continue;
                double value = score[p] * Contour(inside);
                if (value > bestValue) { best = p; bestValue = value; }
            }
            if (best == null) continue;
            foreach (var n in best.Notes.Where(n => n.Start >= from && n.Start < to && n.Keys.Count > 0).ToList())
                borrowed.Add((best, n));
        }
        if (borrowed.Count == 0) return;
        string own = Instrument(melody);
        foreach (var group in borrowed.GroupBy(b => b.From))
            foreach (var (_, n) in group) group.Key.Notes.Remove(n);
        // Each stretch borrowed names its instrument; the melody's own name comes back after it.
        QPart? lender = null;
        foreach (var (from, n) in borrowed.OrderBy(b => b.Note.Start))
        {
            // Named where the instrument changes (a second flute taking over from the first isn't).
            if (from != lender && Instrument(from) != own) melody.Cues[n.Start] = Instrument(from);
            bool named = Instrument(from) != own;
            lender = from;
            melody.Notes.Add(n);
            var next = notes.FirstOrDefault(m => m.Start >= n.End) ?? notes.FirstOrDefault(m => m.Start > n.Start);
            if (next != null && !borrowed.Any(b => b.Note.Start > n.Start && b.Note.Start < next.Start))
            {
                if (named) melody.Cues[next.Start] = own;
                lender = null;
                if (n.End > next.Start) n.Length = Math.Max(1, next.Start - n.Start);
            }
        }
        melody.Notes.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    /// <summary>Bars in a phrase window for <see cref="PhraseHandOff"/>.</summary>
    private const int PhraseBars = 2;
    /// <summary>How much better another line must sing in a phrase, two phrases running, to take the tune.</summary>
    private const double PhraseSwitch = 1.5;
    /// <summary>The least a phrase must sing to take the tune.</summary>
    private const double PhraseMin = 0.12;

    /// <summary>
    /// A melody part that turns to accompaniment for a while (Mystic Quest's battle flute runs
    /// arpeggios under the tune, then takes it back) gives way there, phrase by phrase, to the
    /// line that sings. In each two-bar window each line is scored as <see cref="Rank"/> scores a
    /// part; another line takes the tune when it sings clearly better (half again as well) in two
    /// windows running, and keeps it until the melody's own line sings at least as well again.
    /// The two parts swap their notes there, so nothing is lost, and the melody names the
    /// instrument where it changes hands.
    /// </summary>
    private static void PhraseHandOff(QSong q, QPart melody, List<Candidate> ranked)
    {
        int upb = q.Grid.UnitsPerBar, upq = Math.Max(1, q.Grid.UnitsPerQuarter);
        int win = PhraseBars * upb;
        if (win <= 0 || melody.Notes.Count == 0) return;
        double top = ranked.FirstOrDefault(c => c.Part == melody)?.Score ?? 0;
        int median = Median(melody);
        var others = ranked.Where(c => c.Part != melody && !c.Part.IsDrums && c.Part.Program is not (>= 32 and <= 39)
                && c.Score >= HandOffShare * top && c.Median >= median - 12)
            .Select(c => c.Part).ToList();
        if (others.Count == 0) return;
        var lines = others.Prepend(melody).ToList();
        int origin = q.Grid.BarStartAtOrBefore(melody.Notes.Min(n => n.Start));
        int end = lines.SelectMany(p => p.Notes).Max(n => n.End);
        int windows = (end - origin + win - 1) / win;
        if (windows < 3) return;

        // Who sings best in each window, if not the melody.
        var leader = new QPart?[windows];
        var value = new Dictionary<QPart, double>[windows];
        for (int w = 0; w < windows; w++)
        {
            int from = origin + w * win, to = from + win;
            value[w] = lines.ToDictionary(p => p, p => PhraseScore(p, from, to, lines, upq));
        }
        QPart? current = null;
        for (int w = 0; w < windows; w++)
        {
            double mine = value[w][melody];
            if (current != null && value[w][current] >= mine && value[w][current] >= PhraseMin) { leader[w] = current; continue; }
            current = null;
            var best = others.MaxBy(p => value[w][p])!;
            bool Better(int i) => i < windows && value[i][best] >= PhraseMin && value[i][best] >= PhraseSwitch * value[i][melody];
            if (Better(w) && Better(w + 1)) { current = best; leader[w] = best; }
        }
        if (leader.All(l => l == null)) return;

        string own = Instrument(melody);
        QPart? previous = null;
        for (int w = 0; w < windows; w++)
        {
            int from = origin + w * win, to = from + win;
            var lead = leader[w];
            if (lead != null)
            {
                var mineNotes = melody.Notes.Where(n => n.Start >= from && n.Start < to).ToList();
                var theirs = lead.Notes.Where(n => n.Start >= from && n.Start < to).ToList();
                foreach (var n in mineNotes) { melody.Notes.Remove(n); lead.Notes.Add(n); }
                foreach (var n in theirs) { lead.Notes.Remove(n); melody.Notes.Add(n); }
                if (lead != previous && theirs.Count > 0 && Instrument(lead) != own) melody.Cues[theirs.Min(n => n.Start)] = Instrument(lead);
            }
            else if (previous != null && Instrument(previous) != own)
            {
                var back = melody.Notes.Where(n => n.Start >= from && n.Keys.Count > 0).OrderBy(n => n.Start).FirstOrDefault();
                if (back != null) melody.Cues[back.Start] = own;
            }
            previous = lead;
        }
        foreach (var p in lines) p.Notes.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    /// <summary>How well a line sings in one stretch: <see cref="Rank"/>'s factors on its notes there.</summary>
    private static double PhraseScore(QPart p, int from, int to, List<QPart> lines, int upq)
    {
        var notes = p.Notes.Where(n => n.Start >= from && n.Start < to && n.Keys.Count > 0).OrderBy(n => n.Start).ToList();
        if (notes.Count < 3) return 0;
        var tops = notes.Select(n => n.Keys.Max()).OrderBy(k => k).ToList();
        int med = tops[tops.Count / 2];
        double variety = Math.Min(1, tops.Distinct().Count() / 5.0);
        int first = notes[0].Start, last = Math.Min(to, notes.Max(n => n.End));
        double rate = notes.Count / Math.Max(1.0, (last - first) / (double)upq);
        double pace = rate > 3 ? 3 / rate : rate < 0.35 ? rate / 0.35 : 1;
        double single = 1 - 0.3 * notes.Count(n => n.Keys.Count > 1) / (double)notes.Count;
        // A harmony: struck with a higher line, note for note.
        var above = lines.Where(o => o != p).SelectMany(o => o.Notes.Where(n => n.Start >= from && n.Start < to && n.Keys.Count > 0))
            .GroupBy(n => n.Start).ToDictionary(g => g.Key, g => g.Max(n => n.Keys.Max()));
        double share = notes.Count(n => above.TryGetValue(n.Start, out int k) && k > n.Keys.Max()) / (double)notes.Count;
        double harmony = share > HarmonyShare ? 1 - (share - HarmonyShare) / (1 - HarmonyShare) * 0.8 : 1;
        return Contour(notes) * variety * pace * single * Low(med) * harmony;
    }

    /// <summary>How much a run of notes moves like a tune (the contour factor of <see cref="Rank"/>).</summary>
    private static double Contour(List<QNote> notes)
    {
        int steps = 0, skips = 0, repeats = 0, leaps = 0;
        for (int i = 1; i < notes.Count; i++)
        {
            int d = Math.Abs(notes[i].Keys.Max() - notes[i - 1].Keys.Max());
            if (d == 0) repeats++; else if (d <= 2) steps++; else if (d <= 4) skips++; else leaps++;
        }
        double m = Math.Max(1, notes.Count - 1);
        return Math.Clamp(0.25 + steps / m + 0.6 * skips / m - 0.6 * repeats / m - 0.5 * Math.Max(0, leaps / m - 0.25), 0.05, 1.2);
    }

    /// <summary>A part's instrument for a cue: "Flute", "Brass Section".</summary>
    private static string Instrument(QPart p) =>
        p.IsDrums ? "Drums" : KitSpc2Midi.Core.Instruments.GeneralMidi.ProgramName(SoloProgram(p));

    /// <summary>
    /// A melody-friendly program. A pad or a string section is slow to speak and sits back in the
    /// mix; carrying a tune, it reads and plays better as one instrument of the same family.
    /// </summary>
    public static int SoloProgram(QPart p)
    {
        int median = Median(p);
        return p.Program switch
        {
            >= 88 and <= 95 => median >= 60 ? 73 : 71,      // pads: flute, or clarinet lower down
            >= 48 and <= 51 => median >= 55 ? 40 : 42,      // string sections: violin, or cello
            52 or 53 or 54 => median >= 60 ? 73 : 71,       // voices
            _ => p.Program,
        };
    }

    /// <summary>Set a part's usual loud note to <paramref name="level"/>, keeping its own dynamics.</summary>
    private static void Scale(QPart p, int level)
    {
        if (p.Notes.Count == 0) return;
        int usual = Usual(p);
        if (usual <= 0) return;
        double gain = (double)level / usual;
        foreach (var n in p.Notes) n.Volume = Math.Clamp((int)Math.Round(n.Volume * gain), 1, 15);
    }

    private static int Usual(QPart p)
    {
        var sorted = p.Notes.Select(n => n.Volume).OrderBy(v => v).ToList();
        return sorted[(int)Math.Floor(0.9 * (sorted.Count - 1))];
    }

    private static int Median(QPart p)
    {
        var keys = p.Notes.Where(n => n.Keys.Count > 0).Select(n => n.Keys.Max()).OrderBy(k => k).ToList();
        return keys.Count == 0 ? 60 : keys[keys.Count / 2];
    }

    private sealed record Stats(int Median, double Steps, double Skips, double Repeats, double Leaps, int Pitches,
        double Coverage, double Chords, double Rate, int Level)
    {
        public static Stats Of(QPart p, int songEnd, int upq)
        {
            var notes = p.Notes.Where(n => n.Keys.Count > 0).OrderBy(n => n.Start).ToList();
            var top = notes.Select(n => n.Keys.Max()).ToList();
            int steps = 0, skips = 0, repeats = 0, leaps = 0, moves = 0;
            for (int i = 1; i < notes.Count; i++)
            {
                // A long rest starts a new phrase; the jump into it says nothing.
                if (notes[i].Start - notes[i - 1].End > 2 * upq) continue;
                int d = Math.Abs(top[i] - top[i - 1]);
                moves++;
                if (d == 0) repeats++;
                else if (d <= 2) steps++;
                else if (d <= 4) skips++;
                else leaps++;
            }
            double m = Math.Max(1, moves);
            // Coverage: time inside phrases (rests of up to a bar count as playing).
            long covered = 0;
            int from = -1, to = -1;
            foreach (var n in notes)
            {
                if (n.Start > to + 4 * upq) { if (to > from) covered += to - from; from = n.Start; to = n.End; }
                else to = Math.Max(to, n.End);
            }
            if (to > from) covered += to - from;
            var sortedLevel = p.Notes.Select(n => n.RawVolume).OrderBy(v => v).ToList();
            return new Stats(
                Median: top.Count == 0 ? 0 : top.OrderBy(k => k).ElementAt(top.Count / 2),
                Steps: steps / m, Skips: skips / m, Repeats: repeats / m, Leaps: leaps / m,
                Pitches: top.Distinct().Count(),
                Coverage: (double)covered / Math.Max(1, songEnd),
                Chords: notes.Count(n => n.Keys.Count > 1) / (double)Math.Max(1, notes.Count),
                Rate: notes.Count / Math.Max(1.0, covered / (double)upq),
                Level: sortedLevel.Count == 0 ? 0 : sortedLevel[(int)Math.Floor(0.9 * (sortedLevel.Count - 1))]);
        }
    }
}
