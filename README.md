# KitSPC2MIDI

KitSPC2MIDI turns SNES music (`.spc` files) into MIDI, and (coming in a later step) sheet
music: a MusicXML score for MuseScore and other notation apps.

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

Every voice is still written as piano. Instruments, drums and the SoundFont come in step 2,
and the readable score (tempo, quantizing, MusicXML) in step 3. The notation code from
KitsuNeSF2Midi (`Notation/`, `Midi/`) is already carried over for that.

## Command line

```
spc2midi convert <file.spc|folder> [--seconds S] [--out file.mid|folder] [--no-bend] [--no-expression] [--no-snap]
spc2midi info    <file.spc>                     tags, and each sample's detected pitch
spc2midi notes   <file.spc> [--seconds S] [--voice N]
spc2midi wav     <file.spc> [--seconds S] [--out file.wav]
```

A song plays for the length in its tags (or 120 s) unless `--seconds` is given.

## Building

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Open
`KitSpc2Midi.sln` in Visual Studio 2022, or:

```
dotnet build
dotnet test
dotnet run --project src/KitSpc2Midi.Cli -- convert "path/to/song.spc"
```

Tests that use real songs look for them in `test-files/` (not committed). Put
`smt-17.spc` (Shin Megami Tensei, "Jakyou") there to run them.

## Credits

- SPC700 and DSP emulation: LakeSnes by angelo_wf and contributors, MIT License.
- Notation and MIDI code: KitsuNeSF2Midi.
