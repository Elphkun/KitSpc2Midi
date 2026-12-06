using System.Diagnostics;
using System.Globalization;
using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Instruments;
using KitSpc2Midi.Core.Spc;

/// <summary>The "report" command: a one-line health check per song, for tuning across a library.</summary>
internal static class SongReport
{
    internal sealed record Row(string Source, string Track, string Title, string Loop, double Intro, double LoopLength,
        double Bpm, string Meter, double Fit, int Voices, int Notes, int DrumHits, string Instruments, string Error, double Seconds, int TagSeconds = 0, int Tempos = 1, string Melody = "", int OutOfRange = 0, int RepeatTies = 0, string Countermelody = "")
    {
        public bool LoopFound => Loop is "loops" or "ends";

        public string Line() => Error.Length > 0
            ? $"{Track,-22} ERROR {Error}"
            : $"{Track,-22} {Cut(Title, 28),-28} {LoopText(),-22} {(TagSeconds > 0 ? TagSeconds + "s" : ""),5} {Bpm,6:F1}{(Tempos > 1 ? "~" + Tempos : ""),-3} {Meter,-5} {Fit,5:P0} {Voices,2}v {Notes,5}n {DrumHits,5}d  {Instruments}";

        private string LoopText() => Loop switch
        {
            "loops" => $"loop {Intro:F1}+{LoopLength:F1}s",
            "ends" => $"ends {Intro:F1}s",
            _ => "NO LOOP",
        };

        public string Csv() => string.Join(",", new[]
        {
            Q(Source), Q(Track), Q(Title), Loop, F(Intro), F(LoopLength), F(Bpm), Meter, F(Fit), Voices.ToString(), Notes.ToString(),
            DrumHits.ToString(), Q(Instruments), Q(Error), F(Seconds), TagSeconds.ToString(), Tempos.ToString(), Q(Melody), OutOfRange.ToString(), RepeatTies.ToString(), Q(Countermelody),
        });
    }

    public const string CsvHeader = "source,track,title,loop,intro_s,loop_s,bpm,meter,grid_fit,voices,notes,drum_hits,instruments,error,run_s,tag_s,tempos,melody,out_of_range,repeat_ties,countermelody";

    public static string Header() =>
        $"{"Track",-22} {"Title",-28} {"Loop",-22} {"Tag",5} {"BPM",6} {"Meter",-5} {"Fit",5} {"Vo",3} {"Notes",6} {"Drums",6}  Instruments (voice:program)";

    public static Row Run(SpcSource source, ExportSettings settings)
    {
        var sw = Stopwatch.StartNew();
        string src = source.ArchivePath != null ? Path.GetFileName(source.ArchivePath) : Path.GetFileName(Path.GetDirectoryName(source.Path) ?? "");
        try
        {
            var spc = source.Load();
            var a = SpcSongExporter.Analyze(spc, settings);
            var g = a.Sheet.Grid;
            var song = a.Song;
            var voices = new List<string>();
            for (int v = 0; v < 8; v++)
            {
                if (song.Log.KeyOns[v].Count == 0) continue;
                var vn = song.Voices.FirstOrDefault(x => x.Voice == v);
                if (vn == null || vn.NoteSamples.Count == 0) { voices.Add($"{v + 1}:drums"); continue; }
                int main = vn.NoteSamples.GroupBy(x => x).OrderByDescending(x => x.Count()).First().Key;
                var inst = song.Instruments[main];
                voices.Add($"{v + 1}:{inst.Program} {GeneralMidi.ProgramName(inst.Program)} [{main:X2}]");
            }
            int notes = a.Notes.Tonal.Sum(c => c.Notes.Count);
            int hits = a.Notes.Drums.Sum(d => d.Hits.Count);
            string loop = a.Loop.Kind switch { LoopKind.Loops => "loops", LoopKind.Ends => "ends", _ => "none" };
            double intro = a.Loop.Kind == LoopKind.Ends ? a.Loop.EndSeconds : a.Loop.StartSeconds;
            return new Row(src, source.Name, SpcSongExporter.Title(spc, source.Name), loop, intro, a.Loop.LengthSeconds,
                g.BeatBpm, g.Meter, g.Fit, voices.Count, notes, hits, string.Join("; ", voices), "", sw.Elapsed.TotalSeconds, spc.PlaySeconds, Math.Max(1, g.Sections.Count),
                a.Sheet.Parts.FirstOrDefault(p => p.IsMelody) is { } m ? $"{m.SourceName} ({m.Program})" : "",
                // Written notes the part's instrument couldn't play (a key read octaves off, say).
                a.Sheet.Parts.Where(p => !p.IsDrums).Sum(p => { var (lo, hi) = GeneralMidi.Range(p.Program); return p.Notes.Sum(n => n.Keys.Count(k => k < lo - 2 || k > hi + 2)); }),
                // Keys held over the end-repeat bar line, tied into the loop or left ringing.
                a.Sheet.Parts.Sum(p => p.Notes.Sum(n => n.TieOut.Count + n.LetRing.Count)),
                a.Sheet.Parts.FirstOrDefault(p => p.IsCountermelody) is { } c ? $"{c.SourceName} ({c.Program})" : "");
        }
        catch (Exception e)
        {
            return new Row(src, source.Name, "", "error", 0, 0, 0, "", 0, 0, 0, 0, "", $"{e.GetType().Name}: {e.Message}", sw.Elapsed.TotalSeconds);
        }
    }

    public static string Summary(IReadOnlyList<Row> rows)
    {
        var ok = rows.Where(r => r.Error.Length == 0).ToList();
        var worst = ok.OrderBy(r => r.Fit).Take(10).Select(r => $"{r.Track} {r.Fit:P0}");
        return string.Join(Environment.NewLine, new[]
        {
            $"{rows.Count} songs: {ok.Count(r => r.LoopFound)} loop/end found ({ok.Count(r => r.Loop == "loops")} loop, {ok.Count(r => r.Loop == "ends")} end), " +
            $"{ok.Count(r => r.Fit >= 0.5)} grid fit >= 50%, {ok.Count(r => r.Fit >= 0.8)} >= 80%, {rows.Count - ok.Count} exceptions",
            $"No loop: {string.Join(", ", ok.Where(r => !r.LoopFound).Select(r => r.Track))}",
            $"Lowest fit: {string.Join(", ", worst)}",
            $"Ties into the repeat: {ok.Sum(r => r.RepeatTies)} in {ok.Count(r => r.RepeatTies > 0)} songs; countermelody in {ok.Count(r => r.Countermelody.Length > 0)}",
            $"Most notes out of range: {string.Join(", ", ok.Where(r => r.OutOfRange > 0).OrderByDescending(r => r.OutOfRange).Take(10).Select(r => $"{r.Track} {r.OutOfRange}"))}",
        });
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
    private static string F(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
    private static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
}
