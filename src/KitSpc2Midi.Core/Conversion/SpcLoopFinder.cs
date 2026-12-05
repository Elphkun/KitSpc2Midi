using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Core.Conversion;

/// <summary>
/// Finds where an SPC song loops. SNES drivers loop by jumping back in their song data, so
/// from the loop point on, the voices key on the same samples at the same pitches with the
/// same spacing, pass after pass. The search works on the key-ons: the loop is the shortest
/// repeat (in key-ons) whose repetition reaches furthest back from the end of the log.
/// </summary>
public static class SpcLoopFinder
{
    public const double MinLoopSeconds = 4;
    /// <summary>How long every voice must stay silent to count as the end of the song.</summary>
    public const double EndSilenceSeconds = 3;
    /// <summary>Spacing between key-ons may differ by this many ticks (1 ms each) between passes.</summary>
    private const int TimingSlack = 3;

    private readonly record struct Event(int Tick, int Voice, int Sample, int Pitch);

    public static LoopInfo Find(VoiceLog log)
    {
        var events = new List<Event>();
        for (int v = 0; v < 8; v++)
            foreach (var k in log.KeyOns[v]) events.Add(new Event(k.Tick, v, k.Sample, k.Pitch));
        events.Sort((a, b) => a.Tick != b.Tick ? a.Tick.CompareTo(b.Tick) : a.Voice.CompareTo(b.Voice));
        if (events.Count < 8) return LoopInfo.NotFound;

        // A song that stops: every voice silent for a few seconds after the last sound.
        int lastSound = LastSoundTick(log);
        if (lastSound < 0) return LoopInfo.NotFound;
        if ((log.Ticks - 1 - lastSound) * VoiceLog.TickSeconds >= EndSilenceSeconds)
            return new LoopInfo(LoopKind.Ends, 0, 0, (lastSound + 1) * VoiceLog.TickSeconds);

        int n = events.Count;
        // The last few key-ons may be cut off by the end of the log; leave them out.
        int last = n - 2;
        bool Match(int i, int d)
        {
            var a = events[i]; var b = events[i + d];
            if (a.Voice != b.Voice || a.Sample != b.Sample || a.Pitch != b.Pitch) return false;
            int gapA = events[i + 1].Tick - a.Tick, gapB = events[i + d + 1].Tick - b.Tick;
            return Math.Abs(gapA - gapB) <= TimingSlack;
        }

        int bestD = 0, bestStart = int.MaxValue;
        double minTicks = MinLoopSeconds / VoiceLog.TickSeconds;
        for (int d = 1; d <= n / 2; d++)
        {
            int i = last - d;
            if (i < 0) break;
            while (i >= 0 && Match(i, d)) i--;
            int start = i + 1;
            int cover = last - d - start + 1;        // key-ons that repeat
            if (cover < d) continue;                   // not even one whole pass repeats
            if (events[start + d].Tick - events[start].Tick < minTicks) continue;
            // Prefer the shorter loop unless a longer one reaches clearly further back.
            if (start < bestStart - 8) { bestD = d; bestStart = start; }
        }
        if (bestD == 0) return LoopInfo.NotFound;
        double s = events[bestStart].Tick * VoiceLog.TickSeconds;
        double len = (events[bestStart + bestD].Tick - events[bestStart].Tick) * VoiceLog.TickSeconds;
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
