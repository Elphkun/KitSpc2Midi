namespace KitSpc2Midi.Core.Conversion;

// Shared note types, taken unchanged from KitsuNeSF2Midi so its notation code works as is.

/// <summary>A point inside a note: how far off the note's key it is, and how loud.</summary>
public readonly record struct NotePoint(double Seconds, double Pitch, int Volume);

/// <summary>A note found in a channel, with the pitch and volume detail inside it.</summary>
public sealed class ExtractedNote
{
    public required double Start { get; init; }
    public double End { get; set; }
    /// <summary>The MIDI key the note is written as.</summary>
    public int Key { get; set; }
    /// <summary>Loudest volume reached (0-15).</summary>
    public int PeakVolume { get; set; }
    /// <summary>Pitch and volume over the note's life (pitch in fractional MIDI semitones).</summary>
    public List<NotePoint> Points { get; } = new();
    /// <summary>Other keys sounding with this one as a chord (set when voices are merged into one part).</summary>
    public List<int>? ChordKeys { get; set; }
}

/// <summary>A drum hit (noise or DPCM).</summary>
public readonly record struct DrumHit(double Start, double End, int Key, int Velocity);

/// <summary>What one channel produced, for summaries and later processing.</summary>
public sealed record ChannelResult(string Name, int NoteCount);

public sealed record TonalChannel(string Name, int MidiChannel, int Program, List<ExtractedNote> Notes)
{
    /// <summary>The sound chip voice that plays it (its MIDI channel, unless the arranger split the voice).</summary>
    public int Voice { get; init; } = MidiChannel;
}
public sealed record DrumChannel(string Name, List<DrumHit> Hits, int DistinctSounds);

/// <summary>All the notes found in a song, channel by channel.</summary>
public sealed class SongNotes
{
    /// <summary>The time scale the beat finder works in for SPC songs (see SpcMidiConverter).</summary>
    public const double VirtualFrameRate = 60;
    public double FrameRate { get; init; }
    public List<TonalChannel> Tonal { get; } = new();
    public List<DrumChannel> Drums { get; } = new();

    /// <summary>The same song cut off at <paramref name="end"/> seconds.</summary>
    public SongNotes Trim(double end)
    {
        var t = new SongNotes { FrameRate = FrameRate };
        foreach (var ch in Tonal)
        {
            var notes = new List<ExtractedNote>();
            foreach (var n in ch.Notes.Where(n => n.Start < end))
            {
                if (n.End <= end) { notes.Add(n); continue; }
                var cut = new ExtractedNote { Start = n.Start, End = end, Key = n.Key, PeakVolume = n.PeakVolume };
                cut.Points.AddRange(n.Points.Where(p => p.Seconds < end));
                notes.Add(cut);
            }
            t.Tonal.Add(ch with { Notes = notes });
        }
        foreach (var d in Drums)
        {
            var hits = d.Hits.Where(h => h.Start < end).Select(h => h.End > end ? h with { End = end } : h).ToList();
            t.Drums.Add(d with { Hits = hits });
        }
        return t;
    }
}

/// <summary>How a song's playback is shaped: it loops, it ends, or neither was found.</summary>
public enum LoopKind { None, Loops, Ends }

/// <param name="Kind">What was found.</param>
/// <param name="StartSeconds">Where the looping part starts (Loops), or 0.</param>
/// <param name="LengthSeconds">Length of one pass of the loop (Loops), or 0.</param>
/// <param name="EndSeconds">Where the song falls silent for good (Ends), or the end of one pass of the loop.</param>
public sealed record LoopInfo(LoopKind Kind, double StartSeconds, double LengthSeconds, double EndSeconds)
{
    public static readonly LoopInfo NotFound = new(LoopKind.None, 0, 0, 0);

    /// <summary>
    /// Where the loop starts as music: the start of the passage the song goes back to. The sound
    /// repeats from <see cref="StartSeconds"/> on, but when the end of each pass plays what led
    /// into it the first time, that is the earliest point; the score repeats from here instead
    /// (Chrono Trigger's "Battle with Magus": from where the flute comes in, not four bars sooner).
    /// </summary>
    public double PhraseSeconds { get; init; }

    public override string ToString() => Kind switch
    {
        LoopKind.Loops => $"loops: intro {StartSeconds:F1} s, loop {LengthSeconds:F1} s",
        LoopKind.Ends => $"ends at {EndSeconds:F1} s",
        _ => "no loop found",
    };
}
