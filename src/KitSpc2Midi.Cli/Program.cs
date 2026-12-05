using System.Globalization;
using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Instruments;
using KitSpc2Midi.Core.SoundFont;
using KitSpc2Midi.Core.Spc;

// spc2midi command line tool.
//   spc2midi convert <file.spc|folder> [--seconds S] [--out file.mid|folder] [--no-bend] [--no-expression] [--no-snap]
//                    [--piano] [--keep-drums] [--library file.json|folder]... [--soundfont]
//     Writes "<name>.mid": one track per DSP voice, notes as played (the "detailed" end), each
//     sample written as the instrument the library names or the one guessed from its sound, and
//     drum samples moved to a drum track. --piano writes every voice as piano; --keep-drums
//     leaves drum samples in their voices as notes. --soundfont also writes "<name>.sf2" with the
//     song's own samples and "<name> (snes).mid" that plays with it.
//     Plays for the length in the file's tags (or 120 s) unless --seconds is given.
//   spc2midi info    <file.spc>                        tags, and each sample: pitch, instrument, fingerprint
//   spc2midi library <file.spc|folder> [--out file.json]
//     Writes a starter library file listing every sample used, with the guessed instrument
//     filled in, ready to edit. Without --out it goes to the user library folder.
// Libraries load from "library" next to the program, then %APPDATA%\KitSPC2MIDI\library, then --library.
//   spc2midi notes   <file.spc> [--seconds S] [--voice N]   the notes found, voice by voice
//   spc2midi wav     <file.spc> [--seconds S] [--out file.wav]  the emulated audio, to check against a player
// Voices are numbered from 1.
// Anywhere an SPC goes, an .rsn file works too (a game's SPCs packed as a RAR archive; .rar, .zip
// and .7z open the same way), and folders are searched for both. convert and library take every
// song in it; info, notes and wav take one, picked with --track N (from 1) or --track name.
// "info" on an archive with no --track prints its info.txt and lists the songs.
// Songs converted from "game.rsn" are written to a "game" folder beside it unless --out is given.

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: spc2midi <convert|info|notes|library|wav> <file.spc|file.rsn|folder> [--track N|name] [--seconds S] [--out path] [--voice N] [--no-bend] [--no-expression] [--no-snap]");
    return 1;
}

string command = args[0].ToLowerInvariant();
string path = args[1];
double? secondsArg = null;
string? outPath = null;
string? trackArg = null;
int? voiceArg = null;
bool bend = true, expression = true, snap = true, piano = false, keepDrums = false, soundfont = false;
var libraryPaths = new List<string>();
for (int i = 2; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--seconds": secondsArg = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--out": outPath = args[++i]; break;
        case "--track": trackArg = args[++i]; break;
        case "--voice": voiceArg = int.Parse(args[++i]) - 1; break;
        case "--no-bend": bend = false; break;
        case "--no-expression": expression = false; break;
        case "--no-snap": snap = false; break;
        case "--piano": piano = true; break;
        case "--keep-drums": keepDrums = true; break;
        case "--soundfont": soundfont = true; break;
        case "--library": libraryPaths.Add(args[++i]); break;
        default: Console.Error.WriteLine($"Unknown option {args[i]}"); return 1;
    }
}

double SecondsFor(SpcFile spc) => secondsArg ?? (spc.PlaySeconds > 0 ? spc.PlaySeconds : 120);
var library = InstrumentLibrary.LoadDefault(libraryPaths);
var options = new ConversionOptions
{
    PitchBend = bend, Expression = expression, Extraction = new ExtractionOptions { SnapTuning = snap },
    ForceProgram = piano ? 0 : null, KeepDrumsInVoices = keepDrums, Library = library,
};

