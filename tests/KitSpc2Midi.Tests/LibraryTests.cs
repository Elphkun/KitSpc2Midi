using KitSpc2Midi.Core.Notation;
using KitSpc2Midi.Core.Conversion;
using KitSpc2Midi.Core.Instruments;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Tests;

/// <summary>
/// Regression checks on a small reference set from the library tuning pass: the loop, the beat
/// grid and the key instrument picks the "report" command showed for each song once fixed.
/// Songs come from ~/SPCs (or test-files/, or KITSPC2MIDI_SONGS) and each test returns early
/// when its song isn't there, like the other song tests.
/// </summary>
public class LibraryTests
{
    private static SpcAnalysis? Analyze(string name)
    {
        if (SongTests.Find(name) is not string path) return null;
        var settings = new ExportSettings();
        settings.ApplyDetail(DetailLevel.Balanced);
        return SpcSongExporter.Analyze(SpcFile.Load(path), settings);
    }

    /// <summary>A song inside a game's archive (e.g. "wl.rsn", "wl-03"), or null when it isn't there.</summary>
    private static SpcAnalysis? AnalyzeTrack(string archive, string track)
    {
        if (SongTests.Find(archive) is not string path) return null;
        var settings = new ExportSettings();
        settings.ApplyDetail(DetailLevel.Balanced);
        return SpcSongExporter.Analyze(SpcSources.Pick(SpcSources.Expand(path), track).Load(), settings);
    }

    private static void AssertLoop(SpcAnalysis a, double intro, double length, double slack = 0.25)
    {
        Assert.Equal(LoopKind.Loops, a.Loop.Kind);
        Assert.InRange(a.Loop.StartSeconds, intro - slack, intro + slack);
        Assert.InRange(a.Loop.LengthSeconds, length - slack, length + slack);
    }

    [Fact]
    public void CathedralKeepsItsBeatAndPlaysOrgan()
    {
        // Shin Megami Tensei, "Jakyou": an organ song in 4/4 at 134 BPM (67 is the same beat at half speed).
        if (Analyze("smt-17.spc") is not { } a) return;
        AssertLoop(a, 19.0, 80.1);
        var g = a.Sheet.Grid;
        Assert.Equal("4/4", g.Meter);
        Assert.True(Math.Abs(g.BeatBpm - 134) < 2 || Math.Abs(g.BeatBpm - 67) < 1, $"BPM {g.BeatBpm:F1}");
        Assert.True(g.Fit >= 0.9, $"grid fit {g.Fit:P0}");
        // The manuals and the pedal are both organ: the pedal sample is a pure single-cycle wave
        // that holds steady, not a bass guitar.
        Assert.Equal(19, a.Song.Instruments[0x08].Program);
        Assert.Equal(19, a.Song.Instruments[0x09].Program);
    }

    [Fact]
    public void SyohLoopsAndHasABassGuitarAndStrings()
    {
        // Tuff E Nuff, "Syoh".
        if (Analyze("dance-05.spc") is not { } a) return;
        AssertLoop(a, 0.94, 70.56);
        var g = a.Sheet.Grid;
        Assert.Equal("4/4", g.Meter);
        Assert.InRange(g.BeatBpm, 141, 145);
        Assert.True(g.Fit >= 0.9, $"grid fit {g.Fit:P0}");
        // The bass has a recorded pluck before its loop: an electric bass, not an upright.
        Assert.Equal(33, a.Song.Instruments[0x19].Program);
        // A long, moving loop is an ensemble, not an organ.
        Assert.Equal(48, a.Song.Instruments[0x1D].Program);
    }

    [Fact]
    public void ZaziLoopsDespiteTimingJitter()
    {
        // Tuff E Nuff, "Zazi": notes land a driver tick (~8 ms) early or late from pass to pass.
        if (Analyze("dance-06.spc") is not { } a) return;
        AssertLoop(a, 0, 53.48);
        Assert.True(a.Sheet.Grid.Fit >= 0.9);
    }

    [Fact]
    public void LevelUpLoops()
    {
        if (Analyze("smt-14.spc") is not { } a) return;
        AssertLoop(a, 0.85, 31.55);
        Assert.Equal("4/4", a.Sheet.Grid.Meter);
        Assert.InRange(a.Sheet.Grid.BeatBpm, 128, 131);
    }

