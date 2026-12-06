using KitSpc2Midi.Core.Instruments;

namespace KitSpc2Midi.Core.Conversion;

/// <summary>How voices become parts in the score.</summary>
public sealed class ArrangeOptions
{
    /// <summary>Leave out a voice that plays the same notes as another at the same time (a doubling for a fuller sound).</summary>
    public bool DropDoubles { get; set; } = true;
    /// <summary>Leave out a voice that repeats another a fixed moment later (a delay or echo effect).</summary>
    public bool DropEchoes { get; set; } = true;
    /// <summary>
    /// Give an instrument its own part when a voice plays it on the other side of middle C from
    /// the voice's main instrument (a voice that plays the bass line in one section and the
    /// clarinet in another), so a high part doesn't fill with ledger lines below the bass clef.
    /// </summary>
    public bool SplitInstruments { get; set; } = true;
    /// <summary>Put voices playing the same instrument in the same rhythm into one part, as chords.</summary>
    public bool MergeChords { get; set; } = true;
    /// <summary>Name parts after their instrument ("Church Organ") instead of the voice ("Voice 3").</summary>
    public bool NameByInstrument { get; set; } = true;
    /// <summary>Hold a note for as long as the echo keeps it sounding (see <see cref="EchoRing"/>).</summary>
    public bool HoldThroughEcho { get; set; } = true;

    public static ArrangeOptions Readable => new();
    public static ArrangeOptions Balanced => new();
    /// <summary>Every voice its own part, nothing left out.</summary>
    public static ArrangeOptions Detailed => new() { SplitInstruments = false, DropDoubles = false, DropEchoes = false, MergeChords = false, NameByInstrument = false, HoldThroughEcho = false };
}

/// <summary>What the arranger did, for the summary.</summary>
public sealed record ArrangeReport(List<string> Dropped, List<string> Merged);

/// <summary>
/// Turns the 8 DSP voices into score parts. A game spends voices on sound, not on parts: the
/// same line doubled for thickness, the same line again a moment later as an echo, a chord
/// spread over three voices. Read as a score, those are one part. This works on the notes
/// found for each voice (one track per voice in the MIDI stays as it is).
/// </summary>
public static class Arranger
{
    /// <summary>Two notes start together if within this many seconds.</summary>
    private const double TogetherSeconds = 0.012;
    /// <summary>How far an echoed note may sit from where the delay puts it.</summary>
    private const double EchoJitterSeconds = 0.025;
    /// <summary>How far a part split from a voice may trail another, note for note, and still be its double.</summary>
    private const double TrailSeconds = 0.25;

