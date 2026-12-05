using System.Text;
using SharpCompress.Archives;

namespace KitSpc2Midi.Core.Spc;

/// <summary>One SPC packed in an archive: its file name there and its bytes.</summary>
public sealed record SpcEntry(string Name, byte[] Data);

/// <summary>
/// An archive of SPCs. RSN files are a game's soundtrack packed as a RAR archive, usually with an
/// info.txt naming the game, composers and rippers. Zip and 7z archives of SPCs open the same way.
/// </summary>
public sealed class SpcArchive
{
    private static readonly string[] Extensions = { ".rsn", ".rar", ".zip", ".7z" };

    public string Path { get; private init; } = "";
    /// <summary>The SPCs inside, sorted by name.</summary>
    public IReadOnlyList<SpcEntry> Songs { get; private init; } = Array.Empty<SpcEntry>();
    /// <summary>The archive's info.txt (or its first other text file), or null if it has none.</summary>
    public string? Info { get; private init; }

    public static bool IsArchive(string path) =>
        Extensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static SpcArchive Open(string path)
    {
        var songs = new List<SpcEntry>();
        var texts = new List<(string Name, byte[] Data)>();
        try
        {
            using var archive = ArchiveFactory.Open(path);
            // Read front to back: in a solid archive (most RSNs) each file is unpacked from the ones before it.
            using var reader = archive.ExtractAllEntries();
            while (reader.MoveToNextEntry())
            {
                if (reader.Entry.IsDirectory || reader.Entry.Key is not string key) continue;
                string ext = System.IO.Path.GetExtension(key);
                bool spc = ext.Equals(".spc", StringComparison.OrdinalIgnoreCase);
                bool text = ext.Equals(".txt", StringComparison.OrdinalIgnoreCase);
                if (!spc && !text) continue;
                using var ms = new MemoryStream();
                reader.WriteEntryTo(ms);
                if (spc) songs.Add(new SpcEntry(System.IO.Path.GetFileName(key), ms.ToArray()));
                else texts.Add((System.IO.Path.GetFileName(key), ms.ToArray()));
            }
        }
        catch (Exception e) when (e is not IOException and not UnauthorizedAccessException and not InvalidDataException)
        {
            // SharpCompress reports unreadable or unsupported archives with its own exception types.
            throw new InvalidDataException($"Can't read the archive {System.IO.Path.GetFileName(path)}: {e.Message}", e);
        }

        var info = texts.FirstOrDefault(t => t.Name.Equals("info.txt", StringComparison.OrdinalIgnoreCase));
        if (info.Data == null && texts.Count > 0) info = texts[0];
        return new SpcArchive
        {
            Path = path,
            Songs = songs.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            Info = info.Data == null ? null : DecodeText(info.Data),
        };
    }

    // info.txt files are mostly ASCII; older ones may be Latin-1. Use UTF-8 only when it decodes cleanly.
    private static string DecodeText(byte[] data)
    {
        try { return new UTF8Encoding(false, true).GetString(data).TrimStart('﻿'); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(data); }
    }
}

/// <summary>A song to convert: a loose SPC file or one inside an archive.</summary>
public sealed class SpcSource
{
    private readonly Func<byte[]> read;

    public SpcSource(string name, string path, string? archivePath, Func<byte[]> read)
    {
        Name = name; Path = path; ArchivePath = archivePath; this.read = read;
    }

    /// <summary>The song's file name without ".spc", used to name what's made from it.</summary>
    public string Name { get; }
    /// <summary>The SPC file, or for a song in an archive, the archive.</summary>
    public string Path { get; }
    /// <summary>The archive the song came from, or null for a loose SPC.</summary>
    public string? ArchivePath { get; }

    public SpcFile Load() => SpcFile.Parse(read());
}

public static class SpcSources
{
    /// <summary>
    /// The songs a path names: an SPC file, every song in an archive, or a folder's SPCs and
    /// archives (in name order, each archive's songs in its place).
    /// </summary>
    public static List<SpcSource> Expand(string path)
    {
        if (Directory.Exists(path))
            return Directory.GetFiles(path)
                .Where(f => f.EndsWith(".spc", StringComparison.OrdinalIgnoreCase) || SpcArchive.IsArchive(f))
                .OrderBy(f => System.IO.Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
                .SelectMany(ExpandFile)
                .ToList();
        return ExpandFile(path).ToList();
    }

    private static IEnumerable<SpcSource> ExpandFile(string file)
    {
        if (!SpcArchive.IsArchive(file))
            return new[] { new SpcSource(System.IO.Path.GetFileNameWithoutExtension(file), file, null, () => File.ReadAllBytes(file)) };
        var archive = SpcArchive.Open(file);
        return archive.Songs.Select(s =>
            new SpcSource(System.IO.Path.GetFileNameWithoutExtension(s.Name), file, file, () => s.Data));
    }

    /// <summary>
    /// One song from a list, by its number (from 1) or its name. With no track given the list
    /// must hold one song.
    /// </summary>
    public static SpcSource Pick(IReadOnlyList<SpcSource> sources, string? track)
    {
        if (sources.Count == 0) throw new InvalidDataException("No SPC files found.");
        if (track == null)
        {
            if (sources.Count == 1) return sources[0];
            throw new InvalidDataException($"There are {sources.Count} songs here; pick one with --track (a number or a name):\n{List(sources)}");
        }
        if (int.TryParse(track, out int n))
        {
            if (n >= 1 && n <= sources.Count) return sources[n - 1];
            throw new InvalidDataException($"There is no track {n}; there are {sources.Count}:\n{List(sources)}");
        }
        string want = track.EndsWith(".spc", StringComparison.OrdinalIgnoreCase) ? track[..^4] : track;
        return sources.FirstOrDefault(s => s.Name.Equals(want, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"No song named {track}. The songs are:\n{List(sources)}");
    }

    public static string List(IReadOnlyList<SpcSource> sources) =>
        string.Join("\n", sources.Select((s, i) => $"  {i + 1,3}  {s.Name}"));
}
