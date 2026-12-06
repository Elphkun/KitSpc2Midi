using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Threading;
using KitSpc2Midi.Core.Instruments;
using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Notation;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Gui;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One song in the list: a loose .spc, or one inside an .rsn/.zip/.7z archive.</summary>
public sealed class SongItem : Observable
{
    private bool _checked = true;
    public required SpcSource Source { get; init; }
    /// <summary>A key for the song: the file, plus the song's name inside an archive.</summary>
    public string Key => Source.ArchivePath != null ? Source.Path + "|" + Source.Name : Source.Path;
    public string FileName => Source.Name;
    public required string Label { get; init; }
    public bool IsChecked { get => _checked; set => Set(ref _checked, value); }
}

/// <summary>One of the eight voices (or the drum track): what goes in the MIDI and the score.</summary>
public sealed class VoiceRow : Observable
{
    private bool _inMidi = true, _inSheet = true;
    private string _info = "";

    public required string Name { get; init; }
    public required IBrush Color { get; init; }
    public required MainViewModel Owner { get; init; }
    public bool InMidi { get => _inMidi; set => Set(ref _inMidi, value); }
    public bool InSheet { get => _inSheet; set => Set(ref _inSheet, value); }
    /// <summary>Instrument, note count, and which score part it went to (or why it was left out).</summary>
    public string Info { get => _info; set => Set(ref _info, value); }

    /// <summary>Export only this voice (MIDI and score); pressed again, export every voice.</summary>
    public void Only() => Owner.SoloVoice(this);
}

/// <summary>One part of the score, with its staff layout.</summary>
public sealed class PartRow : Observable
{
    private int _staff;
    private string _info = "";
    private bool _melody, _counter;
    internal bool Syncing;
    public required string Name { get; init; }
    /// <summary>The arranger's name for the part (what a melody pick is saved as).</summary>
    public required string SourceName { get; init; }
    public MainViewModel? Owner { get; init; }
    /// <summary>The part leading the score. Ticking another part picks it for this song (saved for the game).</summary>
    public bool IsMelody
    {
        get => _melody;
        set { if (Set(ref _melody, value) && !Syncing) Owner?.PickMelody(this, value); }
    }
    public bool CanBeMelody => !IsDrums;
    /// <summary>The second line that sings, written after the melody at mf. Ticking another part picks it for this song.</summary>
    public bool IsCountermelody
    {
        get => _counter;
        set { if (Set(ref _counter, value) && !Syncing) Owner?.PickCountermelody(this, value); }
    }
    public required bool IsDrums { get; init; }
    public required IBrush Color { get; init; }
    /// <summary>Index into <see cref="StaffChoices"/>; same order as <see cref="StaffMode"/>.</summary>
    public int Staff { get => _staff; set => Set(ref _staff, value); }
    public bool CanChooseStaff => !IsDrums;
    public string Info { get => _info; set => Set(ref _info, value); }
    public static string[] StaffChoices { get; } = { "Auto", "Treble", "Treble 8va", "Bass", "Grand staff", "Bass 8vb" };
}

/// <summary>
/// One sample the song plays as notes, and the instrument it's written as. Picking one saves it
/// for the whole game (by the sample's fingerprint), so every song using the sample follows.
/// </summary>
public sealed class SampleRow : Observable
{
    private int _choice;
    internal bool Syncing;
    public required int Index { get; init; }
    public required string Hash { get; init; }
    public required string Label { get; init; }
    public required MainViewModel Owner { get; init; }
    /// <summary>"Automatic (...)", then the 128 General MIDI programs.</summary>
    public required List<string> Choices { get; init; }
    /// <summary>0 = automatic, else program + 1.</summary>
    public int Choice
    {
        get => _choice;
        set { if (Set(ref _choice, Math.Max(0, value)) && !Syncing) Owner.PickInstrument(this); }
    }
    public static List<string> ChoicesWith(string automatic) =>
        new[] { $"Automatic ({automatic})" }.Concat(Enumerable.Range(0, 128).Select(p => $"{p} {GeneralMidi.ProgramName(p)}")).ToList();
}

/// <summary>A grid step the user can try with one click.</summary>
public sealed record StepSuggestion(double Frames, double Fit, MainViewModel Owner)
{
    public string Label => $"{Frames:0.##} ({Fit:P0})";
    public void Apply() => Owner.UseStep(Frames);
}

public sealed class MainViewModel : Observable
{
    private string _folder = "";
    private string _info = "Open an SPC file or a folder of them (or drop one on the window) to start.";
    private SongItem? _selected;
    private SpcFile? _spc;
    private decimal _seconds = 120;
    private bool _detectLoop = true;
    private decimal _midiLoops = 2;

    // 0 Readable, 1 Balanced, 2 Detailed, 3 Custom: the slider.
    private double _detail;
    private bool _grace = true, _articulations = true, _arpeggioLast = true, _autoGrand = true, _trills = true;
    private bool _dropDoubles = true, _dropEchoes = true, _mergeChords = true, _byInstrument = true, _holdEcho = true;
    private bool _triplets = true, _swing = true, _realign = true, _keepRunsTogether = true;
    private int _splitAt = 3;
    private int _timing;
    private double _dynamics = 9;
    private bool _applyingPreset;
    private bool _leadMelody = true;

    // Hand-picked instruments and melody for the selected song's game (see GameChoices).
    private GameChoices _game = new();
    private bool _reextract;
    private readonly InstrumentLibrary? _library = LoadLibrary();