    public static (SongNotes Notes, ArrangeReport Report) Arrange(SpcSong song, SongNotes notes, ArrangeOptions o)
    {
        var report = new ArrangeReport(new(), new());
        var voices = notes.Tonal.Where(t => t.Notes.Count > 0).ToList();

        if (o.DropDoubles || o.DropEchoes)
        {
            // Compare each voice with every busier one; drop it if it copies one of them.
            var order = voices.OrderByDescending(v => v.Notes.Count).ThenBy(v => v.MidiChannel).ToList();
            var kept = new List<TonalChannel>();
            foreach (var v in order)
            {
                string? why = null;
                foreach (var k in kept)
                {
                    if (o.DropDoubles && Copies(v.Notes, k.Notes, 0, octaveOk: true) >= 0.9) { why = $"{v.Name} doubles {k.Name}"; break; }
                    if (o.DropEchoes && EchoDelay(v.Notes, k.Notes) is double d) { why = $"{v.Name} echoes {k.Name} {d * 1000:F0} ms later"; break; }
                }
                if (why != null) report.Dropped.Add(why);
                else kept.Add(v);
            }
            // An echo of a chord is spread over several voices: compare each remaining voice
            // (quietest part first) with all the others together.
            foreach (var v in kept.OrderBy(v => v.Notes.Count).ToList())
            {
                var others = kept.Where(k => k != v).ToList();
                if (others.Count < 2) break;
                var all = others.SelectMany(k => k.Notes).OrderBy(n => n.Start).ToList();
                string names = string.Join(", ", others.Select(k => k.Name));
                string? why = null;
                if (o.DropDoubles && Copies(v.Notes, all, 0, octaveOk: true) >= 0.9) why = $"{v.Name} doubles notes of {names}";
                else if (o.DropEchoes && EchoDelay(v.Notes, all) is double d) why = $"{v.Name} echoes {names} {d * 1000:F0} ms later";
                if (why == null) continue;
                report.Dropped.Add(why);
                kept.Remove(v);
            }
            voices = voices.Where(kept.Contains).ToList();
        }
        // After the doubles and echoes are out: which voices sound is the sound's business, how
        // the score lays them out the score's.
        if (o.SplitInstruments)
        {
            voices = SplitInstruments(song, voices, report);
            // Two voices can differ only in one instrument (The Farm's voices 5 and 6: the low
            // strings and their echo, under two different flute lines): split apart, the pieces
            // that copy another part of the same instrument go.
            foreach (var v in voices.Where(v => voices.Count(w => w.Voice == v.Voice) > 1).OrderBy(v => v.Notes.Count).ToList())
            {
                string? why = null;
                foreach (var k in voices.Where(k => k != v && k.Voice != v.Voice && k.Program == v.Program && k.Notes.Count >= v.Notes.Count))
                {
                    // Its notes may trail a moment behind (The Farm's second strings, by 30-120 ms).
                    if (o.DropDoubles && (Copies(v.Notes, k.Notes, 0, octaveOk: true) >= 0.9 || Trails(v.Notes, k.Notes) >= 0.9)) { why = $"{v.Name} doubles {k.Name}"; break; }
                    if (o.DropEchoes && EchoDelay(v.Notes, k.Notes) is double d) { why = $"{v.Name} echoes {k.Name} {d * 1000:F0} ms later"; break; }
                }
                if (why == null) continue;
                report.Dropped.Add(why);
                voices.Remove(v);
            }
        }

        var parts = new List<TonalChannel>();
        if (o.MergeChords)
        {
            // Voices with the same instrument that move together become one chord part.
            var used = new HashSet<TonalChannel>();
            foreach (var v in voices)
            {
                if (used.Contains(v)) continue;
                var group = new List<TonalChannel> { v };
                foreach (var w in voices)
                {
                    if (w == v || used.Contains(w) || w.Program != v.Program) continue;
                    if (group.All(g => Together(g.Notes, w.Notes) >= 0.8)) group.Add(w);
                }
                foreach (var g in group) used.Add(g);
                if (group.Count == 1) { parts.Add(v); continue; }
                report.Merged.Add($"{string.Join(", ", group.Select(g => g.Name))} as chords");
                parts.Add(v with { Name = string.Join(" + ", group.Select(g => g.Name)), Notes = MergeAsChords(group) });
            }
        }
        else parts.AddRange(voices);

        // Name parts by instrument (numbering repeats), or keep voice names with the instrument added.
        var named = new List<TonalChannel>();
        var pedals = o.NameByInstrument ? parts.Where(p => IsPedal(p, parts)).ToHashSet() : new HashSet<TonalChannel>();
        var counts = parts.Where(p => !pedals.Contains(p)).GroupBy(p => p.Program).ToDictionary(g => g.Key, g => g.Count());
        var seen = new Dictionary<int, int>();
        foreach (var p in parts)
        {
            string inst = GeneralMidi.ProgramName(p.Program);
            string name;
            // An organ's bass line under its other organ parts is the pedal: name it so.
            if (pedals.Contains(p)) name = $"{inst} (pedal)";
            else if (o.NameByInstrument)
            {
                seen[p.Program] = seen.GetValueOrDefault(p.Program) + 1;
                name = counts[p.Program] > 1 ? $"{inst} {seen[p.Program]}" : inst;
            }
            else name = $"{p.Name} ({inst})";
            named.Add(p with { Name = name });
        }

        var result = new SongNotes { FrameRate = notes.FrameRate };
        result.Tonal.AddRange(named);
        result.Drums.AddRange(notes.Drums);
        return (result, report);
    }

