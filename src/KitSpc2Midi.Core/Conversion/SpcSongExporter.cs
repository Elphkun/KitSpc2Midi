using KitSpc2Midi.Core.Notation;
using KitSpc2Midi.Core.SoundFont;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Core.Conversion;

/// <summary>Where a song lands between data fidelity and readability.</summary>
public enum DetailLevel { Readable, Balanced, Detailed, Custom }

/// <summary>Everything that decides what a conversion produces. Shared by the CLI and the GUI.</summary>
public sealed class ExportSettings
{
    /// <summary>How much of the song to play when no loop is looked for, or none is found.</summary>
    public double Seconds { get; set; } = 120;
    /// <summary>Look for where the song loops (or ends) and stop there instead of at <see cref="Seconds"/>.</summary>
    public bool DetectLoop { get; set; } = true;
    /// <summary>How many times the loop plays in the MIDI file (after the intro).</summary>
    public int MidiLoops { get; set; } = 2;
    /// <summary>Longest a song is played while looking for its loop.</summary>
    public const double SearchSeconds = 240;

    public ConversionOptions Midi { get; set; } = new();
    public Quantizer.Options Sheet { get; set; } = new() { Slips = false };
    public NotationOptions Notation { get; set; } = new();
    public ArrangeOptions Arrange { get; set; } = new();
    /// <summary>Staff layout per part name; parts not listed use Auto.</summary>
    public Dictionary<string, StaffMode> Staves { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Voices ("Voice 3", "Drums") or score parts to leave out of the score and the quantized MIDI.</summary>
    public HashSet<string> SheetExclude { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Lead the score and the quantized MIDI with the melody: first, named "Melody", f over an mp
    /// band. The SNES MIDI always keeps the chip's own order and levels.
    /// </summary>
    public bool LeadWithMelody { get; set; } = true;
    /// <summary>The part to lead with, by the arranger's name, instead of the one found (hand-picked).</summary>
    public string? MelodyPart { get; set; }
    /// <summary>
    /// The countermelody, by the arranger's name, instead of the one found (hand-picked); empty
    /// for none. Only with <see cref="LeadWithMelody"/>.
    /// </summary>
    public string? CountermelodyPart { get; set; }
    /// <summary>Skip songs shorter than this many seconds before they repeat or stop (0 = keep all).</summary>
    public double MinSeconds { get; set; }

    public bool WriteMidi { get; set; } = true;
    public bool WriteMusicXml { get; set; } = true;
    public bool WriteQuantizedMidi { get; set; } = true;
    public bool WritePartFiles { get; set; }
    public bool WriteSoundFont { get; set; }

    /// <summary>A copy that can be changed without touching this one (the staff and exclude lists are copied too).</summary>
    public ExportSettings Clone()
    {
        var c = (ExportSettings)MemberwiseClone();
        c.Staves = new(Staves, StringComparer.OrdinalIgnoreCase);
        c.SheetExclude = new(SheetExclude, StringComparer.OrdinalIgnoreCase);
        return c;
    }

    /// <summary>
    /// Set the score options for a level. Readable: fewest marks, arpeggios as the note they land
    /// on, voices merged into instrument parts. Balanced: the same parts, with grace notes, slides
    /// and arpeggio chords. Detailed: every voice its own part and every ornament written out.
    /// </summary>
    public void ApplyDetail(DetailLevel level)
    {
        if (level == DetailLevel.Custom) return;
        Notation = level switch
        {
            DetailLevel.Readable => NotationOptions.Readable,
            DetailLevel.Detailed => NotationOptions.Detailed,
            _ => NotationOptions.Balanced,
        };
        Arrange = level == DetailLevel.Detailed ? ArrangeOptions.Detailed : level == DetailLevel.Readable ? ArrangeOptions.Readable : ArrangeOptions.Balanced;
        Sheet = new Quantizer.Options
        {
            UnitFrames = Sheet.UnitFrames, UnitsPerQuarter = Sheet.UnitsPerQuarter, BeatsPerBar = Sheet.BeatsPerBar,
            BeatType = Sheet.BeatType, BarPhase = Sheet.BarPhase, Triplets = Sheet.Triplets, Swing = Sheet.Swing, Slips = Sheet.Slips, Realign = Sheet.Realign,
            Arpeggios = level == DetailLevel.Readable ? ArpeggioStyle.LastNote : ArpeggioStyle.Chord,
            Trills = level != DetailLevel.Detailed,
            // Loose timing where the notes sit loosely around the beat: Readable for any song that
            // doesn't sit squarely on its grid, Balanced only for clearly loose ones, Detailed never.
            TimingTolerance = level == DetailLevel.Detailed ? 0 : null,
            LooseBelowFit = level == DetailLevel.Readable ? Quantizer.ReadableLooseFit : Quantizer.LooseFit,
        };
    }
}

/// <summary>A song played and analysed: the raw notes, its loop, and the score made from them.</summary>
public sealed record SpcAnalysis(SpcFile File, SpcSong Song, LoopInfo Loop)
{
    /// <summary>The notes up to the MIDI's end.</summary>
    public SongNotes Notes { get; init; } = Song.Notes;
    public QSong Sheet { get; init; } = null!;
    public ArrangeReport Arrangement { get; init; } = new(new(), new());
    /// <summary>Where the MIDI and the preview stop, in seconds.</summary>
    public double MidiEnd { get; init; }
}

public static class SpcSongExporter
{
    public static string Title(SpcFile spc, string fallback) => spc.Title.Length > 0 ? spc.Title : fallback;

    /// <summary>Play a song and work out its notes, loop and score.</summary>
    public static SpcAnalysis Analyze(SpcFile spc, ExportSettings s)
    {
        // The tag is usually the intro and two passes; play a little past it so the second pass is whole.
        double seconds = s.DetectLoop ? Math.Max(ExportSettings.SearchSeconds, spc.PlaySeconds * 1.1 + 15) : s.Seconds;
        var log = SpcPlayer.Play(spc, seconds);
        var loop = s.DetectLoop ? SpcLoopFinder.Find(log, spc.PlaySeconds) : LoopInfo.NotFound;
        var song = new SpcMidiConverter(s.Midi).ExtractNotes(log);
        return Requantize(new SpcAnalysis(spc, song, loop), s);
    }

    /// <summary>Where playback stops: after the intro and N loops, just after the song ends, or at the fallback length.</summary>
    public static double PlayEnd(LoopInfo loop, int loops, double fallbackSeconds) => loop.Kind switch
    {
        LoopKind.Loops => loop.StartSeconds + Math.Max(1, loops) * loop.LengthSeconds,
        LoopKind.Ends => loop.EndSeconds + 0.5,
        _ => fallbackSeconds,
    };

    public static double? UniqueSeconds(LoopInfo loop) => loop.Kind switch
    {
        LoopKind.Loops => loop.StartSeconds + loop.LengthSeconds,
        LoopKind.Ends => loop.EndSeconds,
        _ => null,
    };

    public static bool IsShort(LoopInfo loop, double minSeconds) =>
        minSeconds > 0 && UniqueSeconds(loop) is double t && t < minSeconds;

    /// <summary>
    /// Work the notes out again from the already played song (no emulation), for when the
    /// instruments changed: a person picked one for a sample.
    /// </summary>
    public static SpcAnalysis Reextract(SpcAnalysis a, ExportSettings s) =>
        Requantize(a with { Song = new SpcMidiConverter(s.Midi).ExtractNotes(a.Song.Log) }, s);

    /// <summary>Make the score again from already extracted notes (fast: no emulation).</summary>
    public static SpcAnalysis Requantize(SpcAnalysis a, ExportSettings s)
    {
        double fallback = a.File.PlaySeconds > 0 && !s.DetectLoop ? s.Seconds : (a.File.PlaySeconds > 0 ? a.File.PlaySeconds : s.Seconds);
        double midiEnd = PlayEnd(a.Loop, s.MidiLoops, fallback);
        var notes = a.Song.Notes.Trim(Math.Max(midiEnd, PlayEnd(a.Loop, 2, fallback)));
        // Voices left out of the score by name ("Voice 3") go before arranging; parts by name after.
        var forSheet = notes;
        if (s.SheetExclude.Count > 0)
        {
            forSheet = new SongNotes { FrameRate = notes.FrameRate };
            forSheet.Tonal.AddRange(notes.Tonal.Where(t => !s.SheetExclude.Contains(t.Name)));
            forSheet.Drums.AddRange(notes.Drums.Where(d => !s.SheetExclude.Contains(d.Name)));
        }
        var (arranged, report) = Arranger.Arrange(a.Song, forSheet, s.Arrange);
        var q = Quantizer.Quantize(arranged, a.File.Title.Length > 0 ? a.File.Title : "SPC", a.File.Artist, s.Sheet);
        q.Parts.RemoveAll(p => s.SheetExclude.Contains(p.Name));
        RepeatMarks.Apply(q, a.Loop);
        if (s.LeadWithMelody) MelodyFinder.Apply(q, s.MelodyPart, s.CountermelodyPart);
        if (s.Arrange.HoldThroughEcho) EchoRing.Apply(q, a.Song.Log.Echo);
        foreach (var p in q.Parts)
            if (s.Staves.TryGetValue(p.Name, out var mode) || (p.SourceName != null && s.Staves.TryGetValue(p.SourceName, out mode))) p.Staff = mode;
        return a with { Notes = notes, Sheet = q, Arrangement = report, MidiEnd = midiEnd };
    }

    /// <summary>Write the chosen outputs. Returns the files written.</summary>
    /// <param name="stem">Output path without extension.</param>
    public static List<string> Export(SpcAnalysis a, string stem, ExportSettings s)
    {
        var written = new List<string>();
        string title = Title(a.File, Path.GetFileName(stem));
        var trimmed = a.Song with { Notes = a.Notes.Trim(a.MidiEnd) };
        if (s.WriteMidi)
        {
            new SpcMidiConverter(s.Midi).Convert(trimmed, title, stem + ".mid");
            written.Add(stem + ".mid");
        }
        if (s.WriteMusicXml)
        {
            MusicXmlWriter.Write(a.Sheet, stem + ".musicxml", s.Notation);
            written.Add(stem + ".musicxml");
        }
        if (s.WritePartFiles)
            foreach (var p in a.Sheet.Parts.Where(p => p.Notes.Count > 0))
            {
                string file = $"{stem} - {SafeFileName(p.Name)}.musicxml";
                MusicXmlWriter.Write(a.Sheet, file, s.Notation, only: p);
                written.Add(file);
            }
        if (s.WriteQuantizedMidi)
        {
            QuantizedMidi.Write(a.Sheet, stem + " (quantized).mid", s.Notation);
            written.Add(stem + " (quantized).mid");
        }
        if (s.WriteSoundFont)
        {
            SongSoundFont.Write(trimmed, title, stem + ".sf2", stem + " (snes).mid", s.Midi);
            written.Add(stem + ".sf2");
            written.Add(stem + " (snes).mid");
        }
        return written;
    }

    /// <summary>The parts of the score, by name.</summary>
    public static List<string> PartNames(SpcAnalysis a) => a.Sheet.Parts.Select(p => p.Name).ToList();

    public static string? TempoChanges(QSong q)
    {
        var g = q.Grid;
        if (!g.HasTempoChanges) return null;
        var parts = new List<string> { $"{g.BeatBpmAt(g.Sections[0].FromUnit):F0}" };
        foreach (var sec in g.Sections.Skip(1))
            parts.Add($"{g.BeatBpmAt(sec.FromUnit):F0} (bar {q.BarNumber(sec.FromUnit)})");
        return string.Join(" → ", parts);
    }

    public static StaffMode? ParseStaff(string text) => text.Replace(" ", "").Replace("-", "").ToLowerInvariant() switch
    {
        "auto" => StaffMode.Auto,
        "treble" => StaffMode.Treble,
        "treble8va" or "8va" => StaffMode.Treble8va,
        "bass" => StaffMode.Bass,
        "bass8vb" or "8vb" => StaffMode.Bass8vb,
        "grand" or "grandstaff" or "piano" => StaffMode.Grand,
        _ => null,
    };

    public static int? ParseKey(string text)
    {
        text = text.Trim();
        if (int.TryParse(text, out int key)) return key is >= 0 and <= 127 ? key : null;
        if (text.Length < 2) return null;
        int pc = char.ToUpperInvariant(text[0]) switch { 'C' => 0, 'D' => 2, 'E' => 4, 'F' => 5, 'G' => 7, 'A' => 9, 'B' => 11, _ => -1 };
        if (pc < 0) return null;
        int i = 1;
        for (; i < text.Length && text[i] is '#' or 'b'; i++) pc += text[i] == '#' ? 1 : -1;
        if (!int.TryParse(text[i..], out int octave)) return null;
        key = (octave + 1) * 12 + pc;
        return key is >= 0 and <= 127 ? key : null;
    }

    public static string SafeFileName(string name)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).ToHashSet();
        return new string(name.Select(c => bad.Contains(c) ? '-' : c).ToArray());
    }

    public static string KeyName(int fifths, bool minor)
    {
        string[] major = { "Cb", "Gb", "Db", "Ab", "Eb", "Bb", "F", "C", "G", "D", "A", "E", "B", "F#", "C#" };
        string[] minorNames = { "Ab", "Eb", "Bb", "F", "C", "G", "D", "A", "E", "B", "F#", "C#", "G#", "D#", "A#" };
        return minor ? minorNames[fifths + 7] + " minor" : major[fifths + 7] + " major";
    }
}
