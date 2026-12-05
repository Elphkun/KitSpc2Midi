using System.Text.Json;
using System.Text.Json.Serialization;

namespace KitSpc2Midi.Core.Instruments;

/// <summary>
/// One sample's entry in a library file: what it is and how to write it. A sample is found by
/// the fingerprint of its BRR data, so an entry made from one song applies to every song
/// (usually every song in the game) that uses the same sample.
/// </summary>
public sealed class LibraryEntry
{
    /// <summary>The sample's fingerprint, as <c>spc2midi info</c> prints it.</summary>
    public string Hash { get; set; } = "";
    /// <summary>A name for the sample, e.g. "Cathedral organ".</summary>
    public string? Name { get; set; }
    /// <summary>General MIDI program, 0-127 (0 = Acoustic Grand Piano). Ignored for drums.</summary>
    public int? Program { get; set; }
    /// <summary>Semitones to move every note by, for a sample whose pitch was found an octave off (12 or -12).</summary>
    public double? Transpose { get; set; }
    /// <summary>Make it a drum and write it on this General MIDI drum key (36 = bass drum, 38 = snare, 42 = closed hi-hat...).</summary>
    public int? DrumKey { get; set; }
    /// <summary>Force it tonal even if it sounds like a drum.</summary>
    public bool? Tonal { get; set; }
    /// <summary>Where the entry came from (game, song), for people reading the file.</summary>
    public string? Source { get; set; }
}

/// <summary>A library file: a list of sample entries. Files load in order and later ones win.</summary>
public sealed class LibraryFile
{
    public string? Description { get; set; }
    public List<LibraryEntry> Samples { get; set; } = new();
}

/// <summary>All the library files loaded, merged by sample fingerprint.</summary>
public sealed class InstrumentLibrary
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, LibraryEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    public List<string> LoadedFiles { get; } = new();
    public int Count => _entries.Count;

    public LibraryEntry? Find(string hash) => _entries.GetValueOrDefault(hash);

    /// <summary>A separate copy, so entries laid over it (a game's picks) leave this one alone.</summary>
    public InstrumentLibrary Copy()
    {
        var lib = new InstrumentLibrary();
        foreach (var e in _entries.Values)
            lib._entries[e.Hash] = new LibraryEntry
            {
                Hash = e.Hash, Name = e.Name, Program = e.Program, Transpose = e.Transpose, DrumKey = e.DrumKey, Tonal = e.Tonal, Source = e.Source,
            };
        lib.LoadedFiles.AddRange(LoadedFiles);
        return lib;
    }

    public void Add(LibraryEntry e)
    {
        if (string.IsNullOrWhiteSpace(e.Hash)) return;
        if (_entries.TryGetValue(e.Hash, out var old))
        {
            // A later file can override just one field (say, the program) and keep the rest.
            old.Name = e.Name ?? old.Name;
            old.Program = e.Program ?? old.Program;
            old.Transpose = e.Transpose ?? old.Transpose;
            old.DrumKey = e.DrumKey ?? old.DrumKey;
            old.Tonal = e.Tonal ?? old.Tonal;
            old.Source = e.Source ?? old.Source;
        }
        else _entries[e.Hash] = e;
    }

    public void LoadFile(string path)
    {
        var file = JsonSerializer.Deserialize<LibraryFile>(File.ReadAllText(path), Json)
            ?? throw new InvalidDataException($"{path} is not a library file.");
        foreach (var e in file.Samples) Add(e);
        LoadedFiles.Add(path);
    }

    /// <summary>Load every *.json in a folder (and its subfolders), in name order.</summary>
    public void LoadFolder(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var f in Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            LoadFile(f);
    }

    /// <summary>The folder for libraries a person makes: %APPDATA%\KitSPC2MIDI\library (or ~/.config/KitSPC2MIDI/library).</summary>
    public static string UserFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KitSPC2MIDI", "library");

    /// <summary>The libraries that ship with the app (next to it), then the user's own, then any extra files or folders.</summary>
    public static InstrumentLibrary LoadDefault(IEnumerable<string>? extra = null)
    {
        var lib = new InstrumentLibrary();
        lib.LoadFolder(Path.Combine(AppContext.BaseDirectory, "library"));
        lib.LoadFolder(UserFolder);
        foreach (var p in extra ?? Enumerable.Empty<string>())
        {
            if (Directory.Exists(p)) lib.LoadFolder(p);
            else lib.LoadFile(p);
        }
        return lib;
    }

    public static void Write(string path, LibraryFile file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(file, Json));
    }
}
