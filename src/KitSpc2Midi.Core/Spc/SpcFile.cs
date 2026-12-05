using System.Text;

namespace KitSpc2Midi.Core.Spc;

/// <summary>
/// An SPC file: a snapshot of the SNES sound system (SPC700 registers, 64 KB of audio RAM,
/// the 128 DSP registers) taken while a song plays, plus ID666 tags.
/// </summary>
public sealed class SpcFile
{
    public const int MinLength = 0x10200;
    private const string Signature = "SNES-SPC700 Sound File Data";

    public int PC { get; private init; }
    public int A { get; private init; }
    public int X { get; private init; }
    public int Y { get; private init; }
    public int Psw { get; private init; }
    public int SP { get; private init; }
    public byte[] Ram { get; private init; } = Array.Empty<byte>();
    public byte[] DspRegisters { get; private init; } = Array.Empty<byte>();
    public byte[] IplRam { get; private init; } = Array.Empty<byte>();

    public string SongTitle { get; private init; } = "";
    public string GameTitle { get; private init; } = "";
    public string Dumper { get; private init; } = "";
    public string Comments { get; private init; } = "";
    public string Artist { get; private init; } = "";
    /// <summary>How long the dumper says to play the song before fading, in seconds (0 = not given).</summary>
    public int PlaySeconds { get; private init; }
    /// <summary>Fade-out length in milliseconds (0 = not given).</summary>
    public int FadeMillis { get; private init; }

    /// <summary>A display title: "Game - Song", or what's available.</summary>
    public string Title =>
        GameTitle.Length > 0 && SongTitle.Length > 0 ? $"{GameTitle} - {SongTitle}" :
        SongTitle.Length > 0 ? SongTitle : GameTitle;

    public static SpcFile Load(string path) => Parse(File.ReadAllBytes(path));

    public static SpcFile Parse(byte[] d)
    {
        if (d.Length < MinLength || Encoding.ASCII.GetString(d, 0, Signature.Length) != Signature)
            throw new InvalidDataException("Not an SPC file (missing the SNES-SPC700 signature or too short).");

        bool hasTags = d[0x23] == 26;
        bool binary = hasTags && IsBinaryTags(d);

        string Text(int at, int len) => hasTags ? Clean(d, at, len) : "";
        int seconds = 0, fade = 0;
        string artist = "";
        if (hasTags)
        {
            if (binary)
            {
                seconds = d[0xa9] | (d[0xaa] << 8) | (d[0xab] << 16);
                fade = d[0xac] | (d[0xad] << 8) | (d[0xae] << 16) | (d[0xaf] << 24);
                artist = Clean(d, 0xb0, 32);
            }
            else
            {
                int.TryParse(Clean(d, 0xa9, 3), out seconds);
                int.TryParse(Clean(d, 0xac, 5), out fade);
                artist = Clean(d, 0xb1, 32);
            }
        }

        return new SpcFile
        {
            PC = d[0x25] | (d[0x26] << 8),
            A = d[0x27], X = d[0x28], Y = d[0x29], Psw = d[0x2a], SP = d[0x2b],
            Ram = d[0x100..0x10100],
            DspRegisters = d[0x10100..0x10180],
            IplRam = d[0x101c0..0x10200],
            SongTitle = Text(0x2e, 32),
            GameTitle = Text(0x4e, 32),
            Dumper = Text(0x6e, 16),
            Comments = Text(0x7e, 32),
            Artist = artist,
            PlaySeconds = seconds,
            FadeMillis = fade,
        };
    }

    // ID666 comes in a text and a binary layout that differ only from the length field on.
    // The text layout has digits (or nothing) where the binary one has raw numbers.
    private static bool IsBinaryTags(byte[] d)
    {
        static bool TextField(byte[] d, int at, int len)
        {
            for (int i = at; i < at + len; i++)
            {
                byte b = d[i];
                if (b == 0) return true;
                if (b < '0' || b > '9') return false;
            }
            return true;
        }
        // The date field (0x9e) in text form is "MM/DD/YYYY" or empty; binary songs leave it as numbers.
        bool lengthIsText = TextField(d, 0xa9, 3) && TextField(d, 0xac, 5);
        if (!lengthIsText) return true;
        // Both readings possible: text if the artist starts at 0xb1 (byte 0xb0 is part of the fade digits or 0).
        return d[0xb0] != 0 && (d[0xb0] < '0' || d[0xb0] > '9') && d[0xb1] == 0;
    }

    private static string Clean(byte[] d, int at, int len)
    {
        int end = at;
        while (end < at + len && d[end] != 0) end++;
        // Tags are usually ASCII; some Japanese rips use Shift-JIS, which Latin1 keeps readable as bytes.
        return Encoding.Latin1.GetString(d, at, end - at).Trim();
    }
}
