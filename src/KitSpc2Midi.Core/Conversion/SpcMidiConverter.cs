using KitSpc2Midi.Core.Instruments;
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
    /// <summary>Write every tonal voice as this General MIDI program instead of the instrument found for each sample (0 = piano).</summary>
    public int? ForceProgram { get; init; }
    /// <summary>Library files that say what samples are. Null = no library, guesses only.</summary>
    public InstrumentLibrary? Library { get => library; init => library = value; }
    private InstrumentLibrary? library;

    /// <summary>The same options with another library (a game's picks laid over the shared one).</summary>
    public ConversionOptions WithLibrary(InstrumentLibrary? library)
    {
        var c = (ConversionOptions)MemberwiseClone();
        c.library = library;
        return c;
    }
    /// <summary>
    /// Program for each sample (by SRCN) in place of its General MIDI instrument: for a MIDI that plays
    /// with the song's own SoundFont (<see cref="SongSoundFont"/>).
    /// </summary>
    public IReadOnlyDictionary<int, int>? SamplePrograms { get; init; }
    /// <summary>Keep drum samples in their voice's track as pitched notes instead of moving them to the drum track.</summary>
    public bool KeepDrumsInVoices { get; init; }
    /// <summary>Write a text event in a voice's track wherever it changes sample, e.g. "Sample 0A".</summary>
    public bool SampleMarkers { get; init; } = true;
    /// <summary>Voices (by name, e.g. "Voice 2") to leave out of the MIDI file.</summary>
    public IReadOnlySet<string> ExcludeChannels { get; init; } = new HashSet<string>();
    public ExtractionOptions Extraction { get; init; } = new();
}

/// <summary>A song's notes plus what was learned about its samples along the way.</summary>
public sealed record SpcSong(SongNotes Notes, List<VoiceNotes> Voices, Dictionary<int, SampleTuning> Tunings, VoiceLog Log,
    Dictionary<int, SampleFeatures> Features, Dictionary<int, SampleInstrument> Instruments);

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
        var features = SampleFeatures.Measure(log, tunings.ToDictionary(kv => kv.Key, kv => kv.Value.BaseKey));
        var instruments = InstrumentGuesser.Assign(log.Samples, features, _o.Library);
        // A library transpose (an octave fix) moves the sample's pitch before notes are found.
        foreach (var (i, inst) in instruments)
            if (inst.Transpose != 0 && tunings[i].BaseKey is double k)
                tunings[i] = tunings[i] with { BaseKey = k + inst.Transpose };
        var voices = extractor.Extract(log, tunings);

        // The beat finder was written for NES drivers and counts time in 60 Hz frames. SNES timing
        // is finer, but the scale suits it: it scans steps of 2.5-32 frames (40-530 ms), which
        // covers a sixteenth note at any usual tempo.
        var song = new SongNotes { FrameRate = SongNotes.VirtualFrameRate };
        var drumHits = new List<DrumHit>();
        var drumKeys = new HashSet<int>();
        foreach (var vn in voices)
        {
            if (vn.Notes.Count == 0) continue;
            if (vn.Noise)
            {
                foreach (var n in vn.Notes) { int key = NoiseKey(n); drumHits.Add(new DrumHit(n.Start, n.End, key, n.PeakVolume)); drumKeys.Add(key); }
                continue;
            }
            var tonal = new List<ExtractedNote>();
            var tonalSamples = new List<int>();
            for (int i = 0; i < vn.Notes.Count; i++)
            {
                var n = vn.Notes[i];
                var inst = instruments.GetValueOrDefault(vn.NoteSamples[i]);
                if (inst is { IsDrum: true } && !_o.KeepDrumsInVoices)
                {
                    int key = inst.DrumKeyFor(n.Key);
                    drumHits.Add(new DrumHit(n.Start, n.End, key, n.PeakVolume));
                    drumKeys.Add(key);
                }
                else { tonal.Add(n); tonalSamples.Add(vn.NoteSamples[i]); }
            }
            vn.Notes.Clear(); vn.Notes.AddRange(tonal);
            vn.NoteSamples.Clear(); vn.NoteSamples.AddRange(tonalSamples);
            if (tonal.Count == 0) continue;
            song.Tonal.Add(new TonalChannel(VoiceName(vn.Voice), vn.Voice, MainProgram(vn, instruments), tonal));
        }
        if (drumHits.Count > 0)
            song.Drums.Add(new DrumChannel("Drums", drumHits.OrderBy(h => h.Start).ToList(), drumKeys.Count));
        return new SpcSong(song, voices, tunings, log, features, instruments);
    }

    /// <summary>The program a voice plays most (by note count).</summary>
    private int MainProgram(VoiceNotes vn, IReadOnlyDictionary<int, SampleInstrument> instruments) =>
        vn.NoteSamples.GroupBy(s => ProgramOf(s, instruments)).OrderByDescending(g => g.Count()).First().Key;

    private int ProgramOf(int sample, IReadOnlyDictionary<int, SampleInstrument> instruments) =>
        _o.SamplePrograms != null ? _o.SamplePrograms.GetValueOrDefault(sample)
        : _o.ForceProgram ?? (instruments.TryGetValue(sample, out var i) ? i.Program : 0);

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
            tracks.Add(TonalTrack(c.Name, c.MidiChannel, c.Notes, voice.NoteSamples, song.Instruments));
            results.Add(new ChannelResult(c.Name, c.Notes.Count));
        }
        foreach (var d in song.Notes.Drums)
        {
            if (_o.ExcludeChannels.Contains(d.Name)) continue;
            tracks.Add(DrumTrack(d.Name, d.Hits));
            results.Add(new ChannelResult($"{d.Name} ({d.DistinctSounds} sounds)", d.Hits.Count));
        }
        return (tracks, results);
    }

    private long Tick(double seconds) => (long)Math.Round(seconds * _o.Bpm / 60.0 * _o.TicksPerQuarter);

    // Volume here is amplitude (0-15 of the song's loudest voice). MIDI velocity and expression are
    // heard on a roughly squared curve (General MIDI), so a square-root mapping keeps loudness in step.
    private static int Velocity(int volume) => Math.Clamp((int)Math.Round(127 * Math.Sqrt(volume / 15.0)), 1, 127);

    private static int Expression(int volume, int peak) => peak <= 0 ? 0 : (int)Math.Round(127 * Math.Sqrt((double)volume / peak));

    private MidiTrack TonalTrack(string name, int ch, List<ExtractedNote> notes, List<int> noteSamples, IReadOnlyDictionary<int, SampleInstrument> instruments)
    {
        var t = new MidiTrack(name);
        int program = notes.Count > 0 ? ProgramOf(noteSamples[0], instruments) : 0;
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

            if (noteSamples[i] != lastSample)
            {
                // A voice that changes sample changes instrument: say so, and switch program if it differs.
                var inst = instruments.GetValueOrDefault(noteSamples[i]);
                if (_o.SampleMarkers)
                    t.Events.Add(MidiEvent.Meta(on, 0x01, System.Text.Encoding.ASCII.GetBytes($"Sample {noteSamples[i]:X2}{(inst != null ? ": " + inst.Name : "")}")));
                int p = ProgramOf(noteSamples[i], instruments);
                if (p != program) { t.Events.Add(MidiEvent.Program(on, ch, p)); program = p; }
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
