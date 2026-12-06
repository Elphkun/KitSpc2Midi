# KitSPC2MIDI

KitSPC2MIDI turns SNES music (`.spc` files) into MIDI and sheet music: a MusicXML score for
MuseScore and other notation apps.

It is a modern rebuild of the classic **SPC2MIDI** converter, in the spirit of
[KitsuNeSF2Midi](https://github.com/Elphkun/KitsuNeSF2Midi), with two goals that pull in
different directions: keep every detail of what the sound chip plays (data fidelity), and
produce a score a person can actually read and play (readability).

## Status

Step 1 of 4 (raw extraction) is in place:

- an SPC700 + S-DSP emulator (ported from [LakeSnes](https://github.com/angelo-wf/LakeSnes), MIT),
  which plays an SPC about 50 times faster than real time;
- an SPC loader with ID666 tags (text and binary);
- a recorder that logs every voice's key-ons, key-offs, pitch, sample, envelope and volume each millisecond;
- every sample the song uses is decoded from audio RAM, fingerprinted, and its pitch found
  (YIN), then nudged so the notes it plays land on whole keys ("tuning snap");
- a **detailed MIDI**: one track per DSP voice, a note per key-on (and per slur), vibrato and
  slides as pitch bend, envelopes as CC11, a text event wherever a voice changes sample.
  Noise voices go to the drum channel.

Step 2 (instruments) adds:

- **instrument guesses**: each sample is measured (tone color from its harmonics, how fast it
  starts, whether it holds or dies away, vibrato, how noisy it is) and given a General MIDI
  instrument family: organ, strings, bass, flute, brass, plucked and so on. A voice that switches
  samples mid-song gets a program change there.
- **drums**: samples with no steady pitch go to one drum track on channel 10, each on its own key
  (kick, snare, hats, cymbals, toms), as do noise voices.
- **library files** ([library/README.md](library/README.md)): JSON files that name samples by
  fingerprint and say what they are, overriding the guesses. `spc2midi library` writes a starter file.
- **SoundFont export**: `--soundfont` writes the song's own samples as `<name>.sf2`, tuned and
  looped, with a drum kit, and `<name> (snes).mid` that plays with it.

Step 3 (the readable score) adds:

- **loop finding**: where the song starts repeating (or ends). The MIDI plays the intro and the
  loop twice; the score writes the loop once between repeat signs.
- **tempo, meter, key and bar lines** with KitsuNeSF2Midi's beat finder and quantizer.
- **keeping the beat across slips**: SNES drivers sometimes hold a note a step longer than
  written, and everything after it lands a sixteenth late. The score takes that step out so the
  bass and chords stay on the beat (`--no-realign` turns this off).
- **arranging for the page**: a voice that doubles another, or fakes an echo by playing the same
  notes a moment later (even spread over several voices), is left out of the score; voices
  with the same instrument that move together become one part with chords; parts are named by
  instrument. The as-played MIDI keeps every voice.
- **notes held through the echo**: SNES drivers often cut a note short and let the DSP echo (the
  chip's reverb) carry it. Readable and Balanced write such a note as long as the echo keeps it
  sounding, up to the voice's next note; Detailed and the as-played MIDI keep the chip's lengths.
- **the detail slider**: Readable, Balanced, Detailed or Custom (`--detail` on the command line).
- **the app** (KitSPC2MIDI.exe): open an `.spc`, an `.rsn` or a folder of them, pick a song, slide the detail
  level, choose which voices go in the MIDI and the score and each part's staff, see the notes as
  played against the notes as written in the piano roll, listen to the song as the SNES plays
  it, and export the checked songs.

Picking by hand:

- **the melody leads**: the part carrying the tune (the high line that sings: mostly steps and
  small skips, the most going on, there through most of the song) goes first in the score and
  the quantized MIDI, named "Melody", at f over an mp band; a pad or string section carrying it
  becomes a solo voice of its family. The as-played MIDI is untouched. `--no-melody` turns it off.
- **a game's instruments file**: in the app, pick the instrument for any sample and tick the
  part that is the melody; on the command line, `spc2midi pick`. Picks go to `game.instruments.json`
  beside `game.rsn` (or `instruments.json` beside loose SPCs; `%APPDATA%\KitSPC2MIDI\games` if that
  folder can't be written). Instruments are kept by sample fingerprint, so every song in the game
  that uses the sample follows; the melody is kept per song. Every conversion of the game uses the file.

## The app

Run `KitSPC2MIDI.exe` (the `KitSpc2Midi.Gui` project), or drop an `.spc`, an `.rsn` or a folder on it.

## Command line

```
spc2midi convert <file.spc|file.rsn|folder> [--track N|name] [--seconds S] [--out file.mid|folder] [--no-bend] [--no-expression] [--no-snap]
                 [--piano] [--keep-drums] [--library file.json|folder]... [--soundfont]
                 [--sheet] [--detail readable|balanced|detailed] [--loops N] [--part-files]
                 [--keep-doubles] [--keep-echoes] [--no-chords] [--keep-voices] [--no-echo-hold]
                 [--no-triplets] [--no-swing] [--no-realign] [--meter 3/4] [--grid FRAMES]
                 [--units-per-beat N] [--bar-offset N] [--arpeggios chord|last]
                 [--staff auto|single] [--part-staff "Name=bass"] [--split-at C4] [--exclude "Voice 3,Drums"]
                 [--melody "Part name"] [--no-melody] [--game-file file.json] [--no-game-file]
spc2midi pick    <file.rsn|file.spc> --track N|name [--sample 0D=33]... [--melody "Part name"|auto]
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

## Credits

- SPC700 and DSP emulation: LakeSnes by angelo_wf and contributors, MIT License.
- Notation and MIDI code: KitsuNeSF2Midi.
- RSN, RAR, zip and 7z reading: [SharpCompress](https://github.com/adamhathcock/sharpcompress), MIT License.
