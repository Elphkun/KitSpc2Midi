using KitSpc2Midi.Core.Notation;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Core.Conversion;

/// <summary>
/// Holds written notes for as long as the echo keeps them sounding. SNES drivers often cut a
/// note short and let the DSP echo carry it: Traverse's "A Snowy Mountain" stabs a high note for
/// 0.15 s and its echo (75 % feedback at nearly the main volume) rings on for half a second into
/// the next chord, so it is heard, and should be read, as held. This works on the finished score,
/// so the beat, the meter and the parts are found from the notes as played; the as-played MIDI
/// keeps the chip's own lengths.
/// </summary>
public static class EchoRing
{
    /// <summary>
    /// A gap left after the ring at most this long (seconds), and no longer than the ring itself,
    /// is filled: the note is held to the next one.
    /// </summary>
    public const double FillGap = 0.3;
    /// <summary>A ring shorter than this (seconds) is a touch of room, not a held note.</summary>
    public const double MinRing = 0.15;

    /// <summary>
    /// Lengthen each note of a part whose voice feeds the echo by the echo's ring: to the part's
    /// next note when the ring nearly reaches it, else by the ring. Returns how many notes grew.
    /// </summary>
    public static int Apply(QSong q, EchoTimeline echo)
    {
        int lengthened = 0;
        foreach (var p in q.Parts.Where(p => !p.IsDrums && (p.Voice >= 0 ? p.Voice : p.MidiChannel) is >= 0 and < 8))
        {
            var notes = p.Notes.OrderBy(n => n.Start).ToList();
            for (int i = 0; i < notes.Count; i++)
            {
                var n = notes[i];
                // Never past the next note, the repeat sign or the written end.
                int limit = i + 1 < notes.Count ? notes[i + 1].Start : int.MaxValue;
                foreach (var stop in new[] { q.RepeatEndUnit, q.EndUnit })
                    if (stop is int s && n.Start < s) limit = Math.Min(limit, s);
                if (limit == int.MaxValue || limit <= n.End) continue;
                double endSeconds = q.SecondsAt(n.End);
                double ring = echo.RingSeconds(p.Voice >= 0 ? p.Voice : p.MidiChannel, (int)(endSeconds / VoiceLog.TickSeconds));
                if (ring < MinRing) continue;
                double rest = q.SecondsAt(limit) - endSeconds - ring;
                int end = rest <= Math.Min(FillGap, ring) ? limit : Math.Min(limit, q.UnitAt(endSeconds + ring));
                if (end <= n.End) continue;
                n.Length = end - n.Start;
                lengthened++;
            }
        }
        return lengthened;
    }
}
