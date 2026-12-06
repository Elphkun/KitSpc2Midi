using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Core.Conversion;

/// <summary>
/// Finds where an SPC song loops. SNES drivers loop by jumping back in their song data, so
/// from the loop point on, the same samples are keyed on at the same pitches with the same
/// spacing, pass after pass. The search works on the key-ons: for each candidate pass length P,
/// it walks back from the end of the log while every key-on has a twin (same sample, same key)
/// P later; the loop is the shortest P whose repetition reaches furthest back.
/// Matching by time rather than by position in the list makes it robust to a driver landing a
/// note a tick early or late, to chords whose key-ons come in a different order, and to drivers
/// that hand out voices as notes come (which voice plays a note is not compared).
/// </summary>
public static class SpcLoopFinder
{
    public const double MinLoopSeconds = 4;
    /// <summary>How long every voice must stay silent to count as the end of the song.</summary>
    public const double EndSilenceSeconds = 3;
    /// <summary>
    /// How far (ticks of 1 ms) a key-on may sit from where the previous pass puts it. Drivers run
    /// on a timer of their own, so the same note can land a driver tick early or late, and some
    /// (Samurai Shodown) carry a tempo remainder across the loop, so a pass drifts by ~35 ms.
    /// </summary>
    private const int TimingSlack = 40;
    /// <summary>Key-ons this close to the end of the log may be cut off; the search starts before them.</summary>
    private const double TailSeconds = 1;
    /// <summary>A longer loop wins over a shorter one only if it reaches back this much further (ticks).</summary>
    private const int ClearlyEarlier = 500;

    private readonly record struct Event(int Tick, int Sample, int Key);

    /// <summary>
    /// The loop of the song in <paramref name="log"/>. <paramref name="tagSeconds"/>, the length
    /// the file's tag gives (usually the intro and two passes; 0 if none), settles which of two
    /// readings to trust when they disagree.
    /// </summary>
    public static LoopInfo Find(VoiceLog log, double tagSeconds = 0)
    {
        // A song that stops: every voice silent for a few seconds after the last sound. Checked
        // before anything else, so short jingles with only a handful of key-ons are found too.
        int lastSound = LastSoundTick(log);
        if (lastSound < 0) return LoopInfo.NotFound;
        if ((log.Ticks - 1 - lastSound) * VoiceLog.TickSeconds >= EndSilenceSeconds)
            return new LoopInfo(LoopKind.Ends, 0, 0, (lastSound + 1) * VoiceLog.TickSeconds);

        var events = new List<Event>();
        for (int v = 0; v < 8; v++)
            foreach (var k in log.KeyOns[v])
                events.Add(new Event(k.Tick, k.Sample, k.Pitch <= 0 ? -999 : (int)Math.Round(48 * Math.Log2(k.Pitch / 4096.0))));
        events.Sort((a, b) => a.Tick.CompareTo(b.Tick));
        if (events.Count < 8) return LoopInfo.NotFound;

        var found = Search(log, events);
        // A sound with no pitch of its own (a hi-hat, a snare) is the same sound at any rate, and
        // some drivers vary it from pass to pass (DK Island Swing's pedal hi-hat): matched by its
        // timing alone, the song repeats from clearly earlier, or at all. But the pitch a drum is
        // played at can be all that tells two halves of a pass apart (Ryuuko no Ken's short
        // loops): a shorter pass this way stands only if the tag agrees with it clearly better.
        var unpitched = log.Samples.All.Where(s => s.BaseKey == null || s.Clarity < UnpitchedClarity).Select(s => s.Index).ToHashSet();
        if (unpitched.Count > 0)
        {
            var timed = Search(log, events.Select(e => unpitched.Contains(e.Sample) ? e with { Key = WildKey } : e).ToList());
            if (timed.Kind == LoopKind.Loops
                && (found.Kind != LoopKind.Loops
                    || Math.Abs(timed.LengthSeconds - found.LengthSeconds) <= 2 * TimingSlack * VoiceLog.TickSeconds
                        && found.StartSeconds - timed.StartSeconds >= ClearlyEarlier * VoiceLog.TickSeconds
                    || TagMiss(timed, tagSeconds) < Math.Min(TagMiss(found, tagSeconds) / 2, TagMiss(found, tagSeconds) - 1)))
                found = timed;
        }
        // A drum track that loops at a length of its own (Mega Man X's "Get a Weapon": the hi-hat
        // pattern is a few beats longer than the tune's) only lines up with the rest after many
        // passes, so the whole song repeats only after minutes. When the tag says the song is much
        // shorter, the tune's own loop, found without the drums, stands if it fits the tag.
        if (found.Kind == LoopKind.Loops && unpitched.Count > 0 && tagSeconds > 0
            && found.StartSeconds + 2 * found.LengthSeconds > DrumPhaseTagRatio * tagSeconds)
        {
            var tonal = events.Where(e => !unpitched.Contains(e.Sample)).ToList();
            if (tonal.Count >= 8 && tonal.Count * 2 >= events.Count)
            {
                var tune = Search(log, tonal);
                if (tune.Kind == LoopKind.Loops && tune.LengthSeconds < found.LengthSeconds / 2
                    && TagMiss(tune, tagSeconds) <= Math.Max(DrumPhaseTagSlack, tagSeconds * 0.1))
                    found = tune;
            }
        }
        if (found.Kind != LoopKind.None) return WithPhrase(found, log);
        // Some drivers key a sound on at a random pitch every time (Battle Cars' engine noise),
        // so it never meets its twin and no pass repeats. Only if nothing was found: match those
        // sounds by their timing alone, and ask for more of the song to repeat.
        var wild = ErraticSamples(events);
        if (wild.Count == 0) return found;
        var loose = events.Select(e => wild.Contains(e.Sample) ? e with { Key = WildKey } : e).ToList();
        var looseFound = Search(log, loose, passes: LoosePasses);
        // A loop that only starts near the end of the log is a stray pattern after the song
        // (Doom's "Nobody Told Me About id"), not the song's loop.
        return looseFound.Kind == LoopKind.Loops && looseFound.StartSeconds > log.Ticks * VoiceLog.TickSeconds / 2 ? found : WithPhrase(looseFound, log);
    }