    /// <summary>Notes an instrument needs in a voice before it gets a part of its own.</summary>
    private const int SplitMinNotes = 16;
    /// <summary>How far (semitones, median to median) from the voice's main instrument it must play.</summary>
    private const int SplitDistance = 12;
    /// <summary>
    /// And on the other side of middle C: one of the two under C3 (the bass staff's), the other
    /// from C4 up (the treble's). Instruments that share a staff stay in one part.
    /// </summary>
    private const int BassBelow = 48, TrebleFrom = 60;

    /// <summary>
    /// Each voice, with any instrument it plays far from its main one taken out into a part of
    /// its own, on a free MIDI channel (DK Island Swing's voice 4 plays the bass line, then the
    /// jungle's clarinet two octaves higher).
    /// </summary>
    private static List<TonalChannel> SplitInstruments(SpcSong song, List<TonalChannel> voices, ArrangeReport report)
    {
        var sampleOf = new Dictionary<ExtractedNote, int>(ReferenceEqualityComparer.Instance);
        foreach (var vn in song.Voices)
            for (int i = 0; i < vn.Notes.Count && i < vn.NoteSamples.Count; i++) sampleOf[vn.Notes[i]] = vn.NoteSamples[i];
        int ProgramOf(ExtractedNote n) =>
            sampleOf.TryGetValue(n, out int s) && song.Instruments.TryGetValue(s, out var inst) && !inst.IsDrum ? inst.Program : -1;
        var free = new Queue<int>(Enumerable.Range(0, 16).Where(c => c != 9 && voices.All(v => v.MidiChannel != c)));
        var result = new List<TonalChannel>();
        foreach (var v in voices)
        {
            var groups = v.Notes.GroupBy(ProgramOf).Where(g => g.Key >= 0).OrderByDescending(g => g.Count()).ToList();
            if (groups.Count < 2) { result.Add(v); continue; }
            int main = Median(groups[0]);
            bool Apart(int m) => Math.Abs(m - main) >= SplitDistance
                && (m < BassBelow && main >= TrebleFrom || main < BassBelow && m >= TrebleFrom);
            var apart = groups.Skip(1).Where(g => g.Count() >= SplitMinNotes && Apart(Median(g))).ToList();
            if (apart.Count == 0 || free.Count < apart.Count) { result.Add(v); continue; }
            var moved = apart.SelectMany(g => g).ToHashSet(ReferenceEqualityComparer.Instance);
            result.Add(v with { Notes = v.Notes.Where(n => !moved.Contains(n)).ToList(), Program = groups[0].Key });
            foreach (var g in apart)
            {
                result.Add(new TonalChannel($"{v.Name} {GeneralMidi.ProgramName(g.Key)}", free.Dequeue(), g.Key, g.ToList()) { Voice = v.Voice });
                report.Merged.Add($"{v.Name}'s {GeneralMidi.ProgramName(g.Key)} as a part of its own");
            }
        }
        return result;

        static int Median(IEnumerable<ExtractedNote> ns)
        {
            var keys = ns.Select(n => n.Key).OrderBy(k => k).ToList();
            return keys[keys.Count / 2];
        }
    }

    /// <summary>An organ part that lies below every other part with its program (median key under C3).</summary>
    private static bool IsPedal(TonalChannel p, List<TonalChannel> parts)
    {
        if (p.Program is < 16 or > 20) return false;
        var others = parts.Where(q => q != p && q.Program == p.Program && q.Notes.Count > 0).ToList();
        if (others.Count == 0 || p.Notes.Count == 0) return false;
        int median = MedianKey(p);
        return median < 48 && others.All(q => MedianKey(q) >= median + 12);
    }

    private static int MedianKey(TonalChannel c)
    {
        var keys = c.Notes.Select(n => n.Key).OrderBy(k => k).ToList();
        return keys[keys.Count / 2];
    }

    /// <summary>Share of <paramref name="a"/>'s notes that <paramref name="b"/> also plays, <paramref name="delay"/> seconds earlier.</summary>
    private static double Copies(List<ExtractedNote> a, List<ExtractedNote> b, double delay, bool octaveOk, double together = TogetherSeconds)
    {
        if (a.Count == 0) return 0;
        int hit = 0, j = 0;
        foreach (var n in a)
        {
            double t = n.Start - delay;
            while (j < b.Count && b[j].Start < t - together) j++;
            for (int k = j; k < b.Count && b[k].Start <= t + together; k++)
            {
                int diff = n.Key - b[k].Key;
                if (diff == 0 || (octaveOk && diff % 12 == 0)) { hit++; break; }
            }
        }
        return hit / (double)a.Count;
    }

