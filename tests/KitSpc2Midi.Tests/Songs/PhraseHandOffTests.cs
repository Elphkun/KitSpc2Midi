using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Notation;

namespace KitSpc2Midi.Tests.Songs;

/// <summary>
/// When the tune moves between instruments phrase by phrase, the melody follows it, with a cue
/// naming the instrument at each change, and goes back when the tune does.
/// </summary>
public class PhraseHandOffTests
{
    [Fact]
    public void MysticQuestMelodyFollowsTheTune()
    {
        // Final Fantasy Mystic Quest, "Battle 3": five flutes, and the one that opens with the
        // tune turns to busy harmony while another takes it up, phrase by phrase.
        var settings = new ExportSettings();
        settings.ApplyDetail(DetailLevel.Balanced);
        if (Track.Analyze("ffmq.rsn", "ffmq-25", settings) is not { } a) return;
        var found = a.Sheet.Parts[0];
        Assert.True(found.IsMelody);

        // The same part picked by hand stays put: the found melody starts with it, then leaves it.
        settings.MelodyPart = found.SourceName;
        var kept = SpcSongExporter.Requantize(a, settings).Sheet.Parts[0];
        static string Notes(IEnumerable<QNote> ns) => string.Join(" ", ns.Select(n => $"{n.Start}:{string.Join(",", n.Keys)}"));
        int bar = a.Sheet.Grid.UnitsPerBar, first = a.Sheet.FirstBarUnit;
        Assert.Equal(Notes(kept.Notes.Where(n => n.Start < first + 4 * bar)), Notes(found.Notes.Where(n => n.Start < first + 4 * bar)));
        Assert.NotEqual(Notes(kept.Notes), Notes(found.Notes));
    }

    [Fact]
    public void CatastropheKeepsTheStrings()
    {
        // Final Fantasy VI, "Catastrophe": strings and flute share the tune; the strings lead.
        if (Track.Analyze("ff6.rsn", "ff6-302") is not { } a) return;
        Assert.StartsWith("String Ensemble", a.Sheet.Parts[0].SourceName);
    }
}
