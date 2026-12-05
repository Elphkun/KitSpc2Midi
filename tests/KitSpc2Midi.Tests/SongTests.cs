using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Tests;

/// <summary>
/// Checks on real songs. SPC rips aren't kept in the repository: put them in test-files/ at the
/// repository root, and these tests run on whichever are there.
/// </summary>
public class SongTests
{
    /// <summary>
    /// A song by file name, from test-files/ (at or above the test's folder), the folder named by
    /// KITSPC2MIDI_SONGS, or an "SPCs" folder in the home folder (searched with subfolders).
    /// </summary>
    internal static string? Find(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string p = Path.Combine(dir.FullName, "test-files", name);
            if (File.Exists(p)) return p;
        }
        var roots = new[]
        {
            Environment.GetEnvironmentVariable("KITSPC2MIDI_SONGS"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "SPCs"),
        };
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;
            var hit = Directory.EnumerateFiles(root, name, SearchOption.AllDirectories).FirstOrDefault();
            if (hit != null) return hit;
        }
        return null;
    }

    [Fact]
    public void CathedralTags()
    {
        if (Find("smt-17.spc") is not string path) return;
        var spc = SpcFile.Load(path);
        Assert.Equal("Shin Megami Tensei", spc.GameTitle);
        Assert.Equal("Jakyou", spc.SongTitle);
        Assert.Equal("Tsukasa Masuko", spc.Artist);
        Assert.Equal(160, spc.PlaySeconds);
    }

    [Fact]
    public void CathedralOpening()
    {
        if (Find("smt-17.spc") is not string path) return;
        var song = new SpcMidiConverter().ExtractNotes(SpcPlayer.Play(SpcFile.Load(path), 20));
        // The organ sample is tuned to C, and the bass enters at 7.17 s on B-flat, steps down to A, then G.
        Assert.Equal(48, (int)Math.Round(song.Tunings[0x08].BaseKey!.Value));
        var bass = song.Voices[7].Notes;
        Assert.Equal(new[] { 46, 45, 43, 45 }, bass.Take(4).Select(n => n.Key));
        Assert.InRange(bass[0].Start, 7.1, 7.25);
        // No stray one-tick notes where a driver sets the pitch just before a key-on.
        Assert.DoesNotContain(song.Voices.SelectMany(v => v.Notes), n => n.End - n.Start < 0.01);
    }

    [Fact]
    public void CathedralIsAnOrgan()
    {
        if (Find("smt-17.spc") is not string path) return;
        var song = new SpcMidiConverter().ExtractNotes(SpcPlayer.Play(SpcFile.Load(path), 20));
        Assert.Equal(19, song.Instruments[0x08].Program);
        Assert.Empty(song.Notes.Drums);
    }

    [Fact]
    public void TuffENuffDrumsMoveToTheDrumTrack()
    {
        // Tuff E Nuff, "Syoh": voice 2 mixes a kick, a snare and a hi-hat with a bass sample.
        if (Find("dance-05.spc") is not string path) return;
        var song = new SpcMidiConverter().ExtractNotes(SpcPlayer.Play(SpcFile.Load(path), 30));
        Assert.Equal(36, song.Instruments[0x16].DrumKey);
        Assert.Equal(38, song.Instruments[0x18].DrumKey);
        Assert.Equal(42, song.Instruments[0x17].DrumKey);
        Assert.False(song.Instruments[0x19].IsDrum);
        var drums = Assert.Single(song.Notes.Drums);
        Assert.Equal(3, drums.DistinctSounds);
        // What stays in voice 2 is the bass sample only.
        Assert.All(song.Voices[1].NoteSamples, s => Assert.Equal(0x19, s));
    }

    [Fact]
    public void LibraryOverridesTheGuess()
    {
        if (Find("smt-17.spc") is not string path) return;
        var log = SpcPlayer.Play(SpcFile.Load(path), 10);
        var lib = new KitSpc2Midi.Core.Instruments.InstrumentLibrary();
        lib.Add(new() { Hash = log.Samples[0x09]!.Hash, Name = "Pedal organ", Program = 19, Transpose = 12 });
        var song = new SpcMidiConverter(new ConversionOptions { Library = lib }).ExtractNotes(log);
        Assert.Equal("Pedal organ", song.Instruments[0x09].Name);
        Assert.Equal(19, song.Instruments[0x09].Program);
        Assert.Equal(48, (int)Math.Round(song.Tunings[0x09].BaseKey!.Value));
    }
}
