using System.Globalization;
using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Instruments;
using KitSpc2Midi.Core.Notation;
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
//     By default convert finds where the song loops: the MIDI is the intro plus the loop twice
//     (--loops N to change), the score is one pass with repeat signs. --seconds S turns this off
//     and plays a fixed length instead.
//   Sheet music (add --sheet): also writes "<name>.musicxml" and "<name> (quantized).mid".
//     --detail readable|balanced|detailed  where to land between reading and fidelity (default balanced):
//                                          readable  = voices merged into instrument parts, doublings and
//                                                      echoes left out, arpeggios as the note they land on,
//                                                      no grace notes or slide marks;
//                                          balanced  = the same parts, with grace notes, slides, arpeggio chords;
//                                          detailed  = every voice its own part, every ornament written out.
//     --keep-voices / --keep-doubles / --keep-echoes / --no-chords   adjust the part merging (custom)
//     --no-echo-hold / --echo-hold         write notes as long as the voice plays them, or as long as the
//                                          echo keeps them sounding (default: held in readable and balanced)
//     --meter N/D, --grid F, --units-per-beat N, --bar-offset N      force the time signature or grid
//                                          (F in 1/60 s steps, as KitsuNeSF2Midi)
//     --no-triplets, --no-swing, --no-realign, --arpeggios chord|last
//     --timing auto|exact|loose|0..0.45   how loosely notes are rounded onto beats and half beats
//                                          (auto, the default: loose for songs whose notes sit loosely
//                                          around a steady beat, by how well they fit the grid: under
//                                          90 % in readable, under 80 % in balanced; detailed: exact)
//     --staff auto|single, --part-staff "Name=mode", --split-at C4, --strict-split
//     --exclude "Voice 3,Drums"            leave voices (or score parts, by name) out of the score
//     --part-files                         also write each part as its own "<name> - <part>.musicxml"
//     --min-seconds N                      skip songs shorter than N seconds before they repeat or stop
//     --melody "Part name"                 lead with this part (by the name the converter gives it)
//     --no-melody                          keep the parts as they are; by default the part carrying the tune
//                                          is found and written first, named "Melody", at f over an mp band
//                                          (the score and the quantized MIDI only; the SNES MIDI is untouched)
//     --countermelody "Part name"|none     the second line that sings, written second at mf (by default
//                                          found when one stands out; none: no countermelody)
//   Hand-picked choices per game: a game file beside the archive ("tsp.rsn" -> "tsp.instruments.json"),
//   or "instruments.json" beside loose SPCs, is used automatically by convert, info and report. It holds
//   instruments per sample (as a library file, winning over libraries) and the melody part per song.
//     --game-file file.json                use this game file instead;  --no-game-file  ignore it
//   spc2midi pick    <file.rsn|file.spc> --track N|name [--sample 0D=33]... [--melody "Part name"|--melody auto]
//                                       [--countermelody "Part name"|none|auto]
//     Writes choices to the game file: --sample sets a sample's General MIDI program (by its number as
//     "info" lists it; =auto takes the pick back), --melody marks the song's melody part (auto: let it be found).
//     With nothing to set it lists the song's samples, parts and the choices already made.
//   spc2midi info    <file.spc>                        tags, and each sample: pitch, instrument, fingerprint
//   spc2midi library <file.spc|folder> [--out file.json]
//     Writes a starter library file listing every sample used, with the guessed instrument
//     filled in, ready to edit. Without --out it goes to the user library folder.
// Libraries load from "library" next to the program, then %APPDATA%\KitSPC2MIDI\library, then --library.
//   spc2midi notes   <file.spc> [--seconds S] [--voice N]   the notes found, voice by voice
//   spc2midi wav     <file.spc> [--seconds S] [--out file.wav]  the emulated audio, to check against a player
//   spc2midi report  <file.spc|file.rsn|folder> [--csv out.csv]
//     One line per song (every SPC, and every track in archives, folders searched): loop, tempo,
//     time signature, beat-grid fit, voices, notes and the instrument each voice was given.
//     Songs are worked on in parallel; a song that throws is reported, not fatal.
// Voices are numbered from 1.
// Anywhere an SPC goes, an .rsn file works too (a game's SPCs packed as a RAR archive; .rar, .zip
// and .7z open the same way), and folders are searched for both. convert and library take every
// song in it; info, notes and wav take one, picked with --track N (from 1) or --track name.
// "info" on an archive with no --track prints its info.txt and lists the songs.
// Songs converted from "game.rsn" are written to a "game" folder beside it unless --out is given.

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: spc2midi <convert|info|notes|library|wav|report|pick> <file.spc|file.rsn|folder> [--track N|name] [--seconds S] [--out path] [--voice N] [--no-bend] [--no-expression] [--no-snap]");
    return 1;
}

