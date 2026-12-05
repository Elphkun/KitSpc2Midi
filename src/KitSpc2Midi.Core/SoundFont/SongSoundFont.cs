using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Midi;

namespace KitSpc2Midi.Core.SoundFont;

/// <summary>
/// The song's own samples as a SoundFont, and a MIDI that plays with it: each tonal sample is
/// a preset (bank 0, programs 0, 1, 2... in sample order) and the drum samples make up the
/// drum kit on the keys the drum track uses. Played together they sound like the SNES, minus
/// echo and the exact envelopes.
/// </summary>
public static class SongSoundFont
{
    /// <summary>Write "<paramref name="sf2Path"/>" and a MIDI for it at "<paramref name="midiPath"/>".</summary>
    public static (int Presets, int Drums) Write(SpcSong song, string title, string sf2Path, string midiPath, ConversionOptions baseOptions)
    {
        var samples = new List<Sf2Sample>();
        var presets = new List<Sf2Preset>();
        var drums = new List<Sf2Drum>();
        var programs = new Dictionary<int, int>();
        var used = song.Log.Samples.All.OrderBy(s => s.Index).ToList();

        foreach (var s in used)
        {
            var inst = song.Instruments[s.Index];
            double? key = song.Tunings[s.Index].BaseKey;
            int sampleNo = samples.Count;
            string label = $"{s.Index:X2} {inst.Name}";
            if (label.Length > 19) label = label[..19];
            if (inst.IsDrum)
            {
                samples.Add(new Sf2Sample(label, s.Pcm, 32000, s.Loops ? s.LoopStart : -1, 60));
                drums.Add(new Sf2Drum(inst.DrumKey, sampleNo, MedianSemitones(song, s.Index)));
            }
            else
            {
                if (presets.Count >= 128) continue;
                samples.Add(new Sf2Sample(label, s.Pcm, 32000, s.Loops ? s.LoopStart : -1, key ?? 60));
                programs[s.Index] = presets.Count;
                presets.Add(new Sf2Preset(label, 0, presets.Count, sampleNo));
            }
        }
        // Two drum samples can share a key (a library can say so); keep the first.
        drums = drums.GroupBy(d => d.Key).Select(g => g.First()).ToList();

        Sf2Writer.Write(sf2Path, title, samples, presets, drums);

        var options = new ConversionOptions
        {
            PitchBend = baseOptions.PitchBend, BendRange = baseOptions.BendRange, Expression = baseOptions.Expression,
            Bpm = baseOptions.Bpm, TicksPerQuarter = baseOptions.TicksPerQuarter, SampleMarkers = baseOptions.SampleMarkers,
            ExcludeChannels = baseOptions.ExcludeChannels, SamplePrograms = programs,
        };
        var (tracks, _) = new SpcMidiConverter(options).BuildTracks(song, title);
        MidiWriter.Write(midiPath, tracks, options.TicksPerQuarter);
        return (presets.Count, drums.Count);
    }

    private static double MedianSemitones(SpcSong song, int sample)
    {
        var pitches = Enumerable.Range(0, 8).SelectMany(v => song.Log.KeyOns[v]).Where(k => k.Sample == sample)
            .Select(k => SpcNoteExtractor.Semitones(k.Pitch)).OrderBy(x => x).ToList();
        return pitches.Count == 0 ? 0 : pitches[pitches.Count / 2];
    }
}