try
{
    switch (command)
    {
        case "convert":
            {
                var sources = SpcSources.Expand(path);
                if (trackArg != null) sources = new List<SpcSource> { SpcSources.Pick(sources, trackArg) };
                if (sources.Count == 0) { Console.Error.WriteLine($"No SPC files in {path}"); return 1; }
                foreach (var source in sources) Convert(source, sources.Count > 1);
                return 0;
            }
        case "info":
            {
                var sources = SpcSources.Expand(path);
                if (trackArg == null && SpcArchive.IsArchive(path) && sources.Count != 1)
                {
                    var archive = SpcArchive.Open(path);
                    if (archive.Info != null) Console.WriteLine(archive.Info.TrimEnd() + Environment.NewLine);
                    Console.WriteLine($"{sources.Count} songs (pick one with --track N or --track name for details):");
                    for (int i = 0; i < sources.Count; i++)
                    {
                        var s = sources[i].Load();
                        Console.WriteLine($"  {i + 1,3}  {sources[i].Name,-16} {s.SongTitle,-32} {(s.PlaySeconds > 0 ? $"{s.PlaySeconds} s" : "")}");
                    }
                    return 0;
                }
                var spc = SpcSources.Pick(sources, trackArg).Load();
                Console.WriteLine($"Song:    {spc.SongTitle}");
                Console.WriteLine($"Game:    {spc.GameTitle}");
                Console.WriteLine($"Artist:  {spc.Artist}");
                Console.WriteLine($"Dumper:  {spc.Dumper}");
                Console.WriteLine($"Length:  {spc.PlaySeconds} s, fade {spc.FadeMillis} ms");
                var song = new SpcMidiConverter(options).ExtractNotes(SpcPlayer.Play(spc, SecondsFor(spc)));
                var log = song.Log;
                Console.WriteLine($"Library: {library.Count} samples from {library.LoadedFiles.Count} file(s)");
                Console.WriteLine();
                Console.WriteLine("Samples used (pitch = key at pitch $1000):");
                foreach (var s in log.Samples.All.OrderBy(s => s.Index))
                {
                    var t = song.Tunings[s.Index];
                    var f = song.Features[s.Index];
                    var inst = song.Instruments[s.Index];
                    string pitch = t.BaseKey is double k ? $"{NoteName(k)} ({k:F2}, snapped {t.Correction * 100:+0;-0} cents, clarity {s.Clarity:F2})" : "no clear pitch";
                    Console.WriteLine($"  {s.Index:X2}  {s.Pcm.Length,6} samples, {(s.Loops ? $"loops at {s.LoopStart}" : "one-shot"),-16} {f.Uses,5} key-ons  {pitch}");
                    Console.WriteLine($"      -> {inst.Describe()}{(inst.FromLibrary ? $" (library: {inst.Name})" : $" (guess: {inst.Reason})")}");
                    string held = f.HeldLevel is double h ? $"{h:P0}" : "-";
                    Console.WriteLine($"      attack {f.AttackSeconds * 1000:F0} ms, held {held}, vibrato {f.Vibrato:P0}, note {f.NoteSeconds:F2} s, fundamental {f.Fundamental:P0}, brightness {f.Brightness:F1}, odd/even {f.OddEvenRatio:F1}, {f.CrossingsPerSecond:F0} crossings/s, median key {(f.MedianKey is int mk ? NoteName(mk) : "-")}");
                    Console.WriteLine($"      fingerprint {s.Hash}");
                }
                Console.WriteLine();
                for (int v = 0; v < 8; v++)
                    Console.WriteLine($"  Voice {v + 1}: {log.KeyOns[v].Count} key-ons, samples {string.Join(" ", log.KeyOns[v].Select(k => k.Sample.ToString("X2")).Distinct())}");
                return 0;
            }
        case "library":
            {
                var files = SpcSources.Expand(path);
                if (trackArg != null) files = new List<SpcSource> { SpcSources.Pick(files, trackArg) };
                var entries = new Dictionary<string, LibraryEntry>();
                string game = "";
                foreach (var file in files)
                {
                    var spc = file.Load();
                    game = spc.GameTitle.Length > 0 ? spc.GameTitle : game;
                    var song = new SpcMidiConverter(options).ExtractNotes(SpcPlayer.Play(spc, SecondsFor(spc)));
                    foreach (var s in song.Log.Samples.All.OrderBy(s => s.Index))
                    {
                        if (entries.ContainsKey(s.Hash)) continue;
                        var inst = song.Instruments[s.Index];
                        entries[s.Hash] = new LibraryEntry
                        {
                            Hash = s.Hash,
                            Name = inst.Name,
                            Program = inst.IsDrum ? null : inst.Program,
                            DrumKey = inst.IsDrum ? inst.DrumKey : null,
                            Transpose = inst.Transpose != 0 ? inst.Transpose : null,
                            Source = $"{spc.Title} (sample {s.Index:X2})",
                        };
                    }
                    Console.WriteLine($"{file.Name}: {song.Log.Samples.All.Count} samples");
                }
                string name = string.Concat((game.Length > 0 ? game : Path.GetFileNameWithoutExtension(path)).Split(Path.GetInvalidFileNameChars()));
                string o = outPath ?? Path.Combine(InstrumentLibrary.UserFolder, name + ".json");
                InstrumentLibrary.Write(o, new LibraryFile
                {
                    Description = $"Samples from {(game.Length > 0 ? game : name)}. Edit names, programs (0-127), drumKey or transpose; delete entries to go back to guessing.",
                    Samples = entries.Values.ToList(),
                });
                Console.WriteLine($"Wrote {entries.Count} samples to {o}");
                return 0;
            }
        case "notes":
            {
                var spc = SpcSources.Pick(SpcSources.Expand(path), trackArg).Load();
                var song = new SpcMidiConverter(options).ExtractNotes(SpcPlayer.Play(spc, SecondsFor(spc)));
                foreach (var vn in song.Voices)
                {
                    if (voiceArg is int only && vn.Voice != only) continue;
                    Console.WriteLine($"Voice {vn.Voice + 1}{(vn.Noise ? " (noise)" : "")}: {vn.Notes.Count} notes");
                    for (int i = 0; i < vn.Notes.Count; i++)
                    {
                        var n = vn.Notes[i];
                        Console.WriteLine($"  {n.Start,8:F3}-{n.End,8:F3}  {NoteName(n.Key),-4} vol {n.PeakVolume,2}  sample {vn.NoteSamples[i]:X2}  {n.Points.Count} points");
                    }
                }
                return 0;
            }
        case "wav":
            {
                var source = SpcSources.Pick(SpcSources.Expand(path), trackArg);
                var spc = source.Load();
                var log = SpcPlayer.Play(spc, SecondsFor(spc), keepAudio: true);
                string o = outPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source.Path))!, source.Name + ".wav");
                SpcPlayer.WriteWav(o, log.Audio!);
                Console.WriteLine($"Wrote {o} ({log.Seconds:F0} s)");
                return 0;
            }
        default:
            Console.Error.WriteLine($"Unknown command {command}");
            return 1;
    }
}
catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

