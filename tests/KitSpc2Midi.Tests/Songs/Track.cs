using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Tests.Songs;

/// <summary>Loads a song from a game's archive for the per-topic song tests.</summary>
internal static class Track
{
    /// <summary>A song inside a game's archive (e.g. "ct.rsn", "ct-113") at Balanced detail, or null when it isn't there.</summary>
    public static SpcAnalysis? Analyze(string archive, string track, ExportSettings? settings = null)
    {
        if (SongTests.Find(archive) is not string path) return null;
        if (settings == null)
        {
            settings = new ExportSettings();
            settings.ApplyDetail(DetailLevel.Balanced);
        }
        return SpcSongExporter.Analyze(SpcSources.Pick(SpcSources.Expand(path), track).Load(), settings);
    }
}