    [Fact]
    public void RuinsLoopsThoughVoicesMove()
    {
        // Shin Megami Tensei, "Ruins": the driver hands out voices as notes come, so a note sits
        // on a different voice each pass.
        if (Analyze("smt-22.spc") is not { } a) return;
        AssertLoop(a, 0.17, 52.8);
        Assert.True(a.Sheet.Grid.Fit >= 0.9);
    }

    [Fact]
    public void JalecoFanfareIsNotSilent()
    {
        // The snapshot was taken right after the driver keyed the jingle's one sample on; that
        // key-on has to be issued again or the song is silent.
        if (Analyze("dance-01.spc") is not { } a) return;
        Assert.Equal(LoopKind.Ends, a.Loop.Kind);
        Assert.InRange(a.Loop.EndSeconds, 1.0, 1.5);
        Assert.Single(a.Song.Log.KeyOns[0]);
    }

    [Fact]
    public void DemoDroneHasLongNotes()
    {
        // Shin Megami Tensei, "Demo": a chord that swells in over most of a second. Its notes
        // used to be cut to 3 ms because the voices were still silent right after the key-on.
        if (Analyze("smt-01.spc") is not { } a) return;
        Assert.Equal(LoopKind.Ends, a.Loop.Kind);
        Assert.InRange(a.Loop.EndSeconds, 16, 17);
        var notes = a.Song.Notes.Tonal.SelectMany(c => c.Notes).ToList();
        Assert.InRange(notes.Count, 6, 10);
        Assert.All(notes, n => Assert.True(n.End - n.Start > 5, $"note {n.Start:F2}-{n.End:F2}"));
    }

    [Fact]
    public void WeaponLordPlays()
    {
        // WeaponLord keeps its driver's TCALL vectors in the RAM at $FFC0 with the IPL ROM
        // unmapped; restoring the file's (zeroed) extra-RAM block there stopped the song dead.
        if (AnalyzeTrack("wl.rsn", "wl-03") is not { } a) return;
        AssertLoop(a, 0.4, 93.1);
        Assert.True(a.Song.Notes.Tonal.Sum(c => c.Notes.Count) > 1000);
    }

    [Fact]
    public void DancingMadFinaleLoopsWhenPlayedPastItsTag()
    {
        // Final Fantasy VI, "Dancing Mad" part 5: a 153 s loop. The tag (313 s) is the intro and
        // two passes, so the search has to play a little past it.
        if (AnalyzeTrack("ff6.rsn", "ff6-314e") is not { } a) return;
        AssertLoop(a, 18.0, 152.9, slack: 0.5);
    }

    [Fact]
    public void ForestInterludeFollowsItsTempoChanges()
    {
        // Donkey Kong Country, song 17: its stretches pick out different note values of the
        // same tempo (121 and 80.5 ms steps), and then it speeds up by 6 %. One steady grid
        // fitted 76 %; the tempo map has to see past the note values to the real change.
        if (AnalyzeTrack("dkc.rsn", "dkc-17") is not { } a) return;
        var g = a.Sheet.Grid;
        Assert.True(g.HasTempoChanges);
        Assert.True(g.Fit >= 0.85, $"grid fit {g.Fit:P0}");
    }

    [Fact]
    public void ClayFighterFightThemePlays()
    {
        // The fight themes write $66 to port 3 and wait for the main CPU to write it back;
        // with no main CPU in an SPC they stopped after a note or two.
        if (AnalyzeTrack("clay.rsn", "clay-06") is not { } a) return;
        Assert.True(a.Song.Notes.Tonal.Sum(c => c.Notes.Count) > 500);
        AssertLoop(a, 0, 61.1, slack: 0.5);
    }

    [Fact]
    public void BattleCarsLoopsDespiteRandomPitches()
    {
        // An engine-noise sample is keyed on partway through a slide, at a different pitch
        // every pass; matched by its timing alone the song loops where the tag says (2 passes).
        if (AnalyzeTrack("bcar.rsn", "bcar-02") is not { } a) return;
        AssertLoop(a, 0, 92.7, slack: 0.5);
    }