    /// <summary>Share of a pass within which a voice coming in marks where the loop starts as music.</summary>
    private const double PhraseWindow = 0.25;

    /// <summary>
    /// Where the loop starts as music. The search finds the earliest point the sound repeats
    /// from, which is often inside the intro's last phrase: each pass ends with what led into the
    /// loop the first time. A loop point where a voice plays for the first time is a section
    /// starting (Gogo: the strings and brass come in with the loop); one where only the intro's
    /// voices go on is not, and the passage the song goes back to starts where the next voice
    /// first comes in, if one does early in the pass (Magus: the flute, 6 s on).
    /// </summary>
    private static LoopInfo WithPhrase(LoopInfo loop, VoiceLog log)
    {
        if (loop.Kind != LoopKind.Loops) return loop;
        int start = (int)Math.Round(loop.StartSeconds / VoiceLog.TickSeconds);
        int window = (int)(loop.LengthSeconds * PhraseWindow / VoiceLog.TickSeconds);
        var firsts = Enumerable.Range(0, 8).Where(v => log.KeyOns[v].Count > 0).Select(v => log.KeyOns[v][0].Tick).ToList();
        double phrase = loop.StartSeconds;
        if (!firsts.Any(t => Math.Abs(t - start) <= TimingSlack))
        {
            // What plays from the loop point to there is the intro's lead-in, heard again at the
            // end of each pass, so it can't be longer than the intro: a song that loops from its
            // first second (Syoh) has no lead-in, however late a voice comes in.
            window = Math.Min(window, start);
            var next = firsts.Where(t => t > start + TimingSlack && t < start + window).DefaultIfEmpty(-1).Min();
            if (next > 0) phrase = next * VoiceLog.TickSeconds;
        }
        return loop with { PhraseSeconds = phrase };
    }

    /// <summary>How far the intro and two passes fall from the tagged length (seconds); infinite without a tag.</summary>
    private static double TagMiss(LoopInfo loop, double tagSeconds) =>
        tagSeconds > 0 ? Math.Abs(loop.StartSeconds + 2 * loop.LengthSeconds - tagSeconds) : double.PositiveInfinity;

    /// <summary>A loop whose intro and two passes run this many times past the tag is checked for drums looping on their own.</summary>
    private const double DrumPhaseTagRatio = 2;
    /// <summary>How close (seconds) the tune's loop must bring the intro and two passes to the tag.</summary>
    private const double DrumPhaseTagSlack = 3;

    private const int WildKey = int.MinValue;
    /// <summary>Under this pitch clarity a sample is noise: its rate isn't a note.</summary>
    private const double UnpitchedClarity = 0.7;
    /// <summary>Whole passes that must repeat when some sounds are matched by timing alone.</summary>
    private const double LoosePasses = 1.2;

