using System.Globalization;
using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Spc;

// spc2midi command line tool.
//   spc2midi convert <file.spc|folder> [--seconds S] [--out file.mid|folder] [--no-bend] [--no-expression] [--no-snap]
//     Writes "<name>.mid": one track per DSP voice, notes as played (the "detailed" end).
//     Plays for the length in the file's tags (or 120 s) unless --seconds is given.
//   spc2midi info    <file.spc>                        tags, and the samples the song uses with their detected pitch
//   spc2midi notes   <file.spc> [--seconds S] [--voice N]   the notes found, voice by voice
//   spc2midi wav     <file.spc> [--seconds S] [--out file.wav]  the emulated audio, to check against a player
// Voices are numbered from 1.

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: spc2midi <convert|info|notes|wav> <file.spc|folder> [--seconds S] [--out path] [--voice N] [--no-bend] [--no-expression] [--no-snap]");
    return 1;
}

string command = args[0].ToLowerInvariant();
string path = args[1];
double? secondsArg = null;
string? outPath = null;
int? voiceArg = null;
bool bend = true, expression = true, snap = true;
for (int i = 2; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--seconds": secondsArg = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
        case "--out": outPath = args[++i]; break;
        case "--voice": voiceArg = int.Parse(args[++i]) - 1; break;
        case "--no-bend": bend = false; break;
        case "--no-expression": expression = false; break;
        case "--no-snap": snap = false; break;
        default: Console.Error.WriteLine($"Unknown option {args[i]}"); return 1;
    }
}

double SecondsFor(SpcFile spc) => secondsArg ?? (spc.PlaySeconds > 0 ? spc.PlaySeconds : 120);
var options = new ConversionOptions { PitchBend = bend, Expression = expression, Extraction = new ExtractionOptions { SnapTuning = snap } };

try
{
    switch (command)
    {
        case "convert":
            {
                var files = Directory.Exists(path)
                    ? Directory.GetFiles(path, "*.spc").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList()
                    : new List<string> { path };
                foreach (var file in files) Convert(file, files.Count > 1);
                return 0;
            }
        case "info":
            {
                var spc = SpcFile.Load(path);
                Console.WriteLine($"Song:    {spc.SongTitle}");
                Console.WriteLine($"Game:    {spc.GameTitle}");
                Console.WriteLine($"Artist:  {spc.Artist}");
                Console.WriteLine($"Dumper:  {spc.Dumper}");
                Console.WriteLine($"Length:  {spc.PlaySeconds} s, fade {spc.FadeMillis} ms");
                var log = SpcPlayer.Play(spc, SecondsFor(spc));
                var tunings = new SpcNoteExtractor(options.Extraction).Tune(log);
                Console.WriteLine();
                Console.WriteLine("Samples used (pitch = key at pitch $1000):");
                foreach (var s in log.Samples.All.OrderBy(s => s.Index))
                {
                    var t = tunings[s.Index];
                    int uses = Enumerable.Range(0, 8).Sum(v => log.KeyOns[v].Count(k => k.Sample == s.Index));
                    string pitch = t.BaseKey is double k ? $"{NoteName(k)} ({k:F2}, snapped {t.Correction * 100:+0;-0} cents, clarity {s.Clarity:F2})" : "no clear pitch";
                    Console.WriteLine($"  {s.Index:X2}  {s.Pcm.Length,6} samples, {(s.Loops ? $"loops at {s.LoopStart}" : "one-shot"),-16} {uses,5} key-ons  {pitch}  [{s.Hash}]");
                }
                Console.WriteLine();
                for (int v = 0; v < 8; v++)
                    Console.WriteLine($"  Voice {v + 1}: {log.KeyOns[v].Count} key-ons, samples {string.Join(" ", log.KeyOns[v].Select(k => k.Sample.ToString("X2")).Distinct())}");
                return 0;
            }
        case "notes":
            {
                var spc = SpcFile.Load(path);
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
                var spc = SpcFile.Load(path);
                var log = SpcPlayer.Play(spc, SecondsFor(spc), keepAudio: true);
                string o = outPath ?? Path.ChangeExtension(path, ".wav");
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

void Convert(string file, bool batch)
{
    var spc = SpcFile.Load(file);
    double seconds = SecondsFor(spc);
    var conv = new SpcMidiConverter(options);
    var song = conv.ExtractNotes(SpcPlayer.Play(spc, seconds));
    string name = Path.GetFileNameWithoutExtension(file);
    string target = outPath == null ? Path.ChangeExtension(file, ".mid")
        : batch || Directory.Exists(outPath) ? Path.Combine(outPath, name + ".mid") : outPath;
    if (batch && outPath != null) Directory.CreateDirectory(outPath);
    var results = conv.Convert(song, spc.Title.Length > 0 ? spc.Title : name, target);
    Console.WriteLine($"{name}: {seconds:F0} s -> {target}");
    foreach (var r in results) Console.WriteLine($"  {r.Name,-18} {r.NoteCount,5} notes");
}

static string NoteName(double key)
{
    string[] names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
    int k = (int)Math.Round(key);
    return names[((k % 12) + 12) % 12] + (k / 12 - 1);
}