    private bool _autoGrid = true;
    private decimal _gridFrames = 6;
    private int _unitsPerBeat, _beats;
    private bool _autoBarOffset = true;
    private decimal _barOffset;
    private bool _showingDetected;

    private bool _bend = true, _expression = true, _keepDrums, _snap = true;
    private string _outputFolder = "";
    private bool _writeMidi = true, _writeXml = true, _writeQMidi = true, _writePartFiles, _writeSf2;

    private string _detected = "", _arrangement = "", _status = "";
    private bool _busy;
    private SpcAnalysis? _analysis;

    // The emulation is cached; changing score options only re-quantizes.
    private (string path, double seconds, bool detect, bool keepDrums, bool snap)? _cachedKey;
    private SpcAnalysis? _cached;
    private int _version;
    private readonly DispatcherTimer _debounce;

    public static readonly IBrush[] Palette =
    {
        new SolidColorBrush(Color.Parse("#4E79A7")), new SolidColorBrush(Color.Parse("#E15759")),
        new SolidColorBrush(Color.Parse("#59A14F")), new SolidColorBrush(Color.Parse("#B07AA1")),
        new SolidColorBrush(Color.Parse("#F28E2B")), new SolidColorBrush(Color.Parse("#76B7B2")),
        new SolidColorBrush(Color.Parse("#EDC948")), new SolidColorBrush(Color.Parse("#9C755F")),
        new SolidColorBrush(Color.Parse("#888888")),
    };