    /// <summary>Notes off the eighth-note grid and rests shorter than an eighth, over the pitched parts.</summary>
    private static (int OffEighth, int TinyRests, int Notes) Rhythm(QSong q)
    {
        var g = q.Grid;
        int e = Math.Max(1, g.UnitsPerQuarter / 2), off = 0, tiny = 0, n = 0;
        foreach (var p in q.Parts.Where(p => !p.IsDrums))
        {
            var ns = p.Notes.OrderBy(x => x.Start).ToList();
            for (int i = 0; i < ns.Count; i++)
            {
                n++;
                if (((ns[i].Start - g.BarPhase) % e + e) % e != 0) off++;
                if (i + 1 < ns.Count && ns[i + 1].Start - ns[i].End is > 0 and var gap && gap < e) tiny++;
            }
        }
        return (off, tiny, n);
    }

    private static SpcAnalysis? AnalyzeTrack(string archive, string track, DetailLevel level, double? timing = -1)
    {
        if (SongTests.Find(archive) is not string path) return null;
        var settings = new ExportSettings();
        settings.ApplyDetail(level);
        if (timing != -1)
        {
            var o = settings.Sheet;
            settings.Sheet = new Quantizer.Options { Arpeggios = o.Arpeggios, Trills = o.Trills, TimingTolerance = timing, LooseBelowFit = o.LooseBelowFit };
        }
        return SpcSongExporter.Analyze(SpcSources.Pick(SpcSources.Expand(path), track).Load(), settings);
    }

    [Fact]
    public void SteadySongsKeepExactTiming()
    {
        // Notes that sit on the beat are rounded to the nearest step, as before.
        foreach (var name in new[] { "smt-17.spc", "dance-05.spc" })
            foreach (var level in new[] { DetailLevel.Readable, DetailLevel.Balanced })
            {
                if (SongTests.Find(name) is not string path) continue;
                var settings = new ExportSettings();
                settings.ApplyDetail(level);
                Assert.Equal(0, SpcSongExporter.Analyze(SpcFile.Load(path), settings).Sheet.Grid.Tolerance);
            }
    }

    [Fact]
    public void LooselyPlayedSongReadsMoreSimply()
    {
        // Secret of Evermore, song 2: a steady beat with notes placed loosely around it (a
        // humanized sequence on 20 ms driver ticks). Balanced finds it loose by itself.
        if (AnalyzeTrack("soe.rsn", "soe-02", DetailLevel.Readable, 0) is not { } exact) return;
        var loose = AnalyzeTrack("soe.rsn", "soe-02", DetailLevel.Readable)!;
        var auto = AnalyzeTrack("soe.rsn", "soe-02", DetailLevel.Balanced)!;
        Assert.True(auto.Sheet.Grid.Tolerance > 0);
        var (offExact, tinyExact, nExact) = Rhythm(exact.Sheet);
        var (offLoose, tinyLoose, nLoose) = Rhythm(loose.Sheet);
        Assert.True(offLoose * 100 / nLoose < offExact * 100 / nExact - 8, $"off the eighths: {offExact}/{nExact} -> {offLoose}/{nLoose}");
        Assert.True(tinyLoose < tinyExact || tinyExact == 0, $"tiny rests {tinyExact} -> {tinyLoose}");
        // No notes are lost by pulling them onto the beat.
        Assert.True(nLoose >= nExact * 0.95, $"notes {nExact} -> {nLoose}");
    }

    [Fact]
    public void BalrogLeadIsWholeAndLevelWithTheBand()
    {
        // Super Street Fighter II, "Balrog". The driver sets the lead's sample and pitch 10-15 ms
        // before each key-on; that set-up used to come out as a 3 ms note, written as a grace
        // note before nearly every note of the lead. The lead is a single-cycle wave played with
        // vibrato (a synth lead, not an organ), quieter on the chip than the piano chords.
        if (AnalyzeTrack("ssf2.rsn", "ssf2-09", DetailLevel.Detailed) is not { } a) return;
        for (int v = 0; v < 8; v++)
        {
            var notes = a.Song.Voices.First(x => x.Voice == v).Notes.Count;
            int keyOns = a.Song.Log.KeyOns[v].Count;
            if (v is 0 or 5) Assert.InRange(notes, keyOns - 10, keyOns * 1.1);
        }
        var lead = a.Sheet.Parts.Single(p => (p.SourceName ?? p.Name).StartsWith("Voice 6"));
        Assert.Equal(81, lead.Program);
        Assert.True(lead.Notes.Count(n => n.Grace.Count > 0) <= 2, "grace notes in the lead");
        // The lead is no longer p under an f piano: it leads the score, over the band.
        Assert.True(lead.IsMelody, "the lead is the melody");
        var piano = a.Sheet.Parts.Single(p => p.Name.StartsWith("Voice 3"));
        Assert.True(lead.Notes.Average(n => n.Volume) >= piano.Notes.Average(n => n.Volume) + 3);

        // Voice 1 plays the lead again about 60 ms later, a driver tick early or late: an echo.
        var b = AnalyzeTrack("ssf2.rsn", "ssf2-09", DetailLevel.Balanced)!;
        Assert.Contains(b.Arrangement.Dropped, d => d.StartsWith("Voice 1 echoes Voice 6"));
        Assert.True(b.Sheet.Grid.Fit >= 0.95, $"grid fit {b.Sheet.Grid.Fit:P0}");
    }

