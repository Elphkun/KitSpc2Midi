namespace KitSpc2Midi.Core.Notation;

/// <summary>
/// Keeps the beat where the music puts it when a song drifts by whole grid steps.
/// SNES drivers often hold a note a step longer than written (a fermata, or a tempo value
/// that rounds up), and from then on every note sits one sixteenth late against the grid:
/// the bass lands on the "e" of each beat and the bar lines end up in the wrong place.
/// This finds where the main beat moves and takes the extra steps out (or puts the missing
/// ones in) at that point, so the rest of the song lines up with the beat again.
/// </summary>
public static class BeatRealign
{
    /// <summary>A change of the unit numbering: units at or after <c>At</c> (original numbering) move by <c>Delta</c>.</summary>
    public readonly record struct Shift(int At, int Delta);

    /// <summary>How many beats' worth of evidence a change of beat has to win by.</summary>
    public const double SwitchCost = 6;

    /// <summary>
    /// How much more weight the best place in the quarter must hold than an even spread
    /// (1 = every place alike) for the song to have a beat worth keeping.
    /// </summary>
    public const double MinBeatFocus = 1.3;

    /// <summary>Find where the beat moves and renumber the notes so it stays put. Returns the shifts made.</summary>
    public static List<Shift> Apply(List<QPart> parts, int upq)
    {
        var shifts = Find(parts, upq);
        if (shifts.Count == 0) return shifts;
        foreach (var p in parts)
        {
            foreach (var n in p.Notes)
            {
                int s = Map(shifts, n.Start), e = Map(shifts, n.End);
                n.Start = s;
                n.Length = Math.Max(1, e - s);
            }
            p.Notes.Sort((a, b) => a.Start.CompareTo(b.Start));
            // Notes squeezed together by a cut can overlap; trim each to the next start.
            for (int i = 0; i + 1 < p.Notes.Count; i++)
                if (p.Notes[i].End > p.Notes[i + 1].Start && p.Notes[i + 1].Start > p.Notes[i].Start)
                    p.Notes[i].Length = p.Notes[i + 1].Start - p.Notes[i].Start;
            // Two notes pushed onto one start become a chord.
            for (int i = p.Notes.Count - 1; i > 0; i--)
                if (p.Notes[i].Start == p.Notes[i - 1].Start)
                {
                    foreach (int k in p.Notes[i].Keys) if (!p.Notes[i - 1].Keys.Contains(k)) p.Notes[i - 1].Keys.Add(k);
                    p.Notes[i - 1].Length = Math.Max(p.Notes[i - 1].Length, p.Notes[i].Length);
                    p.Notes.RemoveAt(i);
                }
        }
        return shifts;
    }

    /// <summary>Where an original unit moves to.</summary>
    public static int Map(IReadOnlyList<Shift> shifts, int unit)
    {
        int moved = unit;
        foreach (var s in shifts)
        {
            if (unit >= s.At) moved += s.Delta;
            else if (s.Delta < 0 && unit > s.At + s.Delta) moved += s.At + s.Delta - unit; // inside a cut stretch
        }
        return moved;
    }

    /// <summary>The original unit a written unit came from (the inverse of <see cref="Map"/>).</summary>
    public static int Unmap(IReadOnlyList<Shift> shifts, int written)
    {
        int unit = written;
        foreach (var s in shifts.OrderBy(s => s.At))
        {
            if (Map(shifts, s.At) > written) break;
            unit -= s.Delta;
        }
        return unit;
    }

    /// <summary>The changes of beat, from the onsets of notes a beat long or more (runs of short notes fit any beat).</summary>
    public static List<Shift> Find(List<QPart> parts, int upq)
    {
        var shifts = new List<Shift>();
        if (upq < 2) return shifts;
        var onsets = new List<(int Unit, double W)>();
        foreach (var p in parts)
        {
            if (p.IsDrums)
            {
                // Drums keep the beat through syncopation, so they count fully.
                foreach (var n in p.Notes) onsets.Add((n.Start, upq));
                continue;
            }
            bool bass = p.Notes.Count > 0 && p.Notes.Count(n => n.Keys.Min() < 48) * 2 > p.Notes.Count;
            foreach (var n in p.Notes)
                if (n.Length >= upq / 2)
                    onsets.Add((n.Start, Math.Min(n.Length, upq * 2) * (bass ? 1.5 : 1.0)));
        }
        if (onsets.Count < 16) return shifts;
        onsets.Sort((a, b) => a.Unit.CompareTo(b.Unit));
        // There must be a beat to keep: one place in the quarter where the weight lands. In a
        // shuffle written in sixteenths (Gogo: the beat is three steps, the grid's quarter four)
        // the onsets fall on every place alike, and "keeping the beat" moves notes at random.
        double onBeat = Enumerable.Range(0, upq).Max(ph => onsets.Where(o => ((o.Unit - ph) % upq + upq) % upq == 0).Sum(o => o.W));
        if (onBeat * upq < MinBeatFocus * onsets.Sum(o => o.W)) return shifts;

        // Score every beat for each phase, then pick the phase path with the fewest changes (Viterbi).
        int first = onsets[0].Unit / upq, last = onsets[^1].Unit / upq;
        int beats = last - first + 1;
        var score = new double[beats, upq];
        double total = 0;
        foreach (var (u, w) in onsets)
        {
            int b = u / upq - first;
            for (int ph = 0; ph < upq; ph++)
            {
                int pos = ((u - ph) % upq + upq) % upq;
                score[b, ph] += pos == 0 ? w : upq % 2 == 0 && pos == upq / 2 ? 0 : -w;
            }
            total += w;
        }
        double cost = SwitchCost * total / Math.Max(1, beats);

        var best = new double[upq];
        var from = new int[beats, upq];
        for (int ph = 0; ph < upq; ph++) best[ph] = score[0, ph];
        for (int b = 1; b < beats; b++)
        {
            var next = new double[upq];
            for (int ph = 0; ph < upq; ph++)
            {
                int arg = ph; double v = best[ph];
                for (int q = 0; q < upq; q++)
                    if (q != ph && best[q] - cost > v) { v = best[q] - cost; arg = q; }
                next[ph] = v + score[b, ph];
                from[b, ph] = arg;
            }
            best = next;
        }
        var path = new int[beats];
        path[^1] = Enumerable.Range(0, upq).MaxBy(ph => best[ph]);
        for (int b = beats - 1; b > 0; b--) path[b - 1] = from[b, path[b]];

        for (int b = 1; b < beats; b++)
        {
            if (path[b] == path[b - 1]) continue;
            int oldPh = path[b - 1], newPh = path[b];
            int d = ((newPh - oldPh) % upq + upq) % upq;
            // The change happens at the first strong onset on the new beat.
            int beatStart = (b + first) * upq;
            int at = onsets.Where(o => o.Unit >= beatStart - upq && ((o.Unit - newPh) % upq + upq) % upq == 0
                                       && ((o.Unit - oldPh) % upq + upq) % upq != 0)
                           .Select(o => o.Unit).DefaultIfEmpty(beatStart + newPh).First();
            shifts.Add(new Shift(at, d <= upq / 2 ? -d : upq - d));
        }
        return shifts;
    }
}
