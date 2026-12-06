# KitSPC2MIDI

KitSPC2MIDI turns SNES music (`.spc` files) into MIDI and sheet music: a MusicXML score for
MuseScore and other notation apps.

It is a modern rebuild of the classic **SPC2MIDI** converter, in the spirit of
[KitsuNeSF2Midi](https://github.com/Elphkun/KitsuNeSF2Midi), with two goals that pull in
different directions: keep every detail of what the sound chip plays (data fidelity), and
produce a score a person can actually read and play (readability). A slider lets you choose
where to land between the two, song by song.

It comes as an app (`KitSPC2MIDI`) and a command line tool (`spc2midi`), for Windows, macOS
(Apple silicon and Intel) and Linux.

## Download

Get the latest version from the [Releases page](https://github.com/Elphkun/KitSpc2Midi/releases).
Nothing else needs installing.

- **Windows**: `KitSPC2MIDI-<version>-windows-x64.zip`. Unzip it anywhere and run
  `KitSPC2MIDI.exe`. Windows SmartScreen may warn about an unknown publisher: choose
  **More info**, then **Run anyway**.
- **macOS**: `…-macos-apple-silicon.zip` for M1 and later, `…-macos-intel.zip` for older Macs.
  Unzip it and drag `KitSPC2MIDI.app` to Applications. The app isn't signed by an Apple
  developer account, so the first time macOS will refuse to open it: open **System Settings >
  Privacy & Security**, scroll down and click **Open Anyway** (on macOS 14 and older,
  Control-click the app and choose **Open**). Or, in Terminal:
  `xattr -dr com.apple.quarantine /Applications/KitSPC2MIDI.app` (and the same for
  `spc2midi`). **Listen** opens the song in your default audio player.
- **Linux**: `…-linux-x64.tar.gz`. Unpack it with `tar -xzf` and run `./KitSPC2MIDI` or
  `./spc2midi`. **Listen** opens the song in your default audio player.

## What it makes

For each song, any of:

- **MIDI as played**: one track per SNES voice, every note as the chip plays it, vibrato and
  slides as pitch bend, volume as expression, each sample as a General MIDI instrument and drums
  on channel 10. The intro plus the loop twice (or as many times as you like).
- **MIDI quantized**: the score's notes on the beat grid, as a MIDI file.
- **Score (MusicXML)**: tempo, time signature, key, bar lines, repeat signs around the loop,
  parts named by instrument, the melody first. Opens in MuseScore, Finale, Sibelius, Dorico.
  Optionally one file per part as well.
- **SoundFont**: the song's own samples as `<name>.sf2`, tuned and looped, with a drum kit, and
  `<name> (snes).mid` that plays with it, so the MIDI sounds like the SNES.

## How it works

- **Emulation.** An SPC700 + S-DSP emulator (ported from [LakeSnes](https://github.com/angelo-wf/LakeSnes))
  plays the song about 50 times faster than real time, and a recorder logs every voice's
  key-ons, key-offs, pitch, sample, envelope and volume each millisecond. SPC files load with
  their ID666 tags (text and binary).
- **Samples and tuning.** Every sample the song uses is decoded from audio RAM, fingerprinted,
  and its pitch found, then nudged so the notes it plays land on whole keys.
- **Instrument guesses.** Each sample is measured (tone color, attack, whether it holds or dies
  away, vibrato, noise, playing range) and given a General MIDI instrument. A voice that switches
  samples mid-song gets a program change there. Samples with no steady pitch, and noise voices,
  go to the drum track, each on its own key.
- **Loop finding.** Where the song starts repeating (or ends). The MIDI plays the intro and the
  loop; the score writes the loop once between repeat signs.
- **Tempo, meter, key and bar lines**, with KitsuNeSF2Midi's beat finder and quantizer, plus:
  - **keeping the beat across slips**: SNES drivers sometimes hold a note a step longer than
    written, and everything after it lands late. The score takes that step out so the bass and
    chords stay on the beat.
  - **loose timing** for songs played loosely around a steady beat: notes near a beat go to it,
    and short gaps aren't written as rests.
- **Arranging for the page.** A voice that doubles another, or fakes an echo by playing the same
  notes a moment later (even spread over several voices), is left out of the score; voices with
  the same instrument that move together become one part with chords; wide parts get two staves.
- **Notes held through the echo.** SNES drivers often cut a note short and let the DSP echo (the
  chip's reverb) carry it. Readable and Balanced write such a note as long as it is heard.
- **Melody and countermelody.** The part carrying the tune (the high line that sings: mostly
  steps and small skips, there through most of the song) goes first, named "Melody", at f over an
  mp band; a second line that stands out goes second as the countermelody, at mf. The tune can be
  handed from part to part phrase by phrase. The as-played MIDI keeps the chip's levels.

The as-played MIDI keeps every voice, whatever the score leaves out.

## The detail slider

- **Readable**: voices merged into instrument parts, doublings and echoes left out, arpeggios as
  the note they land on, no grace notes or slide marks, loose timing where the song calls for it.
- **Balanced** (default): the same parts, with grace notes, slides and arpeggio chords.
- **Detailed**: every voice its own part, every ornament written out, exact timing.
- **Custom**: any of the switches below the slider set by hand (grace notes, triplets, swing,
  trills, chords, echo hold, staves, rhythm grid and so on).

## The app

Run `KitSPC2MIDI` (the `KitSpc2Midi.Gui` project), or drop an `.spc`, an `.rsn` or a folder on it.

- **Open** an SPC, an RSN (or `.rar`, `.zip`, `.7z`) or a whole folder. Click a song to preview
  it; checked songs are exported.
- **Score detail**: the Readable / Balanced / Detailed slider, and the Custom switches.
- **Voices**: choose which of the eight SNES voices go in the MIDI and the score; **Only** exports
  just that voice (press again for all).
- **Score parts**: the parts the score will have, with each part's staff (auto, treble, treble 8va,
  bass, bass 8vb or grand staff), and **Melody** / **Counter** ticks to choose the lead lines
  yourself.
- **Instruments**: pick what each sample is written as. The pick is kept for every song in the
  game that uses the sample.
- **Rhythm grid**: if the bars look wrong, set the step, steps per beat, time signature or where
  bar lines start, or try one of the suggested steps.
- **Preview**: a piano roll of the notes as played (outlines) against the notes as written
  (filled blocks), with bar numbers and zoom. Drag the bar above it to give it more room; the app
  remembers.
- **Listen**: plays the song as the SNES plays it, up to where the MIDI stops.
- **Export**: MIDI as played, MIDI quantized, Score (MusicXML), each part as its own score,
  SoundFont, into the **Save to** folder. **Open score** opens the result in your notation app.

### A game's instruments file

Picks made in the app (or with `spc2midi pick`) are saved to `<game>.instruments.json` beside
`<game>.rsn` (or `instruments.json` beside loose SPCs; `%APPDATA%\KitSPC2MIDI\games` if that
folder can't be written). Instruments are kept by sample fingerprint, so every song in the game
that uses the sample follows; the melody and countermelody are kept per song. Every conversion of
the game, in the app and on the command line, uses the file.

### Instrument library

Library files ([library/README.md](library/README.md)) name samples by fingerprint across games
and say what they are, overriding the guesses. `spc2midi library` writes a starter file.

## Command line

```
spc2midi convert <file.spc|file.rsn|folder> [--track N|name] [--seconds S] [--out file.mid|folder] [--no-bend] [--no-expression] [--no-snap]
                 [--piano] [--keep-drums] [--library file.json|folder]... [--soundfont]
                 [--sheet] [--detail readable|balanced|detailed] [--loops N] [--part-files]
                 [--keep-doubles] [--keep-echoes] [--no-chords] [--keep-voices] [--no-echo-hold]
                 [--no-triplets] [--no-swing] [--no-realign] [--meter 3/4] [--grid FRAMES]
                 [--units-per-beat N] [--bar-offset N] [--arpeggios chord|last]
                 [--staff auto|single] [--part-staff "Name=bass"] [--split-at C4] [--exclude "Voice 3,Drums"]
                 [--timing auto|exact|loose|0..0.45] [--strict-split] [--min-seconds N]
                 [--melody "Part name"] [--no-melody] [--countermelody "Part name"|none]
                 [--game-file file.json] [--no-game-file]
spc2midi pick    <file.rsn|file.spc> --track N|name [--sample 0D=33]... [--melody "Part name"|auto]
                 [--countermelody "Part name"|none|auto]
                 save picks to the game's instruments file; with nothing to set, list the samples and parts
spc2midi info    <file.spc|file.rsn> [--track N|name]   tags, and each sample: pitch, instrument, measurements, fingerprint
spc2midi library <file.spc|file.rsn|folder> [--out file.json]   starter library file with the guesses filled in
spc2midi notes   <file.spc|file.rsn> [--track N|name] [--seconds S] [--voice N]
spc2midi wav     <file.spc|file.rsn> [--track N|name] [--seconds S] [--out file.wav]
spc2midi report  <file.spc|file.rsn|folder> [--csv out.csv]   one line per song: loop, tempo, meter, grid fit, voices, instruments
```

`report` runs every song it finds (archives included, in parallel) and prints its loop (or
where it ends), tempo, time signature, beat-grid fit, voice and note counts and the instrument
each voice was given, plus a summary: how many songs loop, how many fit the grid, which threw.
`--csv` writes the same table for a spreadsheet. It's the tool for checking a change across a
whole library.

`--sheet` also writes `<name>.musicxml` and `<name> (quantized).mid`. With loop finding (the
default), a song plays until it loops; `--seconds` sets the length when no loop is found.

A few options worth knowing:

- `--detail readable|balanced|detailed` picks the level, as the app's slider does; the other
  score options adjust it from there (Custom).
- `--timing` sets how loosely notes are rounded onto beats and half beats. `auto` (the default)
  goes loose only for songs whose notes sit loosely around a steady beat; `exact` puts every note
  on the nearest step; a number from 0 to 0.45 sets the tolerance yourself.
- `--melody` and `--countermelody` choose the lead part and the second singing line by name;
  `--no-melody` and `--countermelody none` turn them off.
- `--no-echo-hold` writes notes as long as the voice plays them, not as long as the echo carries
  them.
- `--exclude` leaves voices or parts out of the score; `--part-files` also writes each part as its
  own MusicXML file; `--min-seconds` skips jingles shorter than that.

RSN files (a game's SPCs packed as a RAR archive, usually with an `info.txt`) work anywhere an
SPC does, and so do `.rar`, `.zip` and `.7z` archives of SPCs; folders are searched for both.
`convert` and `library` take every song in an archive, writing `game.rsn`'s MIDI files to a
`game` folder beside it. `info`, `notes` and `wav` take one song, picked with `--track` (a
number from 1, or a name such as `smt-17`). `info` on an archive with no `--track` prints its
`info.txt` and lists the songs.

## Known limits

- **Voices that loop at different lengths.** When the parts of a song loop independently, the
  whole song only repeats once they line up again, so the loop can be much longer than the tag
  (Chrono Trigger's "Lavos Stirs": 66 s). A drum track alone drifting against the tune is handled:
  the tune's own loop is used when the tag agrees (Mega Man X's "Get a Weapon").
- **Songs that need the main CPU.** Some drivers wait for the game to send them commands.
  A stand-in answers the common cases (Clay Fighter's fight themes now play), but a song that
  needs the game to feed it notes or data can still come out incomplete.
- **Changing tempo.** The beat grid fits one tempo per section; rubato or gradual tempo changes
  fit it less well.
- **Instruments.** Some sample shapes are ambiguous (brass vs strings, guitar): pick those by
  hand per game (`spc2midi pick`, or the app's instrument list).
- **Range.** A few notes per song can still fall outside the chosen instrument's range.
- **Files without music.** Some SPC files hold only a sound effect or the tail of one
  (Final Fantasy 6's "Grand Finale (part 1)" is a fading noise sound): there is nothing to write.

## Reporting a problem

If a song comes out wrong, please [open an issue](https://github.com/Elphkun/KitSpc2Midi/issues).
What helps most:

- the **game and song**: the RSN name and track (for example `smt.rsn`, track 17 or `smt-17`), or
  the SPC file name;
- **what sounds or looks off**, and where: wrong instrument, notes missing, the loop in the wrong
  place, bars off the beat, the wrong part as the melody...; a bar number or a time helps;
- the **detail level** and any settings you changed;
- a screenshot of the preview or the score, if it shows the problem.

Ideas and requests are welcome too.

## Building

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Open
`KitSpc2Midi.sln` in Visual Studio 2022, or:

```
dotnet build
dotnet test
dotnet run --project src/KitSpc2Midi.Cli -- convert "path/to/song.spc"
```

Tests that use real songs look for them in `test-files/` (not committed), in the folder named
by the `KITSPC2MIDI_SONGS` environment variable, or in an `SPCs` folder in your home folder
(subfolders included). They use `smt-17.spc` (Shin Megami Tensei, "Jakyou") and `dance-05.spc`
(Tuff E Nuff, "Syoh"), and skip any that aren't found.

### Making a release

Push a tag named for the version, for example `v0.2.0`. The release workflow
(`.github/workflows/release.yml`) runs the tests, builds Windows, macOS (Apple silicon and Intel)
and Linux packages with the version from the tag, and puts them on a new GitHub release. A tag
with a dash, like `v0.2.0-beta`, makes a pre-release. **Run workflow** on the Actions tab builds
the same packages as downloads, without a release.

## Thanks

- [snesmusic.org](https://snesmusic.org), whose SPC sets (thousands of songs across over
  1,500 games) were the test library for this project: loops, tempos, instruments and every fix
  were checked against them.
- angelo_wf and the LakeSnes contributors, for an emulator clear enough to port.
- The original SPC2MIDI, which showed it could be done.

## License

KitSPC2MIDI is released under the [MIT License](LICENSE). It uses LakeSnes (MIT), code from
KitsuNeSF2Midi (MIT), SharpCompress (MIT), Avalonia (MIT) with the Inter font (SIL Open Font
License) and SkiaSharp (MIT); their notices are in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md),
which ships beside the program.

SNES music belongs to its composers and publishers. KitSPC2MIDI ships no game music; convert
music you own.
