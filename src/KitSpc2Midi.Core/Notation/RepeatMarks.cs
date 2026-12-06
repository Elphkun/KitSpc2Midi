using KitSpc2Midi.Core.Conversion;

namespace KitSpc2Midi.Core.Notation;

/// <summary>
/// Writes a looping song once: the intro, then the loop between repeat signs. NES songs loop
/// forever, so the score shows one pass and a repeat instead of the same music again.
/// </summary>
public static class RepeatMarks
{
    /// <summary>Mark the loop (or the end) in a quantized song and drop the music after it.</summary>
    public static void Apply(QSong q, LoopInfo loop)
    {
        var g = q.Grid;
        int upb = g.UnitsPerBar;
        if (loop.Kind == LoopKind.Ends)
        {
            int lastEnd = q.Parts.SelectMany(p => p.Notes).Select(n => n.End).DefaultIfEmpty(0).Max();
            int endU = q.UnitAt(loop.EndSeconds);
            q.EndUnit = Math.Min(lastEnd, endU + g.StepAt(endU));
            q.FinalBarline = true;
            Cut(q, q.EndUnit.Value);
            return;
        }
        if (loop.Kind != LoopKind.Loops) return;

        int startU = q.UnitAt(loop.StartSeconds);
        int loopUnits = q.UnitAt(loop.StartSeconds + loop.LengthSeconds) - startU;
        if (loopUnits <= 0) return;

        // The music repeats from startU on, so any stretch of loopUnits after it is one pass.
        // Start it on the bar line nearest where the passage the song goes back to begins (no
        // earlier than startU), so it sits between repeat signs where a player would put them.
        int s = RepeatBar(q, loop, startU);
        int barsInLoop = (int)Math.Round(loopUnits / (double)upb);
        if (barsInLoop >= 1 && Math.Abs(barsInLoop * upb - loopUnits) <= g.StraightStep)
        {
            q.RepeatStartUnit = s;
            q.RepeatEndUnit = s + barsInLoop * upb;
            q.EndUnit = q.RepeatEndUnit;
            TieAcross(q, Cut(q, q.EndUnit.Value));
            return;
        }

        // The loop isn't a whole number of bars: the song has an odd bar somewhere (a 2/4 or
        // 7/8 bar the grid can't show). Keep the repeat and make the last bar short, with its
        // own time signature, so the music before it stays on its bar lines.
        if (loopUnits >= upb)
        {
            q.RepeatStartUnit = s;
            q.RepeatEndUnit = s + loopUnits;
            q.EndUnit = q.RepeatEndUnit;
            TieAcross(q, Cut(q, q.EndUnit.Value));
            return;
        }

        // A loop shorter than a bar: write one pass and say where it goes back to.
        q.EndUnit = startU + loopUnits;
        int barNo = q.BarNumber(startU);
        int beat = (startU - g.BarStartAtOrBefore(startU)) / g.UnitsPerBeat + 1;
        q.EndText = beat == 1 ? $"Loops back to bar {barNo}" : $"Loops back to bar {barNo}, beat {beat}";
        Cut(q, q.EndUnit.Value);
    }

    /// <summary>
    /// The bar line the repeat starts on: the one nearest the start of the loop's passage
    /// (<see cref="LoopInfo.PhraseSeconds"/>), but not before <paramref name="startU"/>, where the
    /// sound starts repeating.
    /// </summary>
    private static int RepeatBar(QSong q, LoopInfo loop, int startU)
    {
        var g = q.Grid;
        int phraseU = Math.Max(startU, loop.PhraseSeconds > loop.StartSeconds ? q.UnitAt(loop.PhraseSeconds) : startU);
        int before = g.BarStartAtOrBefore(phraseU), after = before == phraseU ? before : before + g.UnitsPerBar;
        if (before == phraseU) return phraseU;
        return before >= startU && phraseU - before <= after - phraseU ? before : after;
    }

    /// <summary>
    /// When the score ends partway through a bar (a loop that isn't whole bars), the length of
    /// that last bar as a time signature, e.g. (7, 8). Null when the last bar is full.
    /// </summary>
    public static (int Beats, int BeatType, int Units)? ShortLastBar(QSong q)
    {
        if (q.EndUnit is not int end || q.RepeatEndUnit != end) return null;
        var g = q.Grid;
        int r = ((end - g.BarPhase) % g.UnitsPerBar + g.UnitsPerBar) % g.UnitsPerBar;
        if (r == 0) return null;
        foreach (int d in new[] { 4, 8, 16, 32, 64 })
            if (r * d % (4 * g.UnitsPerQuarter) == 0) return (r * d / (4 * g.UnitsPerQuarter), d, r);
        return null;
    }

    /// <summary>Drop the music from <paramref name="end"/> on. Returns the notes it shortened, by part.</summary>
    private static List<(QPart Part, QNote Note)> Cut(QSong q, int end)
    {
        var held = new List<(QPart, QNote)>();
        foreach (var p in q.Parts)
        {
            p.Notes.RemoveAll(n => n.Start >= end);
            foreach (var n in p.Notes)
                if (n.End > end) { n.Length = end - n.Start; held.Add((p, n)); }
        }
        return held;
    }

    /// <summary>
    /// A note still sounding at the end-repeat bar line goes on into the next pass: tie it over
    /// the bar line into the same key at the start of the loop (the "tie into the repeat"), so a
    /// player holds it instead of striking it again. A key the loop's first bar has no note of
    /// is left to ring. A note held into the loop's first bar from before it (the first pass)
    /// is already tied over that bar line like any other.
    /// </summary>
    private static void TieAcross(QSong q, List<(QPart Part, QNote Note)> held)
    {
        if (q.RepeatStartUnit is not int start) return;
        foreach (var (p, n) in held)
        {
            if (p.IsDrums) continue;
            var at = p.Notes.Where(m => m.Start <= start && m.End > start).ToList();
            foreach (int k in n.Keys)
            {
                var m = at.FirstOrDefault(m => m.Keys.Contains(k));
                if (m == null) { n.LetRing.Add(k); continue; }
                n.TieOut.Add(k);
                if (m.Start == start) m.TieIn.Add(k);
            }
        }
    }
}
