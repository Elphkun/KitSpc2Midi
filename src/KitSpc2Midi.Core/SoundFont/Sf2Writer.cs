using System.Text;

namespace KitSpc2Midi.Core.SoundFont;

/// <summary>A sample to put in a SoundFont, with how it's tuned and looped.</summary>
/// <param name="Name">Up to 20 characters.</param>
/// <param name="Pcm">16-bit mono at <paramref name="Rate"/>.</param>
/// <param name="LoopStart">Where the loop starts, or -1 for a one-shot (the loop runs to the end).</param>
/// <param name="RootKey">The MIDI key the sample sounds at when played at its own rate (fractional).</param>
public sealed record Sf2Sample(string Name, short[] Pcm, int Rate, int LoopStart, double RootKey);

/// <summary>A melodic preset: one sample across the whole keyboard.</summary>
public sealed record Sf2Preset(string Name, int Bank, int Program, int Sample);

/// <summary>One drum: a sample on one key, tuned by <paramref name="Semitones"/> from its own rate.</summary>
public sealed record Sf2Drum(int Key, int Sample, double Semitones);

/// <summary>
/// Writes a SoundFont 2.01 file. Each melodic preset plays one sample, tuned so MIDI keys land
/// where the song plays them; the drum kit (bank 128) puts each drum sample on its own key.
/// Envelopes are flat (instant attack, full sustain, short release): the MIDI's CC11
/// expression already carries the song's own envelopes.
/// </summary>
public static class Sf2Writer
{
    // Generator numbers (SoundFont 2.01 section 8.1.2).
    private const ushort GenStartLoopOffset = 2, GenEndLoopOffset = 3, GenFineTune = 52, GenCoarseTune = 51;
    private const ushort GenReleaseVolEnv = 38, GenKeyRange = 43, GenSampleModes = 54, GenOverridingRootKey = 58;
    private const ushort GenInstrument = 41, GenSampleId = 53;
    /// <summary>Release time of 30 ms, in timecents (1200 * log2 seconds). The SNES releases in about 8 ms.</summary>
    private const short ReleaseTimecents = -6070;
    private const int Padding = 46; // zero samples after each sample, as the format requires

