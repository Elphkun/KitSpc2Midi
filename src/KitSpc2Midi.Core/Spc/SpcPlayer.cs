using KitSpc2Midi.Core.Emulation;

namespace KitSpc2Midi.Core.Spc;

/// <summary>What one DSP voice was doing at one moment.</summary>
/// <param name="Pitch">The 14-bit pitch register ($1000 = the sample's own rate).</param>
/// <param name="Sample">Which sample (SRCN) the voice plays.</param>
/// <param name="Envelope">Envelope level, 0-$7FF.</param>
/// <param name="VolumeL">Left volume, -128..127.</param>
/// <param name="VolumeR">Right volume, -128..127.</param>
/// <param name="Noise">The voice plays the noise generator instead of its sample.</param>
public readonly record struct VoiceState(int Pitch, int Sample, int Envelope, int VolumeL, int VolumeR, bool Noise)
{
    /// <summary>How loud the voice is, 0-1 (envelope times the louder of its two volumes).</summary>
    public double Level => Envelope / 2047.0 * Math.Max(Math.Abs(VolumeL), Math.Abs(VolumeR)) / 128.0;
}

/// <summary>A key-on: the moment a voice starts its sample from the beginning.</summary>
/// <param name="Tick">Tick (see <see cref="VoiceLog.TickSeconds"/>) where the sample starts.</param>
public readonly record struct KeyOn(int Tick, int Sample, int Pitch);

/// <summary>Everything the 8 voices did while a song played, tick by tick.</summary>
public sealed class VoiceLog
{
    /// <summary>DSP samples per tick. 32 samples = 1 ms, finer than any driver updates its voices.</summary>
    public const int SamplesPerTick = 32;
    public const double TickSeconds = SamplesPerTick / (double)Apu.SampleRate;

    public required int Ticks { get; init; }
    /// <summary>[voice][tick]</summary>
    public required VoiceState[][] States { get; init; }
    /// <summary>Key-ons per voice, in order.</summary>
    public required List<KeyOn>[] KeyOns { get; init; }
    /// <summary>Key-offs per voice (ticks), in order.</summary>
    public required List<int>[] KeyOffs { get; init; }
    /// <summary>Every sample a voice was keyed on with, decoded from audio RAM at the time.</summary>
    public required SampleBank Samples { get; init; }
    /// <summary>The DSP's stereo output (interleaved L/R at 32 kHz), when asked for.</summary>
    public short[]? Audio { get; init; }
    /// <summary>The echo settings over the song.</summary>
    public EchoTimeline Echo { get; init; } = EchoTimeline.None;

    public double Seconds => Ticks * TickSeconds;
}

/// <summary>Plays an SPC file on the emulated sound system and logs what each voice does.</summary>
public static class SpcPlayer
{
    public static VoiceLog Play(SpcFile spc, double seconds, bool keepAudio = false)
    {
        var apu = new Apu();
        apu.RestoreIo(spc.Ram, spc.DspRegisters, spc.IplRam);
        apu.Cpu.SetState(spc.PC, spc.A, spc.X, spc.Y, spc.Psw, spc.SP);

        int ticks = (int)Math.Ceiling(seconds / VoiceLog.TickSeconds);
        var states = new VoiceState[8][];
        var keyOns = new List<KeyOn>[8];
        var keyOffs = new List<int>[8];
        for (int v = 0; v < 8; v++) { states[v] = new VoiceState[ticks]; keyOns[v] = new(); keyOffs[v] = new(); }
        var bank = new SampleBank();
        short[]? audio = keepAudio ? new short[(long)ticks * VoiceLog.SamplesPerTick * 2] : null;

        int tick = 0;
        long sampleIndex = 0;
        var dsp = apu.Dsp;
        dsp.KeyOnStarted = v =>
        {
            var c = dsp.channel[v];
            int t = Math.Min(tick, ticks - 1);
            keyOns[v].Add(new KeyOn(t, c.srcn, c.pitch));
            bank.Note(apu.Ram, dsp.dirPage, c.srcn);
        };
        var echo = new EchoTimeline(spc.DspRegisters);
        apu.DspWritten = (adr, val) =>
        {
            echo.Write(Math.Min(tick, ticks - 1), adr & 0x7F, val);
            // A key-off counts when it releases a voice that is sounding.
            if (adr != 0x5c || val == 0) return;
            for (int v = 0; v < 8; v++)
                if ((val & (1 << v)) != 0 && (keyOffs[v].Count == 0 || keyOffs[v][^1] != tick))
                    keyOffs[v].Add(Math.Min(tick, ticks - 1));
        };
        apu.SampleDone = () =>
        {
            if (audio != null && sampleIndex * 2 + 1 < audio.Length)
            {
                audio[sampleIndex * 2] = (short)dsp.sampleOutL;
                audio[sampleIndex * 2 + 1] = (short)dsp.sampleOutR;
            }
            sampleIndex++;
            if (sampleIndex % VoiceLog.SamplesPerTick == 0 && tick < ticks)
            {
                for (int v = 0; v < 8; v++)
                {
                    var c = dsp.channel[v];
                    states[v][tick] = new VoiceState(c.pitch, c.srcn, c.gain, c.volumeL, c.volumeR, c.useNoise);
                }
                tick++;
            }
        };

        while (tick < ticks) apu.RunCycles(VoiceLog.SamplesPerTick * 32 * 64);

        // A key-off written while the voice is already silent, or before its first key-on, means nothing.
        for (int v = 0; v < 8; v++)
            keyOffs[v].RemoveAll(t => states[v][t].Envelope == 0);

        return new VoiceLog { Ticks = ticks, States = states, KeyOns = keyOns, KeyOffs = keyOffs, Samples = bank, Audio = audio, Echo = echo };
    }

    /// <summary>Write the DSP output as a 16-bit stereo 32 kHz WAV file.</summary>
    public static void WriteWav(string path, short[] audio) => File.WriteAllBytes(path, ToWav(audio));

    /// <summary>The DSP output as the bytes of a 16-bit stereo 32 kHz WAV file.</summary>
    public static byte[] ToWav(short[] audio)
    {
        var ms = new MemoryStream(44 + audio.Length * 2);
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            int bytes = audio.Length * 2;
            w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
            w.Write(Apu.SampleRate); w.Write(Apu.SampleRate * 4); w.Write((short)4); w.Write((short)16);
            w.Write("data"u8); w.Write(bytes);
            foreach (var x in audio) w.Write(x);
        }
        return ms.ToArray();
    }
}