    /// <summary>
    /// Samples keyed on at many pitches, none of them often: at least 16 key-ons on 12 or more
    /// pitches (in quarter tones), the most common under a quarter of them. A drum or a bass
    /// line is never one; a sound that starts partway through a slide is.
    /// </summary>
    private static HashSet<int> ErraticSamples(List<Event> events) =>
        events.GroupBy(e => e.Sample)
            .Where(g => g.Count() >= 16 && g.Select(e => e.Key).Distinct().Count() >= 12
                && g.GroupBy(e => e.Key).Max(k => k.Count()) * 4 < g.Count())
            .Select(g => g.Key).ToHashSet();

    private static LoopInfo Search(VoiceLog log, List<Event> events, double passes = 1)
    {
        // Where each (sample, key) is keyed on, for finding a key-on's twin one pass later.
        var at = events.GroupBy(e => (e.Sample, e.Key)).ToDictionary(g => g.Key, g => g.Select(e => e.Tick).ToArray());
        bool HasTwin(Event e, int period)
        {
            var ticks = at[(e.Sample, e.Key)];
            int i = Array.BinarySearch(ticks, e.Tick + period - TimingSlack);
            if (i < 0) i = ~i;
            return i < ticks.Length && ticks[i] <= e.Tick + period + TimingSlack;
        }

        // The last key-ons may be cut off by the end of the log; leave them out.
        int tailTick = log.Ticks - (int)(TailSeconds / VoiceLog.TickSeconds);
        int last = events.Count - 1;
        while (last > 0 && events[last].Tick >= tailTick) last--;
        if (last < 8) return LoopInfo.NotFound;

        int minTicks = (int)(MinLoopSeconds / VoiceLog.TickSeconds);
        int bestPeriod = 0, bestStart = int.MaxValue;
        var tried = new List<int>();
        // Candidate pass lengths: from one of the last key-ons back to an earlier one of the same
        // sound. Several anchors, since the very last key-on may be one whose pitch never repeats
        // (a random or swept effect, Battle Cars). Shortest first: a longer loop must reach
        // clearly further back to win.
        var anchors = new List<int>();
        for (int a = last; a >= 0 && anchors.Count < 6 && last - a < 64; a--)
            if (!anchors.Any(x => events[x].Sample == events[a].Sample && events[x].Key == events[a].Key)) anchors.Add(a);
        var candidates = new List<int>();
        foreach (int a in anchors)
            for (int b = a - 1; b >= 0; b--)
            {
                if (events[b].Sample != events[a].Sample || events[b].Key != events[a].Key) continue;
                int period = events[a].Tick - events[b].Tick;
                if (period < minTicks) continue;
                if ((1 + passes) * period > events[last].Tick) break; // no room for the passes to repeat
                candidates.Add(period);
            }
        foreach (int period in candidates.OrderBy(p => p))
        {
            if (tried.Any(p => Math.Abs(p - period) <= TimingSlack)) continue;
            tried.Add(period);

            // Walk back from the last key-on that has room for a twin.
            int i = last;
            while (i >= 0 && events[i].Tick + period > events[last].Tick + TimingSlack) i--;
            int lastChecked = i;
            if (lastChecked < 0) continue;
            int first = lastChecked;
            while (first >= 0 && HasTwin(events[first], period)) first--;
            first++;
            if (first > lastChecked) continue;
            int start = events[first].Tick;
            // The other way round too: every key-on in the later passes must have a twin one pass
            // earlier. Otherwise an intro that plays only some of the loop's notes (drums alone,
            // say) would count as part of the loop.
            int j = last;
            while (j >= 0 && events[j].Tick - period >= start - TimingSlack && HasTwin(events[j], -period)) j--;
            if (j >= 0 && events[j].Tick - period >= start - TimingSlack)
            {
                int bound = events[j].Tick - period + TimingSlack + 1;
                int k = first;
                while (k <= lastChecked && events[k].Tick < bound) k++;
                if (k > lastChecked) continue;
                start = events[k].Tick;
            }
            if (events[lastChecked].Tick - start < passes * period - TimingSlack) continue; // not enough of the song repeats
            if (start < bestStart - ClearlyEarlier) { bestPeriod = period; bestStart = start; }
        }
        if (bestPeriod == 0) return LoopInfo.NotFound;
        double s = bestStart * VoiceLog.TickSeconds;
        double len = bestPeriod * VoiceLog.TickSeconds;
        return new LoopInfo(LoopKind.Loops, s, len, s + len);
    }

    private static int LastSoundTick(VoiceLog log)
    {
        double max = 0;
        for (int v = 0; v < 8; v++) foreach (var st in log.States[v]) max = Math.Max(max, st.Level);
        if (max <= 0) return -1;
        for (int t = log.Ticks - 1; t >= 0; t--)
            for (int v = 0; v < 8; v++)
                if (log.States[v][t].Level > 0.01 * max) return t;
        return -1;
    }
}