void Convert(SpcSource source, bool batch)
{
    var spc = source.Load();
    double seconds = SecondsFor(spc);
    var conv = new SpcMidiConverter(options);
    var song = conv.ExtractNotes(SpcPlayer.Play(spc, seconds));
    string name = source.Name;
    // Loose SPCs get their MIDI beside them; songs from "game.rsn" go in a "game" folder beside it.
    string home = Path.GetDirectoryName(Path.GetFullPath(source.Path))!;
    if (source.ArchivePath != null) home = Path.Combine(home, Path.GetFileNameWithoutExtension(source.ArchivePath));
    string target = outPath == null ? Path.Combine(home, name + ".mid")
        : batch || Directory.Exists(outPath) ? Path.Combine(outPath, name + ".mid") : outPath;
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
    var results = conv.Convert(song, spc.Title.Length > 0 ? spc.Title : name, target);
    Console.WriteLine($"{name}: {seconds:F0} s -> {target}");
    foreach (var r in results) Console.WriteLine($"  {r.Name,-18} {r.NoteCount,5} notes");
    if (soundfont)
    {
        string stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target))!, Path.GetFileNameWithoutExtension(target));
        var (presets, drums) = SongSoundFont.Write(song, spc.Title.Length > 0 ? spc.Title : name, stem + ".sf2", stem + " (snes).mid", options);
        Console.WriteLine($"  SoundFont: {presets} instruments, {drums} drums -> {stem}.sf2 + \"{Path.GetFileName(stem)} (snes).mid\"");
    }
}

static string NoteName(double key)
{
    string[] names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
    int k = (int)Math.Round(key);
    return names[((k % 12) + 12) % 12] + (k / 12 - 1);
}
