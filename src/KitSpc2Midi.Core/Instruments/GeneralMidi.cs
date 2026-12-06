namespace KitSpc2Midi.Core.Instruments;

public static class GeneralMidi
{
    public static readonly string[] Programs =
    {
        "Acoustic Grand Piano", "Bright Acoustic Piano", "Electric Grand Piano", "Honky-tonk Piano", "Electric Piano 1", "Electric Piano 2", "Harpsichord", "Clavinet",
        "Celesta", "Glockenspiel", "Music Box", "Vibraphone", "Marimba", "Xylophone", "Tubular Bells", "Dulcimer",
        "Drawbar Organ", "Percussive Organ", "Rock Organ", "Church Organ", "Reed Organ", "Accordion", "Harmonica", "Tango Accordion",
        "Acoustic Guitar (nylon)", "Acoustic Guitar (steel)", "Electric Guitar (jazz)", "Electric Guitar (clean)", "Electric Guitar (muted)", "Overdriven Guitar", "Distortion Guitar", "Guitar Harmonics",
        "Acoustic Bass", "Electric Bass (finger)", "Electric Bass (pick)", "Fretless Bass", "Slap Bass 1", "Slap Bass 2", "Synth Bass 1", "Synth Bass 2",
        "Violin", "Viola", "Cello", "Contrabass", "Tremolo Strings", "Pizzicato Strings", "Orchestral Harp", "Timpani",
        "String Ensemble 1", "String Ensemble 2", "Synth Strings 1", "Synth Strings 2", "Choir Aahs", "Voice Oohs", "Synth Voice", "Orchestra Hit",
        "Trumpet", "Trombone", "Tuba", "Muted Trumpet", "French Horn", "Brass Section", "Synth Brass 1", "Synth Brass 2",
        "Soprano Sax", "Alto Sax", "Tenor Sax", "Baritone Sax", "Oboe", "English Horn", "Bassoon", "Clarinet",
        "Piccolo", "Flute", "Recorder", "Pan Flute", "Blown Bottle", "Shakuhachi", "Whistle", "Ocarina",
        "Lead 1 (square)", "Lead 2 (sawtooth)", "Lead 3 (calliope)", "Lead 4 (chiff)", "Lead 5 (charang)", "Lead 6 (voice)", "Lead 7 (fifths)", "Lead 8 (bass + lead)",
        "Pad 1 (new age)", "Pad 2 (warm)", "Pad 3 (polysynth)", "Pad 4 (choir)", "Pad 5 (bowed)", "Pad 6 (metallic)", "Pad 7 (halo)", "Pad 8 (sweep)",
        "FX 1 (rain)", "FX 2 (soundtrack)", "FX 3 (crystal)", "FX 4 (atmosphere)", "FX 5 (brightness)", "FX 6 (goblins)", "FX 7 (echoes)", "FX 8 (sci-fi)",
        "Sitar", "Banjo", "Shamisen", "Koto", "Kalimba", "Bagpipe", "Fiddle", "Shanai",
        "Tinkle Bell", "Agogo", "Steel Drums", "Woodblock", "Taiko Drum", "Melodic Tom", "Synth Drum", "Reverse Cymbal",
        "Guitar Fret Noise", "Breath Noise", "Seashore", "Bird Tweet", "Telephone Ring", "Helicopter", "Applause", "Gunshot",
    };

    private static readonly Dictionary<int, string> DrumNames = new()
    {
        [35] = "Acoustic Bass Drum", [36] = "Bass Drum", [37] = "Side Stick", [38] = "Snare", [39] = "Hand Clap", [40] = "Electric Snare",
        [41] = "Low Floor Tom", [42] = "Closed Hi-hat", [43] = "High Floor Tom", [44] = "Pedal Hi-hat", [45] = "Low Tom", [46] = "Open Hi-hat",
        [47] = "Low-mid Tom", [48] = "Hi-mid Tom", [49] = "Crash Cymbal", [50] = "High Tom", [51] = "Ride Cymbal", [52] = "Chinese Cymbal",
        [53] = "Ride Bell", [54] = "Tambourine", [55] = "Splash Cymbal", [56] = "Cowbell", [57] = "Crash Cymbal 2", [59] = "Ride Cymbal 2",
        [60] = "Hi Bongo", [61] = "Low Bongo", [62] = "Mute Hi Conga", [63] = "Open Hi Conga", [64] = "Low Conga", [69] = "Cabasa",
        [70] = "Maracas", [75] = "Claves", [76] = "Hi Wood Block", [77] = "Low Wood Block", [81] = "Open Triangle",
    };

    public static string ProgramName(int program) => program is >= 0 and < 128 ? Programs[program] : $"Program {program}";
    /// <summary>
    /// The keys an instrument can play, roughly (a player's practical range; synths and pianos
    /// the keyboard's). For spotting notes a score couldn't give that player.
    /// </summary>
    public static (int Low, int High) Range(int program) => program switch
    {
        >= 0 and <= 7 => (21, 108),
        >= 8 and <= 15 => (36, 108),
        >= 16 and <= 23 => (24, 108),
        >= 24 and <= 31 => (40, 88),
        // Basses as they sound (written an octave higher). SNES bass lines go deep: a five-string
        // reaches B0, a contrabass with its extension C1, and a synth bass the bottom of the keyboard.
        >= 32 and <= 37 => (23, 67), 38 or 39 => (21, 72),
        40 => (55, 103), 41 => (48, 91), 42 => (36, 76), 43 => (24, 67), 47 => (40, 55),
        >= 44 and <= 46 => (23, 103),
        >= 48 and <= 55 => (28, 96),
        56 or 59 => (52, 84), 57 => (40, 77), 58 => (28, 58), 60 => (34, 77),
        >= 61 and <= 63 => (34, 84),
        68 => (58, 91), 69 => (52, 81), 70 => (34, 75), 71 => (50, 94),
        >= 64 and <= 67 => (40, 88),
        72 => (74, 108),
        >= 73 and <= 79 => (60, 96),
        >= 104 and <= 111 => (36, 96),
        _ => (21, 108),
    };

    public static string DrumName(int key) => DrumNames.TryGetValue(key, out var n) ? n : $"Drum {key}";
}