    public static void Write(string path, string name, IReadOnlyList<Sf2Sample> samples, IReadOnlyList<Sf2Preset> presets, IReadOnlyList<Sf2Drum> drums, string drumKitName = "SNES drums")
    {
        // ---- sample data: each sample, 8 points of loop continuation, then padding ----
        var smpl = new List<short>();
        var starts = new List<(int Start, int End, int LoopStart, int LoopEnd)>();
        foreach (var s in samples)
        {
            int start = smpl.Count;
            smpl.AddRange(s.Pcm);
            int loopStart, loopEnd;
            if (s.LoopStart >= 0 && s.LoopStart < s.Pcm.Length)
            {
                loopStart = start + s.LoopStart;
                loopEnd = start + s.Pcm.Length;
                int loopLen = s.Pcm.Length - s.LoopStart;
                for (int i = 0; i < 8; i++) smpl.Add(s.Pcm[s.LoopStart + i % loopLen]);
            }
            else
            {
                loopStart = start;
                loopEnd = start + Math.Max(1, s.Pcm.Length - 1);
                for (int i = 0; i < 8; i++) smpl.Add(0);
            }
            int end = smpl.Count;
            for (int i = 0; i < Padding; i++) smpl.Add(0);
            starts.Add((start, end, loopStart, loopEnd));
        }

        // ---- instruments: one per melodic preset, and one drum kit ----
        var inst = new List<(string Name, int FirstBag)>();
        var ibag = new List<(int Gen, int Mod)>();
        var igen = new List<(ushort Op, short Amount)>();
        void Zone(params (ushort, short)[] gens) { ibag.Add((igen.Count, 0)); igen.AddRange(gens); }

        (ushort, short) Range(int lo, int hi) => (GenKeyRange, (short)(lo | (hi << 8)));
        (ushort, short) Modes(Sf2Sample s) => (GenSampleModes, (short)(s.LoopStart >= 0 ? 1 : 0));

        var presetInstrument = new List<int>();
        foreach (var p in presets)
        {
            var s = samples[p.Sample];
            presetInstrument.Add(inst.Count);
            inst.Add((p.Name, ibag.Count));
            Zone(Range(0, 127), (GenReleaseVolEnv, ReleaseTimecents), Modes(s), (GenSampleId, (short)p.Sample));
        }
        int kitInstrument = -1;
        if (drums.Count > 0)
        {
            kitInstrument = inst.Count;
            inst.Add((drumKitName, ibag.Count));
            foreach (var d in drums.OrderBy(d => d.Key))
            {
                var s = samples[d.Sample];
                // Root the sample on its own key (played there at its own rate), then tune it to the pitch the song plays it at.
                double total = d.Semitones;
                int coarse = (int)Math.Round(total);
                int fine = (int)Math.Round((total - coarse) * 100);
                Zone(Range(d.Key, d.Key), (GenCoarseTune, (short)coarse), (GenFineTune, (short)fine),
                     (GenReleaseVolEnv, ReleaseTimecents), Modes(s), (GenOverridingRootKey, (short)d.Key), (GenSampleId, (short)d.Sample));
            }
        }
        inst.Add(("EOI", ibag.Count));
        ibag.Add((igen.Count, 0));
        igen.Add((0, 0));

        // ---- presets ----
        var phdr = new List<(string Name, int Program, int Bank, int FirstBag)>();
        var pbag = new List<(int Gen, int Mod)>();
        var pgen = new List<(ushort Op, short Amount)>();
        for (int i = 0; i < presets.Count; i++)
        {
            phdr.Add((presets[i].Name, presets[i].Program, presets[i].Bank, pbag.Count));
            pbag.Add((pgen.Count, 0));
            pgen.Add((GenInstrument, (short)presetInstrument[i]));
        }
        if (kitInstrument >= 0)
        {
            phdr.Add((drumKitName, 0, 128, pbag.Count));
            pbag.Add((pgen.Count, 0));
            pgen.Add((GenInstrument, (short)kitInstrument));
        }
        phdr.Add(("EOP", 0, 0, pbag.Count));
        pbag.Add((pgen.Count, 0));
        pgen.Add((0, 0));

        // ---- write ----
        using var ms = new MemoryStream();
        var w = new BinaryWriter(ms);

        long riff = Begin(w, "RIFF"); w.Write("sfbk"u8);

        long info = Begin(w, "LIST"); w.Write("INFO"u8);
        Chunk(w, "ifil", b => { b.Write((ushort)2); b.Write((ushort)1); });
        Chunk(w, "isng", b => Str(b, "EMU8000", EvenLength("EMU8000")));
        Chunk(w, "INAM", b => Str(b, name, EvenLength(name)));
        Chunk(w, "ISFT", b => Str(b, "KitSPC2MIDI", EvenLength("KitSPC2MIDI")));
        End(w, info);

        long sdta = Begin(w, "LIST"); w.Write("sdta"u8);
        Chunk(w, "smpl", b => { foreach (var v in smpl) b.Write(v); });
        End(w, sdta);

        long pdta = Begin(w, "LIST"); w.Write("pdta"u8);
        Chunk(w, "phdr", b =>
        {
            foreach (var p in phdr)
            {
                Str(b, p.Name, 20); b.Write((ushort)p.Program); b.Write((ushort)p.Bank); b.Write((ushort)p.FirstBag);
                b.Write(0u); b.Write(0u); b.Write(0u);
            }
        });
        Chunk(w, "pbag", b => { foreach (var x in pbag) { b.Write((ushort)x.Gen); b.Write((ushort)x.Mod); } });
        Chunk(w, "pmod", b => b.Write(new byte[10]));
        Chunk(w, "pgen", b => { foreach (var g in pgen) { b.Write(g.Op); b.Write(g.Amount); } });
        Chunk(w, "inst", b => { foreach (var i in inst) { Str(b, i.Name, 20); b.Write((ushort)i.FirstBag); } });
        Chunk(w, "ibag", b => { foreach (var x in ibag) { b.Write((ushort)x.Gen); b.Write((ushort)x.Mod); } });
        Chunk(w, "imod", b => b.Write(new byte[10]));
        Chunk(w, "igen", b => { foreach (var g in igen) { b.Write(g.Op); b.Write(g.Amount); } });
        Chunk(w, "shdr", b =>
        {
            for (int i = 0; i < samples.Count; i++)
            {
                var s = samples[i];
                var (start, end, ls, le) = starts[i];
                int root = (int)Math.Round(s.RootKey);
                int correction = (int)Math.Round((root - s.RootKey) * 100);
                Str(b, s.Name, 20);
                b.Write((uint)start); b.Write((uint)end); b.Write((uint)ls); b.Write((uint)le);
                b.Write((uint)s.Rate);
                b.Write((byte)Math.Clamp(root, 0, 127));
                b.Write((sbyte)Math.Clamp(correction, -99, 99));
                b.Write((ushort)0); // sample link
                b.Write((ushort)1); // mono
            }
            Str(b, "EOS", 20);
            b.Write(new byte[26]);
        });
        End(w, pdta);
        End(w, riff);

        w.Flush();
        File.WriteAllBytes(path, ms.ToArray());
    }

    private static int EvenLength(string s) => (s.Length + 2) & ~1; // zero-terminated, padded to even

    private static void Str(BinaryWriter b, string s, int length)
    {
        var bytes = new byte[length];
        var src = Encoding.ASCII.GetBytes(s);
        Array.Copy(src, bytes, Math.Min(src.Length, length - 1));
        b.Write(bytes);
    }

    private static long Begin(BinaryWriter w, string id)
    {
        w.Write(Encoding.ASCII.GetBytes(id));
        long at = w.BaseStream.Position;
        w.Write(0u);
        return at;
    }

    private static void End(BinaryWriter w, long at)
    {
        long here = w.BaseStream.Position;
        w.BaseStream.Position = at;
        w.Write((uint)(here - at - 4));
        w.BaseStream.Position = here;
        if ((here & 1) != 0) w.Write((byte)0);
    }

    private static void Chunk(BinaryWriter w, string id, Action<BinaryWriter> body)
    {
        long at = Begin(w, id);
        body(w);
        End(w, at);
    }
}