    /// <summary>
    /// Share of <paramref name="a"/>'s notes that pair off, in order, with notes of
    /// <paramref name="b"/> on the same key (or an octave off) at most <see cref="TrailSeconds"/>
    /// apart: the same line, one of them lagging by a drifting moment.
    /// </summary>
    private static double Trails(List<ExtractedNote> a, List<ExtractedNote> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        int hit = 0, j = 0;
        foreach (var n in a)
        {
            while (j < b.Count && b[j].Start < n.Start - TrailSeconds) j++;
            for (int k = j; k < b.Count && b[k].Start <= n.Start + TrailSeconds; k++)
                if ((n.Key - b[k].Key) % 12 == 0) { hit++; j = k + 1; break; }
        }
        return hit / (double)Math.Max(a.Count, b.Count);
    }

    /// <summary>The delay if <paramref name="a"/> is <paramref name="b"/> played again a fixed moment later (an echo).</summary>
    private static double? EchoDelay(List<ExtractedNote> a, List<ExtractedNote> b)
    {
        if (a.Count < 8 || b.Count < 8) return null;
        // Candidate delays: the gap from each of a's first notes to the latest earlier note of b with the same key.
        var votes = new Dictionary<int, int>();
        foreach (var n in a.Take(64))
        {
            foreach (var m in b)
            {
                double d = n.Start - m.Start;
                if (d < 0.03) break;
                if (d > 0.6) continue;
                if (m.Key == n.Key) { int ms = (int)Math.Round(d * 1000 / 4) * 4; votes[ms] = votes.GetValueOrDefault(ms) + 1; }
            }
        }
        if (votes.Count == 0) return null;
        double delay = votes.MaxBy(kv => kv.Value).Key / 1000.0;
        // The copy lands a driver tick early or late now and then (Super Street Fighter II's
        // "Balrog" echoes its lead 64 ms later, give or take 15 ms).
        return Copies(a, b, delay, octaveOk: false, together: EchoJitterSeconds) >= 0.85 ? delay : null;
    }

    /// <summary>Share of notes in the busier of two voices that start together with a note in the other.</summary>
    private static double Together(List<ExtractedNote> a, List<ExtractedNote> b)
    {
        var (x, y) = a.Count >= b.Count ? (a, b) : (b, a);
        if (x.Count == 0) return 0;
        int hit = 0, j = 0;
        foreach (var n in x)
        {
            while (j < y.Count && y[j].Start < n.Start - TogetherSeconds) j++;
            if (j < y.Count && Math.Abs(y[j].Start - n.Start) <= TogetherSeconds) hit++;
        }
        return hit / (double)x.Count;
    }

    /// <summary>One note per onset: the top voice's note, with the others' keys as its chord.</summary>
    private static List<ExtractedNote> MergeAsChords(List<TonalChannel> group)
    {
        var all = group.SelectMany(g => g.Notes).OrderBy(n => n.Start).ToList();
        var result = new List<ExtractedNote>();
        int i = 0;
        while (i < all.Count)
        {
            int j = i;
            while (j + 1 < all.Count && all[j + 1].Start - all[i].Start <= TogetherSeconds) j++;
            var chord = all.Skip(i).Take(j - i + 1).ToList();
            var top = chord.MaxBy(n => n.Key)!;
            var merged = new ExtractedNote { Start = chord.Min(n => n.Start), End = chord.Max(n => n.End), Key = top.Key, PeakVolume = chord.Max(n => n.PeakVolume) };
            merged.Points.AddRange(top.Points);
            var others = chord.Select(n => n.Key).Where(k => k != top.Key).Distinct().ToList();
            if (others.Count > 0) merged.ChordKeys = others;
            result.Add(merged);
            i = j + 1;
        }
        // A note ends where the next chord starts: the part stays one line of chords.
        for (int k = 0; k + 1 < result.Count; k++)
            if (result[k].End > result[k + 1].Start) result[k].End = result[k + 1].Start;
        return result;
    }
}
