# Instrument library

Library files say what a game's samples are, so its songs come out with the right instruments.
Each `.json` file here is copied next to the program and loaded at start, in name order; files in
`%APPDATA%\KitSPC2MIDI\library` load after these, and `--library` files after that. A later file
can override any field of an earlier entry.

A sample is matched by its **fingerprint** (a hash of its BRR data), which `spc2midi info` prints.
The same sample in another song or game matches too.

```json
{
  "description": "Shin Megami Tensei",
  "samples": [
    { "hash": "8FC8C5C20C4998D0", "name": "Cathedral organ", "program": 19 },
    { "hash": "5E1F09EEEC4D9EBF", "name": "Pedal organ", "program": 19, "transpose": 12 },
    { "hash": "95936F16E3230D79", "name": "Kick", "drumKey": 36 }
  ]
}
```

- `program`: General MIDI program, 0-127 (19 = Church Organ, 33 = Electric Bass, 48 = Strings...).
- `drumKey`: makes the sample a drum on this General MIDI drum key (36 kick, 38 snare, 42 closed hat, 49 crash...).
- `tonal`: `true` keeps a sample tonal even if it sounds like a drum.
- `transpose`: semitones to move its notes, for a sample whose pitch was found an octave off.
- `name`, `source`: for people; `name` also shows in the MIDI's text events.

`spc2midi library <song.spc|folder>` writes a starter file for a song or a whole game, with the
guesses filled in, ready to correct.
