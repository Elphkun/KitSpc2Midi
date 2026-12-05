using KitSpc2Midi.Core.Midi;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Core.Conversion;

public sealed class ConversionOptions
{
    /// <summary>Write vibrato and slides as pitch bend. Off = every note sits exactly on its key.</summary>
    public bool PitchBend { get; init; } = true;
    /// <summary>Pitch bend range in semitones (sent to each channel as RPN 0).</summary>
    public int BendRange { get; init; } = 24;
    /// <summary>Write volume changes inside a note (envelopes, fades) as CC11 expression.</summary>
    public bool Expression { get; init; } = true;
    /// <summary>Tempo written to the file. Until tempo detection exists (step 3) this only sets the grid notation software shows.</summary>
    public double Bpm { get; init; } = 120;
    public int TicksPerQuarter { get; init; } = 480;
    /// <summary>General MIDI program for every voice until instrument detection exists (step 2). 0 = Acoustic Grand Piano.</summary>
    public int Program { get; init; } = 0;
    /// <summary>Write a text event in a voice's track wherever it changes sample, e.g. "Sample 0A".</summary>
    public bool SampleMarkers { get; init; } = true;
    /// <summary>Voices (by name, e.g. "Voice 2") to leave out of the MIDI file.</summary>
    public IReadOnlySet<string> ExcludeChannels { get; init; } = new HashSet<string>();
    public ExtractionOptions Extraction { get; init; } = new();
}

/// <summary>A song's notes plus what was learned about its samples along the way.</summary>
public sealed record SpcSong(SongNotes Notes, List<VoiceNotes> Voices, Dictionary<int, SampleTuning> Tunings, VoiceLog Log);

/// <summary>Converts an SPC's voice log to a Standard MIDI File, one track per voice.</summary>
public sealed class SpcMidiConverter
{
    private readonly ConversionOptions _o;
    public SpcMidiConverter(ConversionOptions? options = null) => _o = options ?? new ConversionOptions();

    public static string VoiceName(int v) => $"Voice {v + 1}";

    /// <summary>Find the notes in every voice, before any MIDI is written.</summary>
    public SpcSong ExtractNotes(VoiceLog log)
    {
        var extractor = new SpcNoteExtractor(_o.Extraction);
        var tunings = extractor.Tune(log);
        var voices = extractor.Extract(log, tunings);
        // The notation code counts time in driver frames; 1 ms ticks keep every timing it sees exact.
        var song = new SongNotes { FrameRate = 1 / VoiceLog.TickSeconds };
        foreach (var vn in voices)
        {
            if (vn.Notes.Count == 0) continue;
            if (vn.Noise)
            {
                var hits = vn.Notes.Select(n => new DrumHit(n.Start, n.End, NoiseKey(n), n.PeakVolume)).ToList();
                song.Drums.Add(new DrumChannel(VoiceName(vn.Voice), hits, hits.Select(h => h.Key).Distinct().Count()));
            }
            else
            {
                song.Tonal.Add(new TonalChannel(VoiceName(vn.Voice), vn.Voice, _o.Program, vn.Notes));
            }
        }
        return new SpcSong(song, voices, tunings, log);
    }

    // Noise has no pitch; its rate sets how bright it sounds. Short bursts read as hats, longer as snares.
    private static int NoiseKey(ExtractedNote n) => n.End - n.Start < 0.08 ? 42 : 38;

    public IReadOnlyList<ChannelResult> Convert(SpcSong song, string title, string outputPath)
    {
        var (tracks, results) = BuildTracks(song, title);
        MidiWriter.Write(outputPath, tracks, _o.TicksPerQuarter);
        return results;
    }

    public (List<MidiTrack> Tracks, List<ChannelResult> Results) BuildTracks(SpcSong song, string title)
    {
        var tracks = new List<MidiTrack>();
        var results = new List<ChannelResult>();

        var conductor = new MidiTrack(title);
        conductor.Events.Add(MidiEvent.Tempo(0, (int)Math.Round(60_000_000 / _o.Bpm)));
        conductor.Events.Add(MidiEvent.TimeSignature(0, 4, 2));
        tracks.Add(conductor);

        foreach (var c in song.Notes.Tonal)
        {
            if (_o.ExcludeChannels.Contains(c.Name)) continue;
            var voice = song.Voices.First(v => VoiceName(v.Voice) == c.Name);
            tracks.Add(TonalTrack(c.Name, c.MidiChannel, c.Program, c.Notes, voice.NoteSamples));
            results.Add(new ChannelResult(c.Name, c.Notes.Count));
        }
        foreach (var d in song.Notes.Drums)
        {
            if (_o.ExcludeChannels.Contains(d.Name)) continue;
            tracks.Add(DrumTrack(d.Name + " (noise)", d.Hits));
            results.Add(new ChannelResult(d.Name + " (noise)", d.Hits.Count));
        }
        return (tracks, results);
    }

