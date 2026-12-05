using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Notation;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Tests;

public class ScoreTests
{
    private static QPart Part(string name, IEnumerable<(int start, int len, int key)> notes)
    {
        var p = new QPart { Name = name };
        foreach (var (s, l, k) in notes) p.Notes.Add(new QNote { Start = s, Length = l, Keys = new List<int> { k }, Volume = 10 });
        return p;
    }

    [Fact]
    public void RealignTakesOutAHeldStep()
    {
        // Quarter notes on the beat (4 units each), then one held a step too long:
        // everything after it sits one sixteenth late.
        var notes = new List<(int, int, int)>();
        int t = 0;
        for (int i = 0; i < 32; i++) { notes.Add((t, 4, 40)); t += 4; }
        notes.Add((t, 5, 40)); t += 5;
        for (int i = 0; i < 32; i++) { notes.Add((t, 4, 40)); t += 4; }
        var parts = new List<QPart> { Part("Bass", notes) };

        var shifts = BeatRealign.Apply(parts, 4);

        var s = Assert.Single(shifts);
        Assert.Equal(-1, s.Delta);
        Assert.All(parts[0].Notes, n => Assert.Equal(0, n.Start % 4));
        Assert.Equal(4, parts[0].Notes[32].Length);
        // Mapping there and back.
        Assert.Equal(132, BeatRealign.Map(shifts, 133));
        Assert.Equal(133, BeatRealign.Unmap(shifts, 132));
    }

    [Fact]
    public void RealignLeavesSteadyMusicAlone()
    {
        var notes = Enumerable.Range(0, 64).Select(i => (i * 4 + (i % 8 == 7 ? 2 : 0), 2, 40));
        var parts = new List<QPart> { Part("Bass", notes) };
        Assert.Empty(BeatRealign.Apply(parts, 4));
    }

    [Fact]
    public void CathedralScoreIsOnTheBeat()
    {
        if (SongTests.Find("smt-17.spc") is not string path) return;
        var st = new ExportSettings();
        st.ApplyDetail(DetailLevel.Readable);
        var a = SpcSongExporter.Analyze(SpcFile.Load(path), st);

        // The echo of the chord voices (voice 6, 192 ms late) and the copies are left out.
        Assert.Contains(a.Arrangement.Dropped, d => d.StartsWith("Voice 6 echoes"));
        Assert.Contains(a.Arrangement.Dropped, d => d.StartsWith("Voice 5 echoes"));
        Assert.Contains(a.Arrangement.Dropped, d => d is "Voice 1 doubles Voice 2" or "Voice 2 doubles Voice 1");

        // The bass lands on beats (not a sixteenth off, as before the realign).
        var q = a.Sheet;
        var g = q.Grid;
        // The bass is the organ's pedal (a pure single-cycle wave held steady), in a part of its own.
        var bass = q.Parts.Single(p => p.Name == "Church Organ (pedal)");
        double onBeat = bass.Notes.Count(n => ((n.Start - g.BarPhase) % g.UnitsPerBeat + g.UnitsPerBeat) % g.UnitsPerBeat == 0) / (double)bass.Notes.Count;
        Assert.True(onBeat > 0.95, $"only {onBeat:P0} of bass notes on the beat");
        // A deep bass line gets one bass staff, not a grand staff with an empty treble.
        Assert.Equal(StaffMode.Bass, MusicXmlWriter.ResolveStaff(bass));
        Assert.Equal("4/4", g.Meter);
    }
}
