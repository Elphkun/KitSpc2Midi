using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Tests;

/// <summary>
/// Checks on real songs. SPC rips aren't kept in the repository: put them in test-files/ at the
/// repository root, and these tests run on whichever are there.
/// </summary>
public class SongTests
{
    private static string? Find(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string p = Path.Combine(dir.FullName, "test-files", name);
            if (File.Exists(p)) return p;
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
}
