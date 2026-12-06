using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Notation;

namespace KitSpc2Midi.Tests.Songs;

/// <summary>The second line that sings goes second in the score, at mf, and can be picked or turned off.</summary>
public class CountermelodyTests
{
    [Fact]
    public void BattleTwoHasACountermelody()
    {
        // Final Fantasy Mystic Quest, "Battle 2": a second line runs against the tune.
        if (Track.Analyze("ffmq.rsn", "ffmq-11") is not { } a) return;
        var parts = a.Sheet.Parts;
        Assert.True(parts[0].IsMelody);
        Assert.True(parts[1].IsCountermelody);
        Assert.Equal(MelodyFinder.CountermelodyName, parts[1].Name);
        Assert.Single(parts, p => p.IsCountermelody);
        Assert.NotEqual(parts[0].SourceName, parts[1].SourceName);
        int loud = parts[1].Notes.Select(n => n.Volume).OrderBy(v => v).ElementAt((int)(0.9 * (parts[1].Notes.Count - 1)));
        Assert.Equal(MelodyFinder.CountermelodyLevel, loud);
    }

    [Fact]
    public void CountermelodyCanBePickedOrTurnedOff()
    {
        var settings = new ExportSettings();
        settings.ApplyDetail(DetailLevel.Balanced);
        if (Track.Analyze("ffmq.rsn", "ffmq-11", settings) is not { } a) return;
        var other = a.Sheet.Parts.First(p => !p.IsMelody && !p.IsCountermelody && !p.IsDrums);
        string otherName = other.SourceName ?? other.Name;

        settings.CountermelodyPart = otherName;
        var picked = SpcSongExporter.Requantize(a, settings);
        Assert.True(picked.Sheet.Parts[1].IsCountermelody);
        Assert.Equal(otherName, picked.Sheet.Parts[1].SourceName);

        settings.CountermelodyPart = "";
        var none = SpcSongExporter.Requantize(a, settings);
        Assert.DoesNotContain(none.Sheet.Parts, p => p.IsCountermelody);
    }
}
