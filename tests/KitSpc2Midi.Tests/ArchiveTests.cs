using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Tests;

/// <summary>
/// RSN files: a game's SPCs packed in a RAR archive, usually with an info.txt.
/// TestData/synthetic.rsn is made up for these tests (two blank SPCs with tags, and an info.txt),
/// packed out of order so the tests see the songs sorted.
/// </summary>
public class ArchiveTests
{
    private static string Synthetic => Path.Combine(AppContext.BaseDirectory, "TestData", "synthetic.rsn");

    [Fact]
    public void ArchiveListsItsSongsInNameOrder()
    {
        var archive = SpcArchive.Open(Synthetic);
        Assert.Equal(new[] { "test-01.spc", "test-02.spc" }, archive.Songs.Select(s => s.Name));
        Assert.Equal("First", SpcFile.Parse(archive.Songs[0].Data).SongTitle);
        Assert.Equal("Second", SpcFile.Parse(archive.Songs[1].Data).SongTitle);
    }

    [Fact]
    public void ArchiveKeepsItsInfoText()
    {
        var archive = SpcArchive.Open(Synthetic);
        Assert.Contains("A made-up set for unit tests.", archive.Info);
    }

    [Theory]
    [InlineData("game.rsn", true)]
    [InlineData("GAME.RSN", true)]
    [InlineData("game.rar", true)]
    [InlineData("game.zip", true)]
    [InlineData("game.7z", true)]
    [InlineData("game.spc", false)]
    public void ArchivesAreKnownByExtension(string name, bool expected) =>
        Assert.Equal(expected, SpcArchive.IsArchive(name));

    [Fact]
    public void BrokenArchiveIsInvalidData()
    {
        string path = Path.Combine(Path.GetTempPath(), $"broken-{Guid.NewGuid():N}.rsn");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        try { Assert.Throws<InvalidDataException>(() => SpcArchive.Open(path)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ExpandingAnArchiveGivesEachSong()
    {
        var sources = SpcSources.Expand(Synthetic);
        Assert.Equal(new[] { "test-01", "test-02" }, sources.Select(s => s.Name));
        Assert.Equal("Second", sources[1].Load().SongTitle);
        Assert.Equal(Synthetic, sources[1].ArchivePath);
    }

    [Fact]
    public void ExpandingAFolderOpensTheArchivesInIt()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"spcs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            File.Copy(Synthetic, Path.Combine(dir, "game.rsn"));
            File.WriteAllBytes(Path.Combine(dir, "loose.spc"), SpcArchive.Open(Synthetic).Songs[0].Data);
            var sources = SpcSources.Expand(dir);
            Assert.Equal(new[] { "test-01", "test-02", "loose" }, sources.Select(s => s.Name));
            Assert.Null(sources[2].ArchivePath);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ExpandingOneSpcGivesThatSong()
    {
        var sources = SpcSources.Expand("song.spc");
        Assert.Equal("song", Assert.Single(sources).Name);
    }

    [Theory]
    [InlineData("2", "test-02")]
    [InlineData("test-01", "test-01")]
    [InlineData("TEST-02.SPC", "test-02")]
    public void PickFindsASongByNumberOrName(string track, string expected) =>
        Assert.Equal(expected, SpcSources.Pick(SpcSources.Expand(Synthetic), track).Name);

    [Fact]
    public void PickNeedsATrackWhenThereAreSeveral()
    {
        var e = Assert.Throws<InvalidDataException>(() => SpcSources.Pick(SpcSources.Expand(Synthetic), null));
        Assert.Contains("test-02", e.Message);
    }

    [Fact]
    public void ShinMegamiTenseiArchive()
    {
        // The real smt.rsn is a solid RAR 4 archive: each song can only be read after the ones before it.
        if (SongTests.Find("smt.rsn") is not string path) return;
        var archive = SpcArchive.Open(path);
        Assert.NotNull(archive.Info);
        var jakyou = SpcFile.Parse(archive.Songs.Single(s => s.Name == "smt-17.spc").Data);
        Assert.Equal("Jakyou", jakyou.SongTitle);
        Assert.Equal(160, jakyou.PlaySeconds);
    }
}
