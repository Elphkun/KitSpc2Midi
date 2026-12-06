using System.Text.Json;
using System.Text.Json.Serialization;
using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Core.Instruments;

/// <summary>What a person picked for one song.</summary>
public sealed class SongChoice
{
    /// <summary>The part that carries the tune, by the arranger's name ("String Ensemble 1 2"); null lets the converter find it.</summary>
    public string? Melody { get; set; }
    /// <summary>The countermelody part, by the arranger's name; empty for none, null lets the converter find it.</summary>
    public string? Countermelody { get; set; }
}

/// <summary>
/// A game's hand-picked choices, kept in one file per game so every song in it reuses them:
/// instruments per sample (by the sample's fingerprint, as in a library file) and the melody
/// part per song. It sits next to the archive ("tsp.rsn" → "tsp.instruments.json"), or for a
/// loose SPC next to the file ("instruments.json" in its folder, shared by the folder's songs);
/// where that folder can't be written, in %APPDATA%\KitSPC2MIDI\games.
/// </summary>
public sealed class GameChoices
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public const string Suffix = ".instruments.json";

    public string? Description { get; set; }
    /// <summary>Instruments per sample, in the library file format; these win over every library.</summary>
    public List<LibraryEntry> Samples { get; set; } = new();
    /// <summary>Per song, by its name ("tsp-63").</summary>
    public Dictionary<string, SongChoice> Songs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where a song's game file goes, beside the archive or the SPC.</summary>
    public static string PathBeside(SpcSource s)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(s.Path))!;
        return s.ArchivePath != null
            ? Path.Combine(dir, Path.GetFileNameWithoutExtension(s.ArchivePath) + Suffix)
            : Path.Combine(dir, "instruments.json");
    }

    /// <summary>The fallback place when the song's folder can't be written.</summary>
    public static string PathInAppData(SpcSource s)
    {
        string game = s.ArchivePath != null
            ? Path.GetFileNameWithoutExtension(s.ArchivePath)
            : new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(s.Path))!).Name;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KitSPC2MIDI", "games", game + Suffix);
    }

    /// <summary>The song's game file that exists (beside it first), or null.</summary>
    public static string? Locate(SpcSource s) =>
        new[] { PathBeside(s), PathInAppData(s) }.FirstOrDefault(File.Exists);

    public static GameChoices Load(string path)
    {
        var g = JsonSerializer.Deserialize<GameChoices>(File.ReadAllText(path), Json)
            ?? throw new InvalidDataException($"{path} is not a game instruments file.");
        // The deserializer builds its own dictionary; keep song names case-insensitive.
        g.Songs = new Dictionary<string, SongChoice>(g.Songs, StringComparer.OrdinalIgnoreCase);
        return g;
    }

    /// <summary>The song's game file, or an empty one when it has none yet.</summary>
    public static GameChoices LoadFor(SpcSource s) => Locate(s) is string p ? Load(p) : new GameChoices();

    /// <summary>Write the file; returns where it went (beside the song, else app data).</summary>
    public string Save(SpcSource s, string? path = null)
    {
        string text = JsonSerializer.Serialize(this, Json);
        if (path != null) { Write(path, text); return path; }
        // Keep writing where the file already is, so the two places never disagree.
        string? existing = Locate(s);
        if (existing != null) { Write(existing, text); return existing; }
        try { Write(PathBeside(s), text); return PathBeside(s); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            Write(PathInAppData(s), text);
            return PathInAppData(s);
        }
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, text);
    }

    /// <summary>The sample entry for a fingerprint, made if missing.</summary>
    public LibraryEntry Sample(string hash)
    {
        var e = Samples.FirstOrDefault(x => string.Equals(x.Hash, hash, StringComparison.OrdinalIgnoreCase));
        if (e == null) { e = new LibraryEntry { Hash = hash }; Samples.Add(e); }
        return e;
    }

    /// <summary>Set a sample's General MIDI program (null takes the pick back).</summary>
    public void SetProgram(string hash, int? program, string? source = null)
    {
        var e = Sample(hash);
        e.Program = program;
        e.Name = program is int p ? GeneralMidi.ProgramName(p) : null;
        e.Source ??= source;
        if (program == null && e.Transpose == null && e.DrumKey == null && e.Tonal == null) Samples.Remove(e);
    }

    /// <summary>Set or clear a song's melody part.</summary>
    public void SetMelody(string song, string? part) => SetSong(song, c => c.Melody = part);

    /// <summary>Set or clear a song's countermelody part ("" for none, null to let it be found).</summary>
    public void SetCountermelody(string song, string? part) => SetSong(song, c => c.Countermelody = part);

    private void SetSong(string song, Action<SongChoice> change)
    {
        var c = Songs.GetValueOrDefault(song) ?? new SongChoice();
        change(c);
        if (c.Melody == null && c.Countermelody == null) Songs.Remove(song);
        else Songs[song] = c;
    }

    public string? MelodyOf(string song) => Songs.GetValueOrDefault(song)?.Melody;
    public string? CountermelodyOf(string song) => Songs.GetValueOrDefault(song)?.Countermelody;

    /// <summary>
    /// Settings for one song of this game: its samples' picks over the shared library, and its
    /// melody part when one was chosen. The given settings are left as they were.
    /// </summary>
    public ExportSettings For(ExportSettings s, string song)
    {
        var copy = s.Clone();
        copy.Midi = s.Midi.WithLibrary(Over(s.Midi.Library));
        copy.MelodyPart = MelodyOf(song) ?? s.MelodyPart;
        copy.CountermelodyPart = CountermelodyOf(song) ?? s.CountermelodyPart;
        return copy;
    }

    /// <summary>A library with this game's samples laid over <paramref name="baseLibrary"/>.</summary>
    public InstrumentLibrary Over(InstrumentLibrary? baseLibrary)
    {
        var lib = baseLibrary?.Copy() ?? new InstrumentLibrary();
        foreach (var e in Samples) lib.Add(Clone(e));
        return lib;
    }

    private static LibraryEntry Clone(LibraryEntry e) => new()
    {
        Hash = e.Hash, Name = e.Name, Program = e.Program, Transpose = e.Transpose, DrumKey = e.DrumKey, Tonal = e.Tonal, Source = e.Source,
    };
}