    public MainViewModel()
    {
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };
        // Start on Readable, with its options set.
        _detail = 3;
        Detail = 0;
    }

    public ObservableCollection<SongItem> Songs { get; } = new();
    public ObservableCollection<VoiceRow> Voices { get; } = new();
    public ObservableCollection<PartRow> Parts { get; } = new();
    public ObservableCollection<SampleRow> Samples { get; } = new();
    public bool HasSamples => Samples.Count > 0;

    private static InstrumentLibrary? LoadLibrary()
    {
        try { return InstrumentLibrary.LoadDefault(); }
        catch (Exception) { return null; }   // a broken library file shouldn't stop the app
    }

    /// <summary>Lead the score with the melody: first, named "Melody", f over an mp band.</summary>
    public bool LeadWithMelody { get => _leadMelody; set { if (Set(ref _leadMelody, value)) Schedule(); } }
    /// <summary>Where the selected song's picks are kept.</summary>
    public string GameFileText => SelectedSong == null ? "" :
        GameChoices.Locate(SelectedSong.Source) is string p ? "Saved for the game in " + p
        : "Picks are saved for the whole game in " + GameChoices.PathBeside(SelectedSong.Source);

    /// <summary>Use (or stop using) a part as the song's melody, and save the choice for the game.</summary>
    public void PickMelody(PartRow row, bool on)
    {
        if (SelectedSong == null) return;
        string song = SelectedSong.FileName;
        bool picked = _game.MelodyOf(song) != null;
        // Ticking a part picks it. Unticking a picked melody goes back to finding it; unticking
        // the one found means no melody at all (saved as an empty name).
        _game.SetMelody(song, on ? row.SourceName : picked && _game.MelodyOf(song) != "" ? null : "");
        SaveGame();
        Schedule();
    }

    /// <summary>Use (or stop using) a part as the song's countermelody, and save the choice for the game.</summary>
    public void PickCountermelody(PartRow row, bool on)
    {
        if (SelectedSong == null) return;
        string song = SelectedSong.FileName;
        bool picked = _game.CountermelodyOf(song) != null;
        // As with the melody: ticking picks; unticking a pick goes back to finding one, unticking
        // the one found means none.
        _game.SetCountermelody(song, on ? row.SourceName : picked && _game.CountermelodyOf(song) != "" ? null : "");
        SaveGame();
        Schedule();
    }

    /// <summary>Write a sample's instrument (or automatic) to the game file and redo the notes.</summary>
    public void PickInstrument(SampleRow row)
    {
        if (SelectedSong == null) return;
        _game.SetProgram(row.Hash, row.Choice == 0 ? null : row.Choice - 1, $"{SelectedSong.FileName} (sample {row.Index:X2})");
        SaveGame();
        _reextract = true;
        Schedule();
    }

    private void SaveGame()
    {
        if (SelectedSong == null) return;
        try { Status = "Saved to " + _game.Save(SelectedSong.Source); }
        catch (Exception e) { Status = "Couldn't save the picks: " + e.Message; }
        OnPropertyChanged(nameof(GameFileText));
    }

    private static GameChoices LoadGame(SpcSource source)
    {
        try { return GameChoices.LoadFor(source); }
        catch (Exception) { return new GameChoices(); }
    }

    /// <summary>The settings for one song: its game's picks laid over the shared ones.</summary>
    private static ExportSettings ForSong(ExportSettings s, SpcSource source, GameChoices? game = null) =>
        (game ?? LoadGame(source)).For(s, source.Name);

    public string Folder { get => _folder; private set => Set(ref _folder, value); }
    public string Info { get => _info; private set => Set(ref _info, value); }
    public bool HasFile => Songs.Count > 0;

    public SongItem? SelectedSong
    {
        get => _selected;
        set { if (Set(ref _selected, value)) { if (Listening) StopListening(); LoadSelected(); Schedule(); } }
    }
    public decimal Seconds { get => _seconds; set { if (Set(ref _seconds, Math.Clamp(value, 5, 900))) Schedule(); } }
    public bool DetectLoop
    {
        get => _detectLoop;
        set { if (Set(ref _detectLoop, value)) { OnPropertyChanged(nameof(LengthLabel)); Schedule(); } }
    }
    public decimal MidiLoops { get => _midiLoops; set { if (Set(ref _midiLoops, Math.Clamp(value, 1, 4))) Schedule(); } }
    public string LengthLabel => DetectLoop ? "Length if no loop is found (seconds)" : "Length (seconds)";

    // ---- Score detail: the slider ----
    public static string[] DetailNames { get; } = { "Readable", "Balanced", "Detailed", "Custom" };
    public double Detail
    {
        get => _detail;
        set
        {
            value = Math.Round(Math.Clamp(value, 0, 3));
            if (!Set(ref _detail, value)) return;
            OnPropertyChanged(nameof(DetailText));
            if (value == 3) return;
            var level = (DetailLevel)(int)value;
            var s = new ExportSettings();
            s.ApplyDetail(level);
            _applyingPreset = true;
            GraceNotes = s.Notation.GraceNotes;
            Articulations = s.Notation.Articulations;
            Dynamics = s.Notation.DynamicsWindow;
            ArpeggioLastNote = s.Sheet.Arpeggios == ArpeggioStyle.LastNote;
            TrillMarks = s.Sheet.Trills;
            NoteTiming = s.Sheet.TimingTolerance == 0 ? 0 : s.Sheet.LooseBelowFit >= Quantizer.ReadableLooseFit ? 2 : 1;
            DropDoubles = s.Arrange.DropDoubles;
            DropEchoes = s.Arrange.DropEchoes;
            MergeChords = s.Arrange.MergeChords;
            NameByInstrument = s.Arrange.NameByInstrument;
            HoldThroughEcho = s.Arrange.HoldThroughEcho;
            _applyingPreset = false;
            Schedule();
        }
    }
    public string DetailText => DetailNames[(int)Detail] + ((int)Detail switch
    {
        0 => ": a clean page to read and play. Copies and echoes left out, chords merged, arpeggios as their landing note.",
        1 => ": the same parts, with grace notes, slides and arpeggio chords.",
        2 => ": every voice its own part, every ornament written out.",
        _ => ": your own mix of the options below.",
    });
    public bool GraceNotes { get => _grace; set => SetDetail(ref _grace, value); }
    public bool Articulations { get => _articulations; set => SetDetail(ref _articulations, value); }
    public double Dynamics { get => _dynamics; set => SetDetail(ref _dynamics, Math.Round(value)); }
    public bool ArpeggioLastNote { get => _arpeggioLast; set => SetDetail(ref _arpeggioLast, value); }
    public bool TrillMarks { get => _trills; set => SetDetail(ref _trills, value); }
    /// <summary>How loosely notes are rounded onto the beat: an index into <see cref="TimingChoices"/>.</summary>
    public int NoteTiming { get => _timing; set => SetDetail(ref _timing, Math.Max(0, value)); }
    public static string[] TimingChoices { get; } = { "Exact", "Loose for loosely played songs", "Loose unless squarely on the beat", "Always loose" };
    private static readonly double?[] TimingValues = { 0, null, null, Quantizer.LooseTolerance };
    public bool DropDoubles { get => _dropDoubles; set => SetDetail(ref _dropDoubles, value); }
    public bool DropEchoes { get => _dropEchoes; set => SetDetail(ref _dropEchoes, value); }
    public bool MergeChords { get => _mergeChords; set => SetDetail(ref _mergeChords, value); }
    public bool NameByInstrument { get => _byInstrument; set => SetDetail(ref _byInstrument, value); }
    public bool HoldThroughEcho { get => _holdEcho; set => SetDetail(ref _holdEcho, value); }
    public string DynamicsText => Dynamics == 0 ? "off" : Dynamics == 1 ? "every change" : $"smoothed over {Dynamics} notes";

    private void SetDetail<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!Set(ref field, value, name)) return;
        OnPropertyChanged(nameof(DynamicsText));
        if (!_applyingPreset)
        {
            _detail = 3;
            OnPropertyChanged(nameof(Detail));
            OnPropertyChanged(nameof(DetailText));
            Schedule();
        }
    }

    public bool AutoGrandStaff { get => _autoGrand; set { if (Set(ref _autoGrand, value)) Schedule(); } }
    public int SplitAt { get => _splitAt; set { if (Set(ref _splitAt, value)) Schedule(); } }
    public static string[] SplitChoices { get; } = { "G3", "A3", "B3", "C4 (middle C)", "D4", "E4" };
    private static readonly int[] SplitKeys = { 55, 57, 59, 60, 62, 64 };
    public bool KeepRunsTogether { get => _keepRunsTogether; set { if (Set(ref _keepRunsTogether, value)) Schedule(); } }

    // ---- Rhythm grid ----
    public bool Triplets { get => _triplets; set { if (Set(ref _triplets, value)) Schedule(); } }
    public bool Swing { get => _swing; set { if (Set(ref _swing, value)) Schedule(); } }
    public bool Realign { get => _realign; set { if (Set(ref _realign, value)) Schedule(); } }
    public bool AutoGrid { get => _autoGrid; set { if (Set(ref _autoGrid, value)) Schedule(); } }
    /// <summary>The grid step in 1/60 s. Shows what was detected; typing a value turns AutoGrid off.</summary>
    public decimal GridFrames
    {
        get => _gridFrames;
        set
        {
            if (!Set(ref _gridFrames, value) || _showingDetected) return;
            if (AutoGrid) { _autoGrid = false; OnPropertyChanged(nameof(AutoGrid)); }
            Schedule();
        }
    }
    public ObservableCollection<StepSuggestion> Suggestions { get; } = new();
    public bool HasSuggestions => Suggestions.Count > 0;
    public void UseStep(double frames) => GridFrames = Math.Round((decimal)frames, 3);
    public static string[] UnitsPerBeatChoices { get; } = { "Auto", "1 (quarter)", "2 (eighth)", "4 (sixteenth)", "8 (32nd)" };
    public int UnitsPerBeat { get => _unitsPerBeat; set { if (Set(ref _unitsPerBeat, value)) Schedule(); } }
    public static string[] BeatChoices { get; } = { "Auto", "2/4", "3/4", "4/4", "5/4", "6/4", "7/4", "6/8", "9/8", "12/8" };
    private static readonly (int beats, int type)[] Meters = { (0, 4), (2, 4), (3, 4), (4, 4), (5, 4), (6, 4), (7, 4), (6, 8), (9, 8), (12, 8) };
    public int Beats { get => _beats; set { if (Set(ref _beats, value)) Schedule(); } }
    public bool AutoBarOffset { get => _autoBarOffset; set { if (Set(ref _autoBarOffset, value)) Schedule(); } }
    public decimal BarOffset
    {
        get => _barOffset;
        set
        {
            if (!Set(ref _barOffset, value) || _showingDetected) return;
            if (AutoBarOffset) { _autoBarOffset = false; OnPropertyChanged(nameof(AutoBarOffset)); }
            Schedule();
        }
    }
    public void ResetGrid()
    {
        _autoGrid = true; _autoBarOffset = true; _unitsPerBeat = 0; _beats = 0;
        OnPropertyChanged(nameof(AutoGrid)); OnPropertyChanged(nameof(AutoBarOffset));
        OnPropertyChanged(nameof(UnitsPerBeat)); OnPropertyChanged(nameof(Beats));
        Schedule();
    }

    // ---- MIDI ----
    public bool PitchBend { get => _bend; set => Set(ref _bend, value); }
    public bool Expression { get => _expression; set => Set(ref _expression, value); }
    /// <summary>Keep drum samples on their voices instead of a drum track (needs the song analysed again).</summary>
    public bool KeepDrumsInVoices { get => _keepDrums; set { if (Set(ref _keepDrums, value)) Schedule(); } }
    /// <summary>Snap each sample's tuning to the nearest semitone the song actually uses.</summary>
    public bool SnapTuning { get => _snap; set { if (Set(ref _snap, value)) Schedule(); } }

    // ---- Output ----
    public string OutputFolder { get => _outputFolder; set => Set(ref _outputFolder, value); }
    public bool WriteMidi { get => _writeMidi; set => Set(ref _writeMidi, value); }
    public bool WriteMusicXml { get => _writeXml; set => Set(ref _writeXml, value); }
    public bool WriteQuantizedMidi { get => _writeQMidi; set => Set(ref _writeQMidi, value); }
    public bool WritePartFiles { get => _writePartFiles; set => Set(ref _writePartFiles, value); }
    public bool WriteSoundFont { get => _writeSf2; set => Set(ref _writeSf2, value); }

    public void SoloVoice(VoiceRow row)
    {
        bool alreadyAlone = Voices.All(c => (c == row) == c.InSheet && (c == row) == c.InMidi);
        foreach (var c in Voices) { c.InMidi = alreadyAlone || c == row; c.InSheet = alreadyAlone || c == row; }
    }
    public void AllVoices() { foreach (var c in Voices) { c.InMidi = true; c.InSheet = true; } }

    public string Detected { get => _detected; private set => Set(ref _detected, value); }
    public string Arrangement { get => _arrangement; private set => Set(ref _arrangement, value); }
    public string Status { get => _status; set => Set(ref _status, value); }
    public bool Busy { get => _busy; private set => Set(ref _busy, value); }
    public SpcAnalysis? Analysis { get => _analysis; private set => Set(ref _analysis, value); }

    private CancellationTokenSource? _exportCancel;
    public bool Exporting => _exportCancel != null;
    public string ExportButtonText => Exporting ? "Cancel export" : "Export checked songs";
    public void CancelExport()
    {
        if (_exportCancel is not { IsCancellationRequested: false } c) return;
        c.Cancel();
        Status = "Cancelling after this song...";
    }

    /// <summary>
    /// Open an .spc file (its whole folder goes in the list, with this one selected), an
    /// archive (.rsn, .zip, .7z: every song in it), or a folder of SPCs and archives.
    /// </summary>
    public void Open(string path)
    {
        if (Listening) StopListening();
        bool archive = File.Exists(path) && SpcArchive.IsArchive(path);
        string folder = Directory.Exists(path) || archive ? path : Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        List<SpcSource> sources;
        try { sources = SpcSources.Expand(folder); }
        catch (Exception e) { Status = $"Can't open {Path.GetFileName(path)}: {e.Message}"; return; }
        if (sources.Count == 0) { Status = $"No SPC songs in {folder}."; return; }
        Folder = folder;
        _cached = null; _cachedKey = null;
        Voices.Clear(); Parts.Clear(); Samples.Clear();
        Songs.Clear();
        foreach (var src in sources)
        {
            string label = src.Name;
            try
            {
                var spc = src.Load();
                if (spc.SongTitle.Length > 0) label += "   " + spc.SongTitle;
                if (spc.PlaySeconds > 0) label += $"   {spc.PlaySeconds / 60}:{spc.PlaySeconds % 60:D2}";
            }
            catch (Exception) { label += "   (can't read)"; }
            Songs.Add(new SongItem { Source = src, Label = label });
        }
        if (OutputFolder.Length == 0)
            OutputFolder = archive ? Path.GetDirectoryName(Path.GetFullPath(path)) ?? "" : Directory.Exists(path) ? path : folder;
        OnPropertyChanged(nameof(HasFile));
        SelectedSong = Songs.FirstOrDefault(s => s.Source.ArchivePath == null && string.Equals(s.Source.Path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) ?? Songs[0];
        Status = $"Opened {Path.GetFileName(folder.TrimEnd('/', '\\'))} ({Songs.Count} songs).";
    }

    private void LoadSelected()
    {
        _spc = null;
        _game = SelectedSong == null ? new GameChoices() : LoadGame(SelectedSong.Source);
        OnPropertyChanged(nameof(GameFileText));
        if (SelectedSong == null) return;
        try
        {
            _spc = SelectedSong.Source.Load();
            var n = _spc;
            Info = string.Join("   ·   ", new[] { n.GameTitle, n.SongTitle, n.Artist, n.Dumper.Length > 0 ? "dumped by " + n.Dumper : "" }
                .Where(x => x.Length > 0).DefaultIfEmpty(SelectedSong.FileName));
        }
        catch (Exception e) { Status = $"Can't read {SelectedSong.FileName}: {e.Message}"; }
    }

    public void SelectAll(bool on) { foreach (var s in Songs) s.IsChecked = on; }

    private void Schedule() { _debounce.Stop(); _debounce.Start(); }

    private void RowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VoiceRow.InSheet) or nameof(PartRow.Staff)) Schedule();
    }

    public ExportSettings BuildSettings()
    {
        var s = new ExportSettings
        {
            Seconds = (double)Seconds,
            DetectLoop = DetectLoop,
            MidiLoops = (int)MidiLoops,
            Midi = new ConversionOptions
            {
                PitchBend = PitchBend,
                Expression = Expression,
                KeepDrumsInVoices = KeepDrumsInVoices,
                Library = _library,
                ExcludeChannels = Voices.Where(c => !c.InMidi).Select(c => c.Name).ToHashSet(),
                Extraction = new ExtractionOptions { SnapTuning = SnapTuning },
            },
            Sheet = new Quantizer.Options
            {
                UnitFrames = AutoGrid ? null : (double)GridFrames,
                UnitsPerQuarter = UnitsPerBeat == 0 ? null : new[] { 0, 1, 2, 4, 8 }[UnitsPerBeat],
                BeatsPerBar = Beats == 0 ? null : Meters[Beats].beats,
                BeatType = Meters[Beats].type,
                BarPhase = AutoBarOffset ? null : (int)BarOffset,
                Arpeggios = ArpeggioLastNote ? ArpeggioStyle.LastNote : ArpeggioStyle.Chord,
                Trills = TrillMarks,
                TimingTolerance = TimingValues[Math.Clamp(NoteTiming, 0, TimingValues.Length - 1)],
                LooseBelowFit = NoteTiming == 2 ? Quantizer.ReadableLooseFit : Quantizer.LooseFit,
                Triplets = Triplets,
                Swing = Swing,
                Slips = false,
                Realign = Realign,
            },
            Notation = new NotationOptions
            {
                GraceNotes = GraceNotes,
                Articulations = Articulations,
                DynamicsWindow = (int)Dynamics,
                AutoGrandStaff = AutoGrandStaff,
                GrandStaffSplit = SplitKeys[Math.Clamp(SplitAt, 0, SplitKeys.Length - 1)],
                GrandStaffBand = KeepRunsTogether ? 4 : 0,
            },
            Arrange = new ArrangeOptions { DropDoubles = DropDoubles, DropEchoes = DropEchoes, MergeChords = MergeChords, NameByInstrument = NameByInstrument, HoldThroughEcho = HoldThroughEcho },
            WriteMidi = WriteMidi,
            WriteMusicXml = WriteMusicXml,
            WriteQuantizedMidi = WriteQuantizedMidi && WriteMusicXml,
            WritePartFiles = WritePartFiles && WriteMusicXml,
            WriteSoundFont = WriteSoundFont,
            LeadWithMelody = LeadWithMelody,
        };
        foreach (var c in Voices) if (!c.InSheet) s.SheetExclude.Add(c.Name);
        foreach (var p in Parts) if (p.Staff != 0) s.Staves[p.Name] = (StaffMode)p.Staff;
        return s;
    }

    private static (string, double, bool, bool, bool) EmulationKey(string path, ExportSettings s) =>
        (path, s.DetectLoop ? -1 : s.Seconds, s.DetectLoop, s.Midi.KeepDrumsInVoices, s.Midi.Extraction.SnapTuning);

    /// <summary>Re-run the selected song with the current settings, off the UI thread.</summary>
    private void Refresh()
    {
        if (_spc == null || SelectedSong == null) return;
        var spc = _spc;
        var item = SelectedSong;
        var settings = ForSong(BuildSettings(), item.Source, _game);
        var key = EmulationKey(item.Key, settings);
        var cached = _cachedKey == key ? _cached : null;
        bool reextract = _reextract && cached != null;
        _reextract = false;
        int version = ++_version;
        Busy = true;
        Status = cached == null ? $"Playing {item.FileName}..." : "Updating the score...";

        Task.Run(() => cached == null ? SpcSongExporter.Analyze(spc, settings)
                : reextract ? SpcSongExporter.Reextract(cached, settings) : SpcSongExporter.Requantize(cached, settings))
            .ContinueWith(t => Dispatcher.UIThread.Post(() =>
        {
            if (version != _version) return;
            Busy = false;
            if (t.Exception != null) { Status = "Analysis failed: " + t.Exception.GetBaseException().Message; return; }
            var a = t.Result;
            _cached = a; _cachedKey = key;
            UpdateRows(a, settings);
            Analysis = a;
            ShowDetected(a, settings);
            Status = $"{item.FileName} ready.";
        }));
    }

    private void ShowDetected(SpcAnalysis a, ExportSettings settings)
    {
        var q = a.Sheet;
        _showingDetected = true;
        if (AutoGrid) GridFrames = Math.Round((decimal)q.Grid.StepFrames, 3);
        int stepsPerBar = q.Grid.UnitsPerBar / q.Grid.StraightStep;
        if (AutoBarOffset) BarOffset = ((q.Grid.BarPhase / q.Grid.StraightStep % stepsPerBar) + stepsPerBar) % stepsPerBar;
        _showingDetected = false;
        if (AutoGrid)
        {
            Suggestions.Clear();
            foreach (var (frames, fit) in q.Grid.Alternatives.Take(4))
                if (Math.Abs(frames - q.Grid.StepFrames) > 0.01)
                    Suggestions.Add(new StepSuggestion(frames, fit, this));
            OnPropertyChanged(nameof(HasSuggestions));
        }
        var tempo = SpcSongExporter.TempoChanges(q);
        string bpm = tempo == null
            ? $"{q.Grid.BeatBpm:F1} BPM"
            : $"{q.Grid.Sections.Select(x => q.Grid.BeatBpmAt(x.FromUnit)).Min():F0}-{q.Grid.Sections.Select(x => q.Grid.BeatBpmAt(x.FromUnit)).Max():F0} BPM";
        int slips = q.Shifts.Count(s => q.EndUnit is not int e || BeatRealign.Map(q.Shifts, s.At) < e);
        Detected = $"{bpm}{(q.Grid.IsCompound ? " (dotted quarter)" : "")}   ·   {q.Grid.Meter}   ·   key {SpcSongExporter.KeyName(q.KeyFifths, q.KeyIsMinor)}   ·   " +
                   $"grid step {q.Grid.StepFrames:F2}/60 s (1/{q.Grid.StraightUnitsPerQuarter * 4} note)" +
                   (q.Grid.HasTriplets ? $"   ·   triplets in {q.Grid.TripletBeats.Count} beats" : "") +
                   (q.Grid.HasSwing ? $"   ·   swing {q.Grid.SwingNoteName}s" : "") +
                   (slips > 0 ? $"   ·   kept the beat across {slips} slip{(slips == 1 ? "" : "s")}" : "") +
                   $"   ·   fit {q.Grid.Fit:P0}" +
                   (q.Grid.Fit < 0.85 ? "   ·   poor fit: try another grid step (right-hand panel)" : "") +
                   (tempo != null ? $"\nTempo changes {q.Grid.Sections.Count - 1} times: {tempo}" : "") +
                   (settings.DetectLoop ? "\n" + LoopText(a) : "");
        var r = a.Arrangement;
        Arrangement = string.Join("\n", r.Dropped.Select(d => "Left out: " + d).Concat(r.Merged.Select(m => "Merged: " + m)));
    }

    private static string LoopText(SpcAnalysis a)
    {
        var q = a.Sheet;
        string where = a.Loop.Kind switch
        {
            LoopKind.Loops => $"Loops after a {a.Loop.StartSeconds:F1} s intro; one pass of the loop is {a.Loop.LengthSeconds:F1} s",
            LoopKind.Ends => $"Ends at {a.Loop.EndSeconds:F1} s",
            _ => "No loop found; using the length on the left",
        };
        string score = q.RepeatStartUnit is int rs && q.RepeatEndUnit is int re
            ? $"score repeats bars {q.BarNumber(rs)} to {q.BarNumber(re - 1)}" +
              (RepeatMarks.ShortLastBar(q) is { } sb ? $" (the loop isn't whole bars, so the last bar is {sb.Beats}/{sb.BeatType})" : "")
            : q.EndText != null ? $"score ends with \"{q.EndText}\"" : "";
        return $"{where}   ·   MIDI is {a.MidiEnd:F1} s" + (score.Length > 0 ? "   ·   " + score : "");
    }

    private void UpdateRows(SpcAnalysis a, ExportSettings settings)
    {
        var song = a.Song;
        var voices = song.Notes.Tonal.Where(t => t.Notes.Count > 0).Select(t => (t.Name, Count: t.Notes.Count, Program: (int?)t.Program))
            .Concat(song.Notes.Drums.Where(d => d.Hits.Count > 0).Select(d => (d.Name, Count: d.Hits.Count, Program: (int?)null)))
            .ToList();
        if (!Voices.Select(c => c.Name).SequenceEqual(voices.Select(n => n.Name)))
        {
            foreach (var c in Voices) c.PropertyChanged -= RowChanged;
            Voices.Clear();
            int i = 0;
            foreach (var n in voices)
            {
                var row = new VoiceRow { Name = n.Name, Color = Palette[i++ % Palette.Length], Owner = this };
                row.PropertyChanged += RowChanged;
                Voices.Add(row);
            }
        }
        foreach (var row in Voices)
        {
            var n = voices.First(x => x.Name == row.Name);
            string inst = n.Program is int p ? GeneralMidi.ProgramName(p) : "drum kit";
            string fate = a.Arrangement.Dropped.FirstOrDefault(d => d.StartsWith(row.Name + " ")) is string d ? "   ·   left out of the score (" + d[(row.Name.Length + 1)..] + ")"
                : a.Sheet.Parts.FirstOrDefault(p => PartHolds(p.Name, row.Name, a)) is { } part ? "   ·   score part: " + part.Name : "";
            row.Info = $"{inst}, {n.Count} {(n.Program == null ? "hits" : "notes")}{fate}";
        }

        var names = a.Sheet.Parts.Select(p => (p.Name, p.IsDrums, Source: p.SourceName ?? p.Name)).ToList();
        if (!Parts.Select(p => (p.Name, p.SourceName)).SequenceEqual(names.Select(n => (n.Name, n.Source))))
        {
            var keep = Parts.ToDictionary(p => p.Name, p => p.Staff);
            foreach (var p in Parts) p.PropertyChanged -= RowChanged;
            Parts.Clear();
            foreach (var n in names)
            {
                var row = new PartRow { Name = n.Name, SourceName = n.Source, IsDrums = n.IsDrums, Owner = this, Color = ColorOfPart(n.Name, a), Staff = keep.GetValueOrDefault(n.Name) };
                row.PropertyChanged += RowChanged;
                Parts.Add(row);
            }
        }
        foreach (var row in Parts)
        {
            var part = a.Sheet.Parts.First(p => p.Name == row.Name);
            string staff = part.IsDrums ? "" : "   ·   " + MusicXmlWriter.ResolveStaff(part, settings.Notation.AutoGrandStaff) switch
            {
                StaffMode.Grand => "grand staff",
                StaffMode.Treble8va => "treble 8va",
                StaffMode.Bass => "bass clef",
                StaffMode.Bass8vb => "bass 8vb",
                _ => "treble clef",
            };
            row.Syncing = true;
            row.IsMelody = part.IsMelody;
            row.IsCountermelody = part.IsCountermelody;
            row.Syncing = false;
            string melody = part.IsMelody
                ? $"melody ({part.SourceName}, {(_game.MelodyOf(SelectedSong?.FileName ?? "") is string m && m.Length > 0 ? "your pick" : "found")})   ·   "
                : part.IsCountermelody
                ? $"countermelody ({part.SourceName}, {(_game.CountermelodyOf(SelectedSong?.FileName ?? "") is string c && c.Length > 0 ? "your pick" : "found")})   ·   "
                : "";
            row.Info = $"{melody}{part.Notes.Count} notes{staff}";
        }

        // Instruments: one row per sample played as notes.
        var used = song.Instruments.Where(x => !x.Value.IsDrum && song.Features[x.Key].Uses > 0).OrderBy(x => x.Key).ToList();
        if (!Samples.Select(r => r.Hash).SequenceEqual(used.Select(x => x.Value.Hash)))
        {
            Samples.Clear();
            foreach (var (index, inst) in used)
            {
                var voicesUsing = song.Voices.Where(v => v.NoteSamples.Contains(index)).Select(v => (v.Voice + 1).ToString());
                Samples.Add(new SampleRow
                {
                    Index = index, Hash = inst.Hash, Owner = this,
                    Label = $"Sample {index:X2} (voice {string.Join(", ", voicesUsing)})",
                    Choices = SampleRow.ChoicesWith(inst.Guessed.Length > 0 ? inst.Guessed : inst.Name),
                });
            }
            OnPropertyChanged(nameof(HasSamples));
        }
        foreach (var row in Samples)
        {
            var e = _game.Samples.FirstOrDefault(x => string.Equals(x.Hash, row.Hash, StringComparison.OrdinalIgnoreCase));
            row.Syncing = true;
            row.Choice = e?.Program is int p ? p + 1 : 0;
            row.Syncing = false;
        }
    }

    // A score part keeps the MIDI channel of its first voice; merged voices are listed in the report.
    private static bool PartHolds(string part, string voice, SpcAnalysis a)
    {
        var p = a.Sheet.Parts.FirstOrDefault(x => x.Name == part);
        if (p == null) return false;
        if (p.IsDrums) return part == voice;
        var v = a.Song.Notes.Tonal.FirstOrDefault(t => t.Name == voice);
        // A part the arranger split from a voice sits on a channel of its own; its voice says whose it is.
        int channel = p.Voice >= 0 ? p.Voice : p.MidiChannel;
        var lead = a.Song.Notes.Tonal.FirstOrDefault(t => t.MidiChannel == channel);
        if (v == null || lead == null) return false;
        if (v == lead) return true;
        return a.Arrangement.Merged.Select(m => m.Replace(" as chords", "").Split(", "))
            .Any(names => names.Contains(voice) && names.Contains(lead.Name));
    }

    private IBrush ColorOfPart(string part, SpcAnalysis a)
    {
        var p = a.Sheet.Parts.First(x => x.Name == part);
        var v = p.IsDrums ? Voices.FirstOrDefault(r => r.Name == part)
            : Voices.FirstOrDefault(r => a.Song.Notes.Tonal.Any(t => t.Name == r.Name && t.MidiChannel == (p.Voice >= 0 ? p.Voice : p.MidiChannel)));
        return v?.Color ?? Palette[^1];
    }

    /// <summary>The colour of a voice or a score part, for the piano roll.</summary>
    public IBrush ColorOf(string name) =>
        Voices.FirstOrDefault(c => c.Name == name)?.Color ?? Parts.FirstOrDefault(p => p.Name == name)?.Color ?? Palette[0];

    /// <summary>Export the checked songs. Returns the files written.</summary>
    public async Task<List<string>> ExportAsync()
    {
        var written = new List<string>();
        var songs = Songs.Where(s => s.IsChecked).ToList();
        if (songs.Count == 0 && SelectedSong != null) songs.Add(SelectedSong);
        if (songs.Count == 0 || _exportCancel != null) return written;
        var settings = BuildSettings();
        string folder = OutputFolder;
        var cached = _cached;
        var cachedKey = _cachedKey;
        var cancel = _exportCancel = new CancellationTokenSource();
        OnPropertyChanged(nameof(Exporting));
        OnPropertyChanged(nameof(ExportButtonText));
        Busy = true;
        int done = 0;
        try
        {
            Directory.CreateDirectory(folder);
            for (int i = 0; i < songs.Count; i++)
            {
                if (cancel.IsCancellationRequested) break;
                var song = songs[i];
                Status = $"Exporting {song.FileName} ({i + 1} of {songs.Count})...";
                // Songs from "game.rsn" go in a "game" folder.
                string home = song.Source.ArchivePath != null ? Path.Combine(folder, Path.GetFileNameWithoutExtension(song.Source.ArchivePath)) : folder;
                Directory.CreateDirectory(home);
                var files = await Task.Run(() =>
                {
                    var st = ForSong(settings, song.Source);
                    var a = cached != null && cachedKey == EmulationKey(song.Key, st)
                        ? SpcSongExporter.Requantize(cached, st)
                        : SpcSongExporter.Analyze(song.Source.Load(), st);
                    if (SpcSongExporter.IsShort(a.Loop, st.MinSeconds)) return new List<string>();
                    return SpcSongExporter.Export(a, Path.Combine(home, song.FileName), st);
                });
                written.AddRange(files);
                done++;
            }
            Status = cancel.IsCancellationRequested
                ? $"Cancelled: exported {done} of {songs.Count} songs ({written.Count} files) to {folder}."
                : $"Wrote {written.Count} files to {folder}.";
        }
        catch (Exception e) { Status = "Export failed: " + e.Message; }
        finally
        {
            Busy = false;
            _exportCancel = null;
            cancel.Dispose();
            OnPropertyChanged(nameof(Exporting));
            OnPropertyChanged(nameof(ExportButtonText));
        }
        return written;
    }

    /// <summary>Write the selected song's score to a temp file, for opening in a notation app.</summary>
    public string? WriteTempScore()
    {
        if (Analysis == null || SelectedSong == null) return null;
        string path = Path.Combine(Path.GetTempPath(), $"{SelectedSong.FileName} (preview).musicxml");
        MusicXmlWriter.Write(Analysis.Sheet, path, BuildSettings().Notation);
        return path;
    }

    // ---- Listening: the emulator's own output, so it sounds exactly like the game ----
    private readonly WavPlayer _player = new();
    private CancellationTokenSource? _renderCancel;
    private DispatcherTimer? _playTimer;
    private double _listenProgress;
    private string _listenText = "";

    public bool Listening => _renderCancel != null || _playTimer != null;
    public string ListenButtonText => _renderCancel != null ? "Cancel" : _playTimer != null ? "Stop" : "Listen";
    public double ListenProgress { get => _listenProgress; private set => Set(ref _listenProgress, value); }
    public string ListenText { get => _listenText; private set => Set(ref _listenText, value); }

    private void ListenChanged()
    {
        OnPropertyChanged(nameof(Listening));
        OnPropertyChanged(nameof(ListenButtonText));
    }

    /// <summary>Play the selected song as the SNES plays it, up to where the MIDI stops. Pressed again: cancel or stop.</summary>
    public async Task ListenAsync()
    {
        if (_renderCancel != null) { _renderCancel.Cancel(); return; }
        if (_playTimer != null) { StopListening(); return; }
        if (Analysis == null || SelectedSong == null) return;
        var analysis = Analysis;
        string name = SelectedSong.FileName;
        var cancel = _renderCancel = new CancellationTokenSource();
        ListenProgress = 0;
        ListenText = "Rendering...";
        ListenChanged();
        byte[]? wav = null;
        try
        {
            wav = await Task.Run(() =>
            {
                var log = SpcPlayer.Play(analysis.File, analysis.MidiEnd, keepAudio: true);
                cancel.Token.ThrowIfCancellationRequested();
                return SpcPlayer.ToWav(log.Audio!);
            }, cancel.Token);
        }
        catch (OperationCanceledException) { ListenText = ""; }
        catch (Exception e) { ListenText = ""; Status = "Preview failed: " + e.Message; }
        finally
        {
            _renderCancel = null;
            cancel.Dispose();
            ListenChanged();
        }
        if (wav == null) return;

        var length = TimeSpan.FromSeconds((wav.Length - 44) / 4.0 / 32000);
        if (!WavPlayer.Supported)
        {
            string path = Path.Combine(Path.GetTempPath(), $"{name} (preview).wav");
            File.WriteAllBytes(path, wav);
            ListenText = "";
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception e) { Status = $"Couldn't open {Path.GetFileName(path)}: {e.Message}"; }
            return;
        }
        try { _player.Play(wav, length); }
        catch (Exception e) { ListenText = ""; Status = e.Message; return; }
        string total = Clock(length);
        _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _playTimer.Tick += (_, _) =>
        {
            if (!_player.Playing) { StopListening(); return; }
            ListenProgress = _player.Position / length * 100;
            ListenText = $"{Clock(_player.Position)} / {total}";
        };
        _playTimer.Start();
        ListenText = $"0:00 / {total}";
        ListenChanged();
    }

    public void StopListening()
    {
        _renderCancel?.Cancel();
        _player.Stop();
        if (_playTimer != null) { _playTimer.Stop(); _playTimer = null; }
        ListenText = "";
        ListenProgress = 0;
        ListenChanged();
    }

    private static string Clock(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:D2}";
}
