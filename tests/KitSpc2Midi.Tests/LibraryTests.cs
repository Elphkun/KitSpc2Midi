using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Tests;

/// <summary>
/// Regression checks on a small reference set from the library tuning pass: the loop, the beat
/// grid and the key instrument picks the "report" command showed for each song once fixed.
/// Songs come from ~/SPCs (or test-files/, or KITSPC2MIDI_SONGS) and each test returns early
/// when its song isn't there, like the other song tests.
/// </summary>
public class LibraryTests
{
    private static SpcAnalysis? Analyze(string name)
    {
        if (SongTests.Find(name) is not string path) return null;
        var settings = new ExportSettings();
        settings.ApplyDetail(DetailLevel.Balanced);
        return SpcSongExporter.Analyze(SpcFile.Load(path), settings);
    }

    /// <summary>A song inside a game's archive (e.g. "wl.rsn", "wl-03"), or null when it isn't there.</summary>
    private static SpcAnalysis? AnalyzeTrack(string archive, string track)
    {
        if (SongTests.Find(archive) is not string path) return null;
        var settings = new ExportSettings();
        settings.ApplyDetail(DetailLevel.Balanced);
        return SpcSongExporter.Analyze(SpcSources.Pick(SpcSources.Expand(path), track).Load(), settings);
    }

    private static void AssertLoop(SpcAnalysis a, double intro, double length, double slack = 0.25)
    {
        Assert.Equal(LoopKind.Loops, a.Loop.Kind);
        Assert.InRange(a.Loop.StartSeconds, intro - slack, intro + slack);
        Assert.InRange(a.Loop.LengthSeconds, length - slack, length + slack);
    }

    [Fact]
    public void CathedralKeepsItsBeatAndPlaysOrgan()
    {
        // Shin Megami Tensei, "Jakyou": an organ song in 4/4 at 134 BPM (67 is the same beat at half speed).
        if (Analyze("smt-17.spc") is not { } a) return;
        AssertLoop(a, 19.0, 80.1);
        var g = a.Sheet.Grid;
        Assert.Equal("4/4", g.Meter);
        Assert.True(Math.Abs(g.BeatBpm - 134) < 2 || Math.Abs(g.BeatBpm - 67) < 1, $"BPM {g.BeatBpm:F1}");
        Assert.True(g.Fit >= 0.9, $"grid fit {g.Fit:P0}");
        // The manuals and the pedal are both organ: the pedal sample is a pure single-cycle wave
        // that holds steady, not a bass guitar.
        Assert.Equal(19, a.Song.Instruments[0x08].Program);
        Assert.Equal(19, a.Song.Instruments[0x09].Program);
    }

    [Fact]
    public void SyohLoopsAndHasABassGuitarAndStrings()
    {
        // Tuff E Nuff, "Syoh".
        if (Analyze("dance-05.spc") is not { } a) return;
        AssertLoop(a, 0.94, 70.56);
        var g = a.Sheet.Grid;
        Assert.Equal("4/4", g.Meter);
        Assert.InRange(g.BeatBpm, 141, 145);
        Assert.True(g.Fit >= 0.9, $"grid fit {g.Fit:P0}");
        // The bass has a recorded pluck before its loop: an electric bass, not an upright.
        Assert.Equal(33, a.Song.Instruments[0x19].Program);
        // A long, moving loop is an ensemble, not an organ.
        Assert.Equal(48, a.Song.Instruments[0x1D].Program);
    }

    [Fact]
    public void ZaziLoopsDespiteTimingJitter()
    {
        // Tuff E Nuff, "Zazi": notes land a driver tick (~8 ms) early or late from pass to pass.
        if (Analyze("dance-06.spc") is not { } a) return;
        AssertLoop(a, 0, 53.48);
        Assert.True(a.Sheet.Grid.Fit >= 0.9);
    }

    [Fact]
    public void LevelUpLoops()
    {
        if (Analyze("smt-14.spc") is not { } a) return;
        AssertLoop(a, 0.85, 31.55);
        Assert.Equal("4/4", a.Sheet.Grid.Meter);
        Assert.InRange(a.Sheet.Grid.BeatBpm, 128, 131);
    }