string command = args[0].ToLowerInvariant();
string path = args[1];
double? secondsArg = null;
string? outPath = null;
string? trackArg = null;
string? csvPath = null;
int? voiceArg = null;
bool bend = true, expression = true, snap = true, piano = false, keepDrums = false, soundfont = false;
var libraryPaths = new List<string>();
string? gameFileArg = null, melodyArg = null, counterArg = null;
bool useGameFile = true, leadWithMelody = true;
var samplePicks = new List<string>();
bool sheet = false, triplets = true, swing = true, realign = true, partFiles = false, strictSplit = false;
double? timing = null;
bool? keepDoubles = null, keepEchoes = null, chords = null, keepVoices = null, echoHold = null;
string detail = "balanced", arpeggios = "", staffArg = "auto";
double? gridFrames = null;
int? unitsPerBeat = null, beatsPerBar = null, barOffset = null;
int beatType = 4, loops = 2, splitAt = 60;
double minSeconds = 0;
var sheetExclude = new List<string>();
var partStaves = new Dictionary<string, StaffMode>(StringComparer.OrdinalIgnoreCase);
for (int i = 2; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--seconds": secondsArg = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--out": outPath = args[++i]; break;
        case "--csv": csvPath = args[++i]; break;
        case "--track": trackArg = args[++i]; break;
        case "--voice": voiceArg = int.Parse(args[++i]) - 1; break;
        case "--no-bend": bend = false; break;
        case "--no-expression": expression = false; break;
        case "--no-snap": snap = false; break;
        case "--piano": piano = true; break;
        case "--keep-drums": keepDrums = true; break;
        case "--soundfont": soundfont = true; break;
        case "--library": libraryPaths.Add(args[++i]); break;
        case "--sheet": sheet = true; break;
        case "--game-file": gameFileArg = args[++i]; break;
        case "--no-game-file": useGameFile = false; break;
        case "--melody": melodyArg = args[++i]; break;
        case "--countermelody": counterArg = args[++i]; break;
        case "--no-melody": leadWithMelody = false; break;
        case "--sample": samplePicks.Add(args[++i]); break;
        case "--detail": detail = args[++i].ToLowerInvariant(); break;
        case "--keep-doubles": keepDoubles = true; break;
        case "--keep-echoes": keepEchoes = true; break;
        case "--no-chords": chords = false; break;
        case "--no-echo-hold": echoHold = false; break;
        case "--echo-hold": echoHold = true; break;
        case "--keep-voices": keepVoices = true; break;
        case "--loops": loops = Math.Clamp(int.Parse(args[++i], CultureInfo.InvariantCulture), 1, 16); break;
        case "--no-triplets": triplets = false; break;
        case "--no-swing": swing = false; break;
        case "--no-realign": realign = false; break;
        case "--timing":
            {
                string t = args[++i].ToLowerInvariant();
                timing = t switch
                {
                    "auto" => double.NaN,
                    "exact" => 0,
                    "loose" => Quantizer.LooseTolerance,
                    _ => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v >= 0 && v <= BeatGrid.MaxTolerance ? v : null,
                };
                if (timing == null) { Console.Error.WriteLine($"--timing: auto, exact, loose or a number from 0 to {BeatGrid.MaxTolerance}"); return 1; }
                break;
            }
        case "--grid": gridFrames = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--units-per-beat": unitsPerBeat = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--bar-offset": barOffset = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--meter":
            {
                var m = args[++i].Split('/');
                beatsPerBar = int.Parse(m[0], CultureInfo.InvariantCulture);
                beatType = m.Length > 1 ? int.Parse(m[1], CultureInfo.InvariantCulture) : 4;
                if (beatType is not (4 or 8)) { Console.Error.WriteLine("--meter: the bottom number must be 4 or 8"); return 1; }
                break;
            }
        case "--arpeggios": arpeggios = args[++i].ToLowerInvariant(); break;
        case "--staff": staffArg = args[++i].ToLowerInvariant(); break;
        case "--part-staff":
            {
                var kv = args[++i].Split('=', 2);
                if (kv.Length != 2 || SpcSongExporter.ParseStaff(kv[1]) is not { } mode)
                { Console.Error.WriteLine("--part-staff: use \"Name=mode\", mode one of auto, treble, treble8va, bass, bass8vb, grand"); return 1; }
                partStaves[kv[0].Trim()] = mode;
                break;
            }
        case "--split-at":
            if (SpcSongExporter.ParseKey(args[++i]) is not { } splitKey) { Console.Error.WriteLine("--split-at: use a note like C4 or Bb3, or a MIDI key"); return 1; }
            splitAt = splitKey;
            break;
        case "--strict-split": strictSplit = true; break;
        case "--exclude": sheetExclude.AddRange(args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
        case "--part-files": partFiles = true; break;
        case "--min-seconds": minSeconds = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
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
                var picked = SpcSources.Pick(sources, trackArg);
                var spc = picked.Load();
                var gameInfo = GameFor(picked);
                var infoOptions = gameInfo == null ? options : options.WithLibrary(gameInfo.Over(library));
                Console.WriteLine($"Song:    {spc.SongTitle}");
                Console.WriteLine($"Game:    {spc.GameTitle}");
                Console.WriteLine($"Artist:  {spc.Artist}");
                Console.WriteLine($"Dumper:  {spc.Dumper}");
                Console.WriteLine($"Length:  {spc.PlaySeconds} s, fade {spc.FadeMillis} ms");
                var song = new SpcMidiConverter(infoOptions).ExtractNotes(SpcPlayer.Play(spc, SecondsFor(spc)));
                var log = song.Log;
                Console.WriteLine($"Library: {library.Count} samples from {library.LoadedFiles.Count} file(s)");
                if (gameInfo != null) Console.WriteLine($"Game:    {gameInfo.Samples.Count} sample pick(s) from {GameFilePath(picked)}");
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
                    Console.WriteLine($"      attack {f.AttackSeconds * 1000:F0} ms, held {held}, vibrato {f.Vibrato:P0}, note {f.NoteSeconds:F2} s, fundamental {f.Fundamental:P0}, brightness {f.Brightness:F1}, odd/even {f.OddEvenRatio:F1}, {f.CrossingsPerSecond:F0} crossings/s, loop {f.LoopPeriods:F1} periods after {f.PreLoopPeriods:F1}, median key {(f.MedianKey is int mk ? NoteName(mk) : "-")}");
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
        case "report":
            {
                var sources = SpcSources.Expand(path);
                if (trackArg != null) sources = new List<SpcSource> { SpcSources.Pick(sources, trackArg) };
                if (sources.Count == 0) { Console.Error.WriteLine($"No SPC files in {path}"); return 1; }
                var settings = Settings();
                var rows = new SongReport.Row[sources.Count];
                int done = 0;
                Parallel.For(0, sources.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
                {
                    rows[i] = SongReport.Run(sources[i], GameFor(sources[i]) is { } game ? game.For(settings, sources[i].Name) : settings);
                    int d = Interlocked.Increment(ref done);
                    Console.Error.Write($"\r{d}/{sources.Count}");
                });
                Console.Error.WriteLine();
                Console.WriteLine(SongReport.Header());
                foreach (var r in rows) Console.WriteLine(r.Line());
                Console.WriteLine();
                Console.WriteLine(SongReport.Summary(rows));
                if (csvPath != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(csvPath))!);
                    File.WriteAllLines(csvPath, new[] { SongReport.CsvHeader }.Concat(rows.Select(r => r.Csv())));
                    Console.WriteLine($"Wrote {csvPath}");
                }
                return 0;
            }
        case "pick":
            {
                var source = SpcSources.Pick(SpcSources.Expand(path), trackArg);
                var game = (useGameFile ? GameFor(source) : null) ?? new GameChoices();
                string where = GameFilePath(source);
                bool changed = false;
                foreach (var pick in samplePicks)
                {
                    var kv = pick.Split('=', 2);
                    int? program = kv.Length == 2 && kv[1].Trim().ToLowerInvariant() == "auto" ? null
                        : kv.Length == 2 && int.TryParse(kv[1], out int pr) && pr is >= 0 and <= 127 ? pr : -1;
                    if (kv.Length != 2 || program == -1 || !int.TryParse(kv[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int index))
                    { Console.Error.WriteLine("--sample: use \"0D=33\" (sample number as info lists it, General MIDI program 0-127, or auto)"); return 1; }
                    var spcFile = source.Load();
                    var played = SpcPlayer.Play(spcFile, Math.Min(SecondsFor(spcFile), 30));
                    var sample = played.Samples.All.FirstOrDefault(x => x.Index == index);
                    if (sample == null) { Console.Error.WriteLine($"{source.Name} has no sample {index:X2}"); return 1; }
                    game.SetProgram(sample.Hash, program, $"{source.Name} (sample {index:X2})");
                    Console.WriteLine($"Sample {index:X2}: {(program is int pp ? $"program {pp} {GeneralMidi.ProgramName(pp)}" : "back to the guess")}");
                    changed = true;
                }
                if (melodyArg != null)
                {
                    bool auto = melodyArg.Trim().ToLowerInvariant() == "auto";
                    game.SetMelody(source.Name, auto ? null : melodyArg.Trim());
                    Console.WriteLine(auto ? $"{source.Name}: melody found automatically" : $"{source.Name}: melody is \"{melodyArg.Trim()}\"");
                    changed = true;
                }
                if (counterArg != null)
                {
                    string c = counterArg.Trim();
                    bool auto = c.ToLowerInvariant() == "auto";
                    bool none = c.ToLowerInvariant() == "none";
                    game.SetCountermelody(source.Name, auto ? null : none ? "" : c);
                    Console.WriteLine(auto ? $"{source.Name}: countermelody found automatically" : none ? $"{source.Name}: no countermelody" : $"{source.Name}: countermelody is \"{c}\"");
                    changed = true;
                }
                if (changed)
                {
                    string saved = game.Save(source, gameFileArg);
                    Console.WriteLine($"Wrote {saved}");
                    return 0;
                }
                // Nothing to set: show what there is to choose from.
                var a = SpcSongExporter.Analyze(source.Load(), game.For(Settings(), source.Name));
                Console.WriteLine($"{source.Name}: {SpcSongExporter.Title(a.File, source.Name)}   game file: {where}{(File.Exists(where) ? "" : " (none yet)")}");
                Console.WriteLine("Samples (pick with --sample NN=program):");
                foreach (var (index, inst) in a.Song.Instruments.OrderBy(x => x.Key))
                {
                    if (a.Song.Features[index].Uses == 0) continue;
                    Console.WriteLine($"  {index:X2}  {inst.Describe(),-36} {(inst.FromLibrary ? "picked" : "guess: " + inst.Reason)}");
                }
                Console.WriteLine("Parts (pick with --melody \"name\", --countermelody \"name\"):");
                foreach (var p in a.Sheet.Parts)
                    Console.WriteLine($"  {(p.IsMelody ? "*" : p.IsCountermelody ? "+" : " ")} {p.SourceName ?? p.Name}"
                        + (p.IsMelody ? $"  (melody{(game.MelodyOf(source.Name) != null ? ", picked" : ", found")})" : "")
                        + (p.IsCountermelody ? $"  (countermelody{(game.CountermelodyOf(source.Name) != null ? ", picked" : ", found")})" : ""));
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

ExportSettings Settings()
{
    var level = detail switch { "readable" => DetailLevel.Readable, "detailed" => DetailLevel.Detailed, _ => DetailLevel.Balanced };
    var st = new ExportSettings
    {
        Seconds = secondsArg ?? 120,
        DetectLoop = secondsArg == null,
        MidiLoops = loops,
        Midi = options,
        WriteMusicXml = sheet,
        WriteQuantizedMidi = sheet,
        WritePartFiles = sheet && partFiles,
        WriteSoundFont = soundfont,
        MinSeconds = minSeconds,
        Sheet = new Quantizer.Options
        {
            UnitFrames = gridFrames, UnitsPerQuarter = unitsPerBeat, BeatsPerBar = beatsPerBar, BeatType = beatType,
            BarPhase = barOffset, Triplets = triplets, Swing = swing, Slips = false, Realign = realign,
        },
    };
    st.ApplyDetail(level);
    if (arpeggios != "") st.Sheet = new Quantizer.Options
    {
        UnitFrames = st.Sheet.UnitFrames, UnitsPerQuarter = st.Sheet.UnitsPerQuarter, BeatsPerBar = st.Sheet.BeatsPerBar, BeatType = st.Sheet.BeatType,
        BarPhase = st.Sheet.BarPhase, Triplets = st.Sheet.Triplets, Swing = st.Sheet.Swing, Slips = false, Realign = st.Sheet.Realign, Trills = st.Sheet.Trills,
        TimingTolerance = st.Sheet.TimingTolerance, LooseBelowFit = st.Sheet.LooseBelowFit,
        Arpeggios = arpeggios == "last" ? ArpeggioStyle.LastNote : ArpeggioStyle.Chord,
    };
    // --timing overrides the level's choice (NaN: decide per song, by the level's threshold).
    if (timing is double tt) st.Sheet = WithTiming(st.Sheet, double.IsNaN(tt) ? null : tt);
    if (keepVoices == true) { st.Arrange.MergeChords = false; st.Arrange.DropDoubles = false; st.Arrange.DropEchoes = false; st.Arrange.NameByInstrument = false; }
    if (keepDoubles == true) st.Arrange.DropDoubles = false;
    if (keepEchoes == true) st.Arrange.DropEchoes = false;
    if (chords == false) st.Arrange.MergeChords = false;
    if (echoHold is bool eh) st.Arrange.HoldThroughEcho = eh;
    st.LeadWithMelody = leadWithMelody;
    st.Notation.AutoGrandStaff = staffArg != "single";
    st.Notation.GrandStaffSplit = splitAt;
    if (strictSplit) st.Notation.GrandStaffBand = 0;
    foreach (var (name, mode) in partStaves) st.Staves[name] = mode;
    foreach (var name in sheetExclude) st.SheetExclude.Add(name);
    return st;
}

void Convert(SpcSource source, bool batch)
{
    var spc = source.Load();
    var settings = Settings();
    if (GameFor(source) is { } game) settings = game.For(settings, source.Name);
    if (melodyArg != null) settings.MelodyPart = melodyArg;
    if (counterArg != null) settings.CountermelodyPart = counterArg.Trim().ToLowerInvariant() == "none" ? "" : counterArg;
    string name = source.Name;
    // Loose SPCs get their MIDI beside them; songs from "game.rsn" go in a "game" folder beside it.
    string home = Path.GetDirectoryName(Path.GetFullPath(source.Path))!;
    if (source.ArchivePath != null) home = Path.Combine(home, Path.GetFileNameWithoutExtension(source.ArchivePath));
    string target = outPath == null ? Path.Combine(home, name + ".mid")
        : batch || Directory.Exists(outPath) ? Path.Combine(outPath, name + ".mid") : outPath;
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(target))!);
    string stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(target))!, Path.GetFileNameWithoutExtension(target));

    var a = SpcSongExporter.Analyze(spc, settings);
    if (SpcSongExporter.IsShort(a.Loop, settings.MinSeconds))
    {
        Console.WriteLine($"{name}: skipped, {SpcSongExporter.UniqueSeconds(a.Loop):F1} s before it {(a.Loop.Kind == LoopKind.Ends ? "stops" : "repeats")}");
        return;
    }
    var files = SpcSongExporter.Export(a, stem, settings);
    Console.WriteLine($"{name}: {SpcSongExporter.Title(spc, name)} ({a.Loop}, MIDI {a.MidiEnd:F0} s)");
    foreach (var c in a.Notes.Tonal.Where(c => c.Notes.Count > 0))
        Console.WriteLine($"  {c.Name,-10} {GeneralMidi.ProgramName(c.Program),-24} {c.Notes.Count(n => n.Start < a.MidiEnd),5} notes");
    foreach (var d in a.Notes.Drums.Where(d => d.Hits.Count > 0))
        Console.WriteLine($"  {d.Name,-10} {d.DistinctSounds + " sounds",-24} {d.Hits.Count(h => h.Start < a.MidiEnd),5} hits");
    if (sheet)
    {
        var q = a.Sheet;
        var g = q.Grid;
        string tempo = SpcSongExporter.TempoChanges(q) ?? $"{g.BeatBpm:F0}";
        Console.WriteLine($"  Score: {g.Meter}, {tempo} BPM, {SpcSongExporter.KeyName(q.KeyFifths, q.KeyIsMinor)}, grid fit {g.Fit:P0}, {q.OffGridNotes} notes off the grid");
        if (q.Shifts.Count > 0) Console.WriteLine($"    kept the beat across {q.Shifts.Count} spot(s) where the song slips off it (notes held a step long or short)");
        foreach (var x in a.Arrangement.Dropped) Console.WriteLine($"    left out: {x}");
        foreach (var x in a.Arrangement.Merged) Console.WriteLine($"    merged: {x}");
        Console.WriteLine($"    parts: {string.Join(", ", q.Parts.Select(p => p.IsMelody ? $"{p.Name} ({p.SourceName})" : p.Name))}");
    }
    foreach (var f in files) Console.WriteLine($"  -> {f}");
}

// The song's game file: --game-file, else the one beside it (or in app data), unless --no-game-file.
GameChoices? GameFor(SpcSource source)
{
    if (!useGameFile) return null;
    if (gameFileArg != null) return File.Exists(gameFileArg) ? GameChoices.Load(gameFileArg) : null;
    return GameChoices.Locate(source) is string p ? GameChoices.Load(p) : null;
}

string GameFilePath(SpcSource source) => gameFileArg ?? GameChoices.Locate(source) ?? GameChoices.PathBeside(source);

static string NoteName(double key)
{
    string[] names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
    int k = (int)Math.Round(key);
    return names[((k % 12) + 12) % 12] + (k / 12 - 1);
}

static Quantizer.Options WithTiming(Quantizer.Options o, double? tolerance) => new()
{
    UnitFrames = o.UnitFrames, UnitsPerQuarter = o.UnitsPerQuarter, BeatsPerBar = o.BeatsPerBar, BeatType = o.BeatType,
    BarPhase = o.BarPhase, Arpeggios = o.Arpeggios, Trills = o.Trills, Triplets = o.Triplets, Swing = o.Swing,
    Slips = o.Slips, Realign = o.Realign, TimingTolerance = tolerance, LooseBelowFit = o.LooseBelowFit,
};