    [Fact]
    public void InstrumentGuessesFollowWhatIsPlayed()
    {
        // Traverse, "A Snowy Mountain": a round, pure tone playing short notes around E3 is a bass
        // line, not a flute (a flute doesn't go below middle C).
        if (AnalyzeTrack("tsp.rsn", "tsp-63") is { } tsp)
            Assert.Equal(33, tsp.Song.Instruments[0x0D].Program);
        // Super Metroid, "Brinstar Overgrown": the deep strings loop a long, moving stretch of a
        // string section; low as they play, they're strings, not a bass guitar.
        if (AnalyzeTrack("sm.rsn", "sm-19") is { } sm)
        {
            Assert.Equal(48, sm.Song.Instruments[0x24].Program);
            Assert.Equal(33, sm.Song.Instruments[0x19].Program);   // the real bass stays a bass
        }
    }

    [Fact]
    public void MelodyLeadsTheScore()
    {
        // The part carrying the tune goes first, named "Melody", at f over an mp band.
        foreach (var (archive, track, part) in new[]
        {
            ("ssf2.rsn", "ssf2-09", "Lead 2"),          // the synth lead, not the flute's held counterline
            ("smt.rsn", "smt-17", "Church Organ 1"),     // Cathedral: the moving organ line, not the chords or the pedal
            ("dance.rsn", "dance-05", "Flute"),          // Syoh
            ("ct.rsn", "ct-102a", "Trumpet"),            // Chrono Trigger's theme
        })
        {
            if (AnalyzeTrack(archive, track) is not { } a) continue;
            var melody = a.Sheet.Parts[0];
            Assert.True(melody.IsMelody, track);
            Assert.Equal(MelodyFinder.MelodyName, melody.Name);
            Assert.StartsWith(part, melody.SourceName);
            Assert.Single(a.Sheet.Parts, p => p.IsMelody);
            static int Usual(QPart p) => p.Notes.Select(n => n.Volume).OrderBy(v => v).ElementAt((int)(0.9 * (p.Notes.Count - 1)));
            Assert.Equal(MelodyFinder.MelodyLevel, Usual(melody));
            foreach (var p in a.Sheet.Parts.Where(p => !p.IsDrums && !p.IsMelody && !p.IsCountermelody && p.Notes.Count > 0))
                Assert.True(Usual(p) <= MelodyFinder.AccompanimentLevel, $"{track} {p.Name}");
        }
    }

    [Fact]
    public void MelodyCanBePickedOrTurnedOff()
    {
        if (SongTests.Find("ssf2.rsn") is not string path) return;
        var src = SpcSources.Pick(SpcSources.Expand(path), "ssf2-09");
        var settings = new ExportSettings();
        settings.ApplyDetail(DetailLevel.Balanced);
        var a = SpcSongExporter.Analyze(src.Load(), settings);

        settings.MelodyPart = "Flute";
        var picked = SpcSongExporter.Requantize(a, settings);
        Assert.Equal("Flute", picked.Sheet.Parts[0].SourceName);
        Assert.True(picked.Sheet.Parts[0].IsMelody);

        settings.MelodyPart = null;
        settings.LeadWithMelody = false;
        var off = SpcSongExporter.Requantize(a, settings);
        Assert.DoesNotContain(off.Sheet.Parts, p => p.IsMelody || p.Name == MelodyFinder.MelodyName);
        // The SNES MIDI's notes come from the chip either way.
        Assert.Equal(a.Notes.Tonal.Sum(c => c.Notes.Count), off.Notes.Tonal.Sum(c => c.Notes.Count));
    }