    [Fact]
    public void RuinsLoopsThoughVoicesMove()
    {
        // Shin Megami Tensei, "Ruins": the driver hands out voices as notes come, so a note sits
        // on a different voice each pass.
        if (Analyze("smt-22.spc") is not { } a) return;
        AssertLoop(a, 0.17, 52.8);
        Assert.True(a.Sheet.Grid.Fit >= 0.9);
    }

    [Fact]
    public void JalecoFanfareIsNotSilent()
    {
        // The snapshot was taken right after the driver keyed the jingle's one sample on; that
        // key-on has to be issued again or the song is silent.
        if (Analyze("dance-01.spc") is not { } a) return;
        Assert.Equal(LoopKind.Ends, a.Loop.Kind);
        Assert.InRange(a.Loop.EndSeconds, 1.0, 1.5);
        Assert.Single(a.Song.Log.KeyOns[0]);
    }

    [Fact]
    public void DemoDroneHasLongNotes()
    {
        // Shin Megami Tensei, "Demo": a chord that swells in over most of a second. Its notes
        // used to be cut to 3 ms because the voices were still silent right after the key-on.
        if (Analyze("smt-01.spc") is not { } a) return;
        Assert.Equal(LoopKind.Ends, a.Loop.Kind);
        Assert.InRange(a.Loop.EndSeconds, 16, 17);
        var notes = a.Song.Notes.Tonal.SelectMany(c => c.Notes).ToList();
        Assert.InRange(notes.Count, 6, 10);
        Assert.All(notes, n => Assert.True(n.End - n.Start > 5, $"note {n.Start:F2}-{n.End:F2}"));
    }

    [Fact]
    public void WeaponLordPlays()
    {
        // WeaponLord keeps its driver's TCALL vectors in the RAM at $FFC0 with the IPL ROM
        // unmapped; restoring the file's (zeroed) extra-RAM block there stopped the song dead.
        if (AnalyzeTrack("wl.rsn", "wl-03") is not { } a) return;
        AssertLoop(a, 0.4, 93.1);
        Assert.True(a.Song.Notes.Tonal.Sum(c => c.Notes.Count) > 1000);
    }

    [Fact]
    public void DancingMadFinaleLoopsWhenPlayedPastItsTag()
    {
        // Final Fantasy VI, "Dancing Mad" part 5: a 153 s loop. The tag (313 s) is the intro and
        // two passes, so the search has to play a little past it.
        if (AnalyzeTrack("ff6.rsn", "ff6-314e") is not { } a) return;
        AssertLoop(a, 18.0, 152.9, slack: 0.5);
    }

    [Fact]
    public void ForestInterludeFollowsItsTempoChanges()
    {
        // Donkey Kong Country, song 17: its stretches pick out different note values of the
        // same tempo (121 and 80.5 ms steps), and then it speeds up by 6 %. One steady grid
        // fitted 76 %; the tempo map has to see past the note values to the real change.
        if (AnalyzeTrack("dkc.rsn", "dkc-17") is not { } a) return;
        var g = a.Sheet.Grid;
        Assert.True(g.HasTempoChanges);
        Assert.True(g.Fit >= 0.85, $"grid fit {g.Fit:P0}");
    }

    [Fact]
    public void ClayFighterFightThemePlays()
    {
        // The fight themes write $66 to port 3 and wait for the main CPU to write it back;
        // with no main CPU in an SPC they stopped after a note or two.
        if (AnalyzeTrack("clay.rsn", "clay-06") is not { } a) return;
        Assert.True(a.Song.Notes.Tonal.Sum(c => c.Notes.Count) > 500);
        AssertLoop(a, 0, 61.1, slack: 0.5);
    }

    [Fact]
    public void BattleCarsLoopsDespiteRandomPitches()
    {
        // An engine-noise sample is keyed on partway through a slide, at a different pitch
        // every pass; matched by its timing alone the song loops where the tag says (2 passes).
        if (AnalyzeTrack("bcar.rsn", "bcar-02") is not { } a) return;
        AssertLoop(a, 0, 92.7, slack: 0.5);
    }
}