    private long Tick(double seconds) => (long)Math.Round(seconds * _o.Bpm / 60.0 * _o.TicksPerQuarter);

    // Volume here is amplitude (0-15 of the song's loudest voice). MIDI velocity and expression are
    // heard on a roughly squared curve (General MIDI), so a square-root mapping keeps loudness in step.
    private static int Velocity(int volume) => Math.Clamp((int)Math.Round(127 * Math.Sqrt(volume / 15.0)), 1, 127);

    private static int Expression(int volume, int peak) => peak <= 0 ? 0 : (int)Math.Round(127 * Math.Sqrt((double)volume / peak));

    private MidiTrack TonalTrack(string name, int ch, int program, List<ExtractedNote> notes, List<int> noteSamples)
    {
        var t = new MidiTrack(name);
        t.Events.Add(MidiEvent.Program(0, ch, program));
        if (_o.PitchBend)
        {
            // RPN 0 (pitch bend sensitivity) = BendRange semitones.
            t.Events.Add(MidiEvent.Control(0, ch, 101, 0));
            t.Events.Add(MidiEvent.Control(0, ch, 100, 0));
            t.Events.Add(MidiEvent.Control(0, ch, 6, _o.BendRange));
            t.Events.Add(MidiEvent.Control(0, ch, 38, 0));
            t.Events.Add(MidiEvent.Control(0, ch, 101, 127));
            t.Events.Add(MidiEvent.Control(0, ch, 100, 127));
        }

        int lastBend = 0, lastExpr = 127, lastSample = -1;
        if (_o.Expression) t.Events.Add(MidiEvent.Control(0, ch, 11, 127));

        for (int i = 0; i < notes.Count; i++)
        {
            var n = notes[i];
            long on = Tick(n.Start), off = Math.Max(Tick(n.End), on + 1);

            if (_o.SampleMarkers && noteSamples[i] != lastSample)
            {
                t.Events.Add(MidiEvent.Meta(on, 0x01, System.Text.Encoding.ASCII.GetBytes($"Sample {noteSamples[i]:X2}")));
                lastSample = noteSamples[i];
            }

            if (_o.PitchBend)
            {
                // Bend at the note's start, then wherever it moves by more than ~2 cents.
                int Bend(double pitch) => (int)Math.Round((pitch - n.Key) / _o.BendRange * 8192);
                int first = Bend(n.Points[0].Pitch);
                if (first != lastBend) { t.Events.Add(MidiEvent.PitchBend(on, ch, first)); lastBend = first; }
                foreach (var p in n.Points.Skip(1))
                {
                    int b = Bend(p.Pitch);
                    if (Math.Abs(b - lastBend) * _o.BendRange * 100 / 8192.0 >= 2)
                    {
                        t.Events.Add(MidiEvent.PitchBend(Tick(p.Seconds), ch, b));
                        lastBend = b;
                    }
                }
            }

            if (_o.Expression)
            {
                if (lastExpr != 127) { t.Events.Add(MidiEvent.Control(on, ch, 11, 127)); lastExpr = 127; }
                foreach (var p in n.Points)
                {
                    int e = Expression(p.Volume, n.PeakVolume);
                    if (e != lastExpr) { t.Events.Add(MidiEvent.Control(Math.Max(Tick(p.Seconds), on), ch, 11, e)); lastExpr = e; }
                }
            }

            t.Events.Add(MidiEvent.NoteOn(on, ch, n.Key, Velocity(n.PeakVolume)));
            t.Events.Add(MidiEvent.NoteOff(off, ch, n.Key));
        }
        return t;
    }

    private MidiTrack DrumTrack(string name, List<DrumHit> hits)
    {
        const int ch = 9;
        var t = new MidiTrack(name);
        foreach (var h in hits)
        {
            long on = Tick(h.Start), off = Math.Max(Tick(h.End), on + 1);
            t.Events.Add(MidiEvent.NoteOn(on, ch, h.Key, Velocity(h.Velocity)));
            t.Events.Add(MidiEvent.NoteOff(off, ch, h.Key));
        }
        return t;
    }
}