    [Fact]
    public void GameFilePicksApplyToEverySongInTheGame()
    {
        if (SongTests.Find("tsp.rsn") is not string path) return;
        string dir = Path.Combine(Path.GetTempPath(), "kitspc2midi-game-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            string copy = Path.Combine(dir, "tsp.rsn");
            File.Copy(path, copy);
            var sources = SpcSources.Expand(copy);
            var song = SpcSources.Pick(sources, "tsp-63");
            var settings = new ExportSettings();
            settings.ApplyDetail(DetailLevel.Balanced);
            var a = SpcSongExporter.Analyze(song.Load(), settings);
            string hash = a.Song.Instruments[0x0D].Hash;

            var game = new GameChoices();
            game.SetProgram(hash, 32, "tsp-63 (sample 0D)");
            game.SetMelody("tsp-63", "String Ensemble 1 2");
            string saved = game.Save(song);
            Assert.Equal(Path.Combine(dir, "tsp" + GameChoices.Suffix), saved);

            var loaded = GameChoices.LoadFor(song);
            var st = loaded.For(settings, "tsp-63");
            Assert.Null(settings.MelodyPart);                    // the shared settings are left alone
            var b = SpcSongExporter.Reextract(a, st);
            var inst = b.Song.Instruments[0x0D];
            Assert.Equal(32, inst.Program);
            Assert.True(inst.FromLibrary);
            Assert.Equal("Electric Bass (finger)", inst.Guessed);
            Assert.Equal("String Ensemble 1 2", b.Sheet.Parts[0].SourceName);

            // Another song of the game takes the sample pick too, but not tsp-63's melody.
            var other = sources.First(s => s.Name != "tsp-63");
            Assert.Null(GameChoices.LoadFor(other).MelodyOf(other.Name));
            Assert.Equal(32, GameChoices.LoadFor(other).Over(null).Find(hash)?.Program);

            // Taking the pick back removes the entry.
            loaded.SetProgram(hash, null);
            Assert.Empty(loaded.Samples);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void SnowyMountainBassIsInTune()
    {
        // Traverse, "A Snowy Mountain": the bass sample glides down from about C4 and only settles
        // on A3 in its loop, which its short notes never reach. Read from the loop, every note came
        // out a semitone flat (C#3 D#3 F3, none of them sounding anywhere else in the band); read
        // from the part the notes play, they are D3 E3 F#3.
        if (AnalyzeTrack("tsp.rsn", "tsp-63") is not { } a) return;
        Assert.Equal(58, a.Song.Tunings[0x0D].BaseKey!.Value, 0.25);
        var v6 = a.Song.Voices.First(v => v.Voice == 5);
        var keys = v6.Notes.Where((n, i) => v6.NoteSamples[i] == 0x0D).Select(n => n.Key).Distinct().OrderBy(k => k).ToList();
        Assert.Equal(new[] { 50, 52, 54 }, keys.Take(3));
        // The other bass, whose notes do reach its loop, keeps the pitch it had.
        Assert.Equal(33, a.Song.Tunings[0x0C].BaseKey!.Value, 0.25);
    }

    [Fact]
    public void DancingMadPart5IsInTuneAndLedByTheTopLine()
    {
        // Final Fantasy VI, "Dancing Mad" part 5. The piano-like hit (sample 26) has overtones that
        // aren't harmonic (230, 297, 441 Hz); YIN read it as C#4, three semitones over the 230 Hz
        // partial it sounds at, and every piano note came out off the band's harmony.
        if (AnalyzeTrack("ff6.rsn", "ff6-314e") is not { } a) return;
        Assert.Equal(58, a.Song.Tunings[0x26].BaseKey!.Value, 0.3);
        // Two organ voices move together a third apart; the tune is the upper one (voice 1),
        // not the stepwise line under it.
        var melody = a.Sheet.Parts[0];
        Assert.True(melody.IsMelody);
        var voice1 = a.Notes.Tonal.First(c => c.Name == "Voice 1");
        Assert.Equal(voice1.MidiChannel, melody.MidiChannel);
    }

    [Fact]
    public void SnowyMountainHighNoteRingsThroughTheEcho()
    {
        // Traverse, "A Snowy Mountain", bar 42: the strings stab E5/G#5 for 0.15 s (a sixteenth)
        // and the voice stops, but the echo (75 % feedback at nearly the main volume) rings it on
        // into the next chord. Readable and Balanced hold it to the end of the bar; Detailed and
        // the MIDI as played keep the chip's sixteenth.
        if (SongTests.Find("tsp.rsn") is not string path) return;
        var src = SpcSources.Pick(SpcSources.Expand(path), "tsp-63");
        var settings = new ExportSettings();
        settings.ApplyDetail(DetailLevel.Balanced);
        var a = SpcSongExporter.Analyze(src.Load(), settings);
        Assert.True(a.Song.Log.Echo.RingSeconds(0, (int)(74.84 / VoiceLog.TickSeconds)) > 0.3);
        List<QNote> High(SpcAnalysis x) => x.Sheet.Parts.Where(p => !p.IsDrums).SelectMany(p => p.Notes)
            .Where(n => x.Sheet.BarNumber(n.Start) == 42 && n.Keys.Max() == 80).ToList();
        var held = Assert.Single(High(a));
        Assert.Equal(498, held.Start);
        Assert.Equal(504, held.End);   // to the end of the bar

        settings.ApplyDetail(DetailLevel.Detailed);
        var detailed = SpcSongExporter.Requantize(a, settings);
        Assert.All(High(detailed), n => Assert.Equal(1, n.Length));   // voices 1 and 4 both play it
        // The chip's note itself is untouched.
        var raw = a.Song.Voices[0].Notes.Single(n => n.Start > 74.6 && n.Start < 74.8);
        Assert.InRange(raw.End - raw.Start, 0.14, 0.16);
    }

    [Fact]
    public void MagusRepeatsFromWhereTheFluteComesIn()
    {
        // Chrono Trigger, "Battle with Magus": the sound repeats from 10.0 s, because each pass
        // ends with the intro's last bars, but the passage the song goes back to starts with the
        // flute at 16.0 s. The repeat sign goes there, on the same bar at every detail level.
        if (SongTests.Find("ct.rsn") is not string path) return;
        var spc = SpcSources.Pick(SpcSources.Expand(path), "ct-224").Load();
        var bars = new List<int>();
        foreach (var level in new[] { DetailLevel.Readable, DetailLevel.Balanced, DetailLevel.Detailed })
        {
            var settings = new ExportSettings();
            settings.ApplyDetail(level);
            var a = SpcSongExporter.Analyze(spc, settings);
            Assert.InRange(a.Loop.StartSeconds, 9.8, 10.2);
            Assert.InRange(a.Loop.PhraseSeconds, 15.8, 16.2);
            var q = a.Sheet;
            int start = Assert.IsType<int>(q.RepeatStartUnit);
            // The flute's first note is in the repeat's first bar.
            var flute = q.Parts.First(p => p.IsMelody).Notes.Min(n => n.Start);
            Assert.Equal(q.BarNumber(start), q.BarNumber(flute));
            bars.Add(q.BarNumber(start));
        }
        Assert.Single(bars.Distinct());
    }

    [Fact]
    public void GogoLoopsFromItsFirstNotesAndPassesTheTuneAround()
    {
        // Final Fantasy VI, "Gogo": a shuffle (beats of three sixteenths). Keeping the beat by the
        // grid's quarter moved every note after the loop point a sixteenth, so the loop's first
        // chord sat before the repeat sign. The tune passes between the strings, the flute and
        // the brass, and the melody follows it.
        if (AnalyzeTrack("ff6.rsn", "ff6-308") is not { } a) return;
        double tag = a.File.PlaySeconds;
        Assert.InRange(a.Loop.LengthSeconds, (tag - a.Loop.StartSeconds) / 2 - 0.3, (tag - a.Loop.StartSeconds) / 2 + 0.3);
        var q = a.Sheet;
        int start = Assert.IsType<int>(q.RepeatStartUnit);
        Assert.Equal(q.UnitAt(a.Loop.StartSeconds), start);
        Assert.Empty(q.Shifts);
        var melody = q.Parts.First(p => p.IsMelody);
        Assert.Equal("Flute", melody.SourceName);
        Assert.Contains("Brass Section", melody.Cues.Values);
        Assert.Contains("Flute", melody.Cues.Values);
        // The strings open the loop with the tune: the melody has it, the strings part doesn't.
        Assert.Contains(melody.Notes, n => n.Start == start);
    }

    [Fact]
    public void DkIslandSwingPlaysItsCongasOnTheDrumsAndKeepsItsPartsInRange()
    {
        // Donkey Kong Country, "DK Island Swing": a conga drum plays through most of the song at
        // ten pitches. Its pitch is clear but drops almost two semitones as it dies away, the
        // way a struck drum head does, and it goes on the drums, spread over the toms by pitch
        // (it was read as a bass, 1,500 notes under the bass staff). One voice plays the bass
        // line in the swing and the clarinet in the jungle: the bass gets a part of its own.
        if (AnalyzeTrack("dkc.rsn", "dkc-03") is not { } a) return;
        var conga = a.Song.Instruments[0x06];
        Assert.True(conga.IsDrum);
        Assert.True(a.Song.Features[0x06].TunedDrum);
        Assert.True(conga.DrumKeysByPitch!.Values.Distinct().Count() >= 4);
        // The basses stay tonal: a struck bass holds its pitch.
        Assert.False(a.Song.Instruments[0x07].IsDrum);
        Assert.False(a.Song.Instruments[0x26].IsDrum);
        var q = a.Sheet;
        var drums = q.Parts.Single(p => p.IsDrums);
        Assert.Contains(drums.Notes, n => n.Keys.Contains(41));
        Assert.Contains(drums.Notes, n => n.Keys.Contains(50));
        // Every tonal part sits where its staff can show it: a part that goes under the bass
        // clef's ledger lines (C2) is a bass that reads an octave up, not a treble instrument.
        foreach (var p in q.Parts.Where(p => !p.IsDrums))
        {
            var keys = p.Notes.SelectMany(n => n.Keys).OrderBy(k => k).ToList();
            if (keys[0] >= 36) continue;
            Assert.Equal(StaffMode.Bass8vb, MusicXmlWriter.ResolveStaff(p));
            Assert.True(keys[^1] <= 62, $"{p.Name} spans {keys[0]}..{keys[^1]}");
        }
        // The tempo: the swing at 103, the jungle at 150; no fast bar in the drum intro.
        Assert.InRange(q.Grid.Sections[0].UnitSeconds * q.Grid.UnitsPerQuarter, 60 / 105.0, 60 / 101.0);
        Assert.Contains(q.Grid.Sections, s => Math.Abs(60 / (s.UnitSeconds * q.Grid.UnitsPerQuarter) - 150) < 1);
        Assert.DoesNotContain(q.Grid.Sections, s => 60 / (s.UnitSeconds * q.Grid.UnitsPerQuarter) > 160);
        // It loops: the pedal hi-hat is keyed on at another pitch in the second pass, so the
        // drums with no pitch of their own are matched by timing. The intro and two passes fill
        // the tag, and the score stops at the repeat sign instead of writing the pass out again.
        Assert.Equal(LoopKind.Loops, a.Loop.Kind);
        Assert.InRange(a.Loop.StartSeconds + 2 * a.Loop.LengthSeconds, a.File.PlaySeconds - 1.5, a.File.PlaySeconds + 1.5);
        int end = Assert.IsType<int>(q.RepeatEndUnit);
        Assert.True(q.SecondsAt(end) < a.File.PlaySeconds * 0.6);
        Assert.All(q.Parts, p => Assert.All(p.Notes, n => Assert.True(n.Start < end)));
    }

    [Fact]
    public void TerryBogardsBrassRipStaysInRange()
    {
        // Fatal Fury Special, "Terry Bogard": the brass rip up into each stab is a sample whose
        // 1,168-sample loop holds 54 cycles of a rough F#6. The loop repeats exactly after its
        // own length, so its pitch was read as A0 and the rips were written five octaves down,
        // chopped into dozens of blips under the bass staff. The clear period inside the loop is
        // the tone's.
        if (AnalyzeTrack("ffus.rsn", "ffus-05") is not { } a) return;
        Assert.InRange(a.Song.Tunings[0x14].BaseKey!.Value, 89, 91.5);
        foreach (var p in a.Sheet.Parts.Where(p => !p.IsDrums))
        {
            var (lo, hi) = GeneralMidi.Range(p.Program);
            Assert.DoesNotContain(p.Notes, n => n.Keys.Any(k => k < lo - 2 || k > hi + 2));
        }
    }

    [Fact]
    public void LowThumpsArePlayedOnTheDrums()
    {
        // Kicks made from a low wave were read as bass notes far under the staff: Super Street
        // Fighter II's "Blanka" (a kick of three cycles at B0, a tom of three at F#0), Final
        // Fantasy IV's "Epilogue" (two and a half cycles at C1), Chrono Trigger's "Lavos" (a
        // bass pluck slowed to an eighth, struck only at F0) and Fatal Fury Special's "Billy
        // Kane" (a sine swept below hearing). They are drums.
        foreach (var (archive, track, samples) in new[]
        {
            ("ssf2.rsn", "ssf2-07", new[] { 0x00, 0x02 }), ("ff4.rsn", "ff4-44a", new[] { 0x44 }),
            ("ct.rsn", "ct-205a", new[] { 0x25 }), ("ffus.rsn", "ffus-16", new[] { 0x17 }),
        })
        {
            if (AnalyzeTrack(archive, track) is not { } a) continue;
            foreach (int i in samples) Assert.True(a.Song.Instruments[i].IsDrum, $"{track} sample {i:X2}: {a.Song.Instruments[i].Reason}");
            if (track != "ff4-44a") continue;
            foreach (var p in a.Sheet.Parts.Where(p => !p.IsDrums))
            {
                var (lo, hi) = GeneralMidi.Range(p.Program);
                Assert.DoesNotContain(p.Notes, n => n.Keys.Any(k => k < lo - 2 || k > hi + 2));
            }
        }
    }

    [Fact]
    public void DrumsOffTheTunesGridDontHalveTheChocoboTheme()
    {
        // Final Fantasy IV's "Chocobo ~ Chocobo": a shuffle at about 145 BPM, its kick on the
        // triplets. Once the kick played on the drums its hits tipped the step scan to a step
        // twice as long, 72 BPM straight, fitting worse (96 %). The pitched parts' own grid fits
        // every note and hit: it is the tempo. Chun-Li's theme in Super Street Fighter II the
        // same way: 4/4 at 94 in triplets, not 3/4 at 141.
        if (AnalyzeTrack("ff4.rsn", "ff4-11") is { } chocobo)
        {
            Assert.InRange(chocobo.Sheet.Grid.BeatBpm, 140, 150);
            Assert.True(chocobo.Sheet.Grid.Fit >= 0.99, $"fit {chocobo.Sheet.Grid.Fit:P1}");
        }
        if (AnalyzeTrack("ssf2.rsn", "ssf2-37") is { } chun)
        {
            Assert.InRange(chun.Sheet.Grid.BeatBpm, 90, 97);
            Assert.Equal(4, chun.Sheet.Grid.BeatsPerBar);
        }
    }

    [Fact]
    public void ALoopOfThreeRoughCyclesSoundsItsFullPeriod()
    {
        // Ryuuko no Ken 2's bass on "The Farm" and "Mac's Cafe" loops 1,168 samples. That repeat
        // is no pitch (it read as A0); inside it the tone half-repeats every sixth (dip 0.25) and
        // repeats every third (dip 0.15): E2, not E3, where it would climb over the strings' tune.
        if (AnalyzeTrack("rnk2.rsn", "rnk2-03a") is { } farm)
            Assert.InRange(farm.Song.Tunings[0x18].BaseKey!.Value, 39.5, 40.5);
        if (AnalyzeTrack("rnk2.rsn", "rnk2-05") is { } cafe)
            Assert.InRange(cafe.Song.Tunings[0x14].BaseKey!.Value, 39.5, 40.5);
    }

    [Fact]
    public void TheFarmLeadsWithItsDeepStrings()
    {
        // Ryuuko no Ken 2, "The Farm": the tune is in low strings (around C2), under a flute that
        // plays a phrase now and then. A line that low counted for a third of a high one, so the
        // flute led. The strings sing far better than anything above them: they are the tune.
        // Their copy on a second voice, trailing by a drifting 30-120 ms, is left out.
        if (AnalyzeTrack("rnk2.rsn", "rnk2-03a") is not { } a) return;
        var q = a.Sheet;
        var melody = q.Parts.First(p => p.IsMelody);
        Assert.StartsWith("String Ensemble", melody.SourceName);
        Assert.True(melody.Notes.SelectMany(x => x.Keys).Average() < 52);
        Assert.DoesNotContain(q.Parts, p => p.Name.StartsWith("String Ensemble"));
        Assert.Contains(q.Parts, p => p.Name.StartsWith("Flute"));
    }
}
