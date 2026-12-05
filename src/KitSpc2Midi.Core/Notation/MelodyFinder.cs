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

    public sealed record Candidate(QPart Part, double Score, string Why);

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
        foreach (var (p, s) in stats)
        {
            // Register: among this song's parts, and absolutely (a tune is rarely under the bass clef's top).
            double relative = highest > lowest ? (double)(s.Median - lowest) / (highest - lowest) : 1;
            double pitch = (0.6 + 0.4 * relative) * (s.Median < 52 ? 0.3 : s.Median < 57 ? 0.7 : 1);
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
            string why = $"key {s.Median}, steps {s.Steps:P0} skips {s.Skips:P0} repeats {s.Repeats:P0} leaps {s.Leaps:P0}, "
                + $"{s.Pitches} pitches, plays {s.Coverage:P0}, chords {s.Chords:P0}, {s.Rate:F1}/quarter, level {s.Level}"
                + (under != null ? $", {share:P0} in step under {under.Name}" : "");
            result.Add(new Candidate(p, score, why));
        }
        return result.OrderByDescending(c => c.Score).ToList();
    }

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
    public static QPart? Apply(QSong q, string? chosen = null)
    {
        QPart? melody = chosen != null
            ? q.Parts.FirstOrDefault(p => !p.IsDrums && string.Equals(p.Name, chosen, StringComparison.OrdinalIgnoreCase))
            : Find(q);
        if (melody == null) return null;
        melody.SourceName = melody.Name;
        melody.Name = MelodyName;
        melody.IsMelody = true;
        melody.Program = SoloProgram(melody);
        q.Parts.Remove(melody);
        q.Parts.Insert(0, melody);
        foreach (var p in q.Parts.Where(p => !p.IsDrums))
            Scale(p, p == melody ? MelodyLevel : AccompanimentLevel);
        return melody;
    }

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
