namespace KitSpc2Midi.Core.Emulation;

/// <summary>
/// The SNES audio unit as the SPC700 sees it: 64 KB of RAM, the I/O registers at $F0-$FF
/// (DSP address/data, CPU ports, timers), the IPL boot ROM, and the DSP clocked once
/// every 32 CPU cycles. Ported from LakeSnes by angelo_wf and contributors (MIT License,
/// https://github.com/angelo-wf/LakeSnes), snes/apu.c.
/// </summary>
internal sealed class Apu : ISpcBus
{
    /// <summary>SPC700 cycles per second.</summary>
    public const double CpuClock = 1_024_000;
    /// <summary>DSP output samples per second.</summary>
    public const int SampleRate = 32_000;

    private static readonly byte[] bootRom = {
        0xcd, 0xef, 0xbd, 0xe8, 0x00, 0xc6, 0x1d, 0xd0, 0xfc, 0x8f, 0xaa, 0xf4, 0x8f, 0xbb, 0xf5, 0x78,
        0xcc, 0xf4, 0xd0, 0xfb, 0x2f, 0x19, 0xeb, 0xf4, 0xd0, 0xfc, 0x7e, 0xf4, 0xd0, 0x0b, 0xe4, 0xf5,
        0xcb, 0xf4, 0xd7, 0x00, 0xfc, 0xd0, 0xf3, 0xab, 0x01, 0x10, 0xef, 0x7e, 0xf4, 0x10, 0xeb, 0xba,
        0xf6, 0xda, 0x00, 0xba, 0xf4, 0xc4, 0xf4, 0xdd, 0x5d, 0xd0, 0xdb, 0x1f, 0x00, 0x00, 0xc0, 0xff
    };

    private sealed class Timer
    {
        public int cycles, divider, target, counter;
        public bool enabled;
    }

    public readonly byte[] Ram = new byte[0x10000];
    public readonly Spc700 Cpu;
    public readonly Dsp Dsp;
    private bool romReadable;
    private int dspAdr;
    /// <summary>CPU cycles run so far.</summary>
    public long Cycles { get; private set; }
    /// <summary>DSP samples produced so far.</summary>
    public long Samples { get; private set; }
    private readonly byte[] inPorts = new byte[6]; // includes 2 bytes of ram
    public readonly byte[] OutPorts = new byte[4];
    private readonly Timer[] timer = { new(), new(), new() };

    /// <summary>Called after every DSP register write the CPU makes (address, value).</summary>
    public Action<int, int>? DspWritten;
    /// <summary>Called after every DSP sample.</summary>
    public Action? SampleDone;

    // ---- Port echo ----
    // An SPC file has no main CPU. Most drivers play on their own and only poll the ports for
    // commands, but a few stop and wait for the main CPU to answer: Clay Fighter's fight themes
    // write $66 to port 3 and spin until the main CPU writes $66 back. Standing in for the main
    // CPU there is safe only in that exact pattern, so the echo needs all of: the driver keeps
    // writing a value to an out port, keeps reading the same in port, and does nothing else
    // (no timer reads, no DSP writes) for a while. A driver idling in its main loop reads its
    // timers, and one that hands over acknowledgements doesn't wait for them, so neither is touched.

    /// <summary>Answer a driver that spins waiting for the main CPU to echo a port value.</summary>
    public bool EchoPorts = true;
    /// <summary>How many reads of the port, with nothing else going on, count as waiting.</summary>
    public const int EchoAfterReads = 2000;
    /// <summary>How many times the ports were echoed.</summary>
    public int Echoes { get; private set; }
    private int spinPort = -1, spinReads;
    private bool spinWrote;

    private void SpinBreak() { spinPort = -1; spinReads = 0; spinWrote = false; }

    private void SpinRead(int port)
    {
        if (port != spinPort) { spinPort = port; spinReads = 0; spinWrote = false; }
        if (++spinReads < EchoAfterReads || !spinWrote || inPorts[port] == OutPorts[port]) return;
        inPorts[port] = OutPorts[port];
        Echoes++;
        SpinBreak();
    }

    public Apu()
    {
        Cpu = new Spc700(this);
        Dsp = new Dsp(Ram);
        romReadable = true;
    }

    /// <summary>Run whole instructions until at least <paramref name="wantedCycles"/> cycles have passed.</summary>
    public void RunCycles(long wantedCycles)
    {
        long end = Cycles + wantedCycles;
        while (Cycles < end) Cpu.RunOpcode();
    }

    /// <summary>Restore the I/O state an SPC file captured: control, timers, DSP address, ports.</summary>
    public void RestoreIo(byte[] ram, byte[] dspRegs, byte[] iplRam)
    {
        Array.Copy(ram, Ram, 0x10000);
        int control = ram[0xf1];
        romReadable = (control & 0x80) != 0;
        // The file's "extra RAM" is what lies under the IPL ROM while the ROM is mapped in: only
        // then does it replace the RAM image at $FFC0. With the ROM unmapped, the RAM image there
        // is the real RAM, and drivers keep code or TCALL vectors in it (Clay Fighter and
        // WeaponLord stopped dead when it was overwritten with the extra RAM's zeros).
        if (romReadable && iplRam.Length == 64) Array.Copy(iplRam, 0, Ram, 0xffc0, 64);
        for (int i = 0; i < 3; i++)
        {
            timer[i].enabled = (control & (1 << i)) != 0;
            timer[i].target = ram[0xfa + i];
            timer[i].counter = ram[0xfd + i] & 0xf;
            timer[i].divider = 0;
            timer[i].cycles = 0;
        }
        dspAdr = ram[0xf2];
        for (int i = 0; i < 4; i++) inPorts[i] = ram[0xf4 + i];
        inPorts[4] = ram[0xf8];
        inPorts[5] = ram[0xf9];

        Dsp.Reset();
        for (int r = 0; r < 0x80; r++)
        {
            if (r == 0x4c || r == 0x7c) continue; // key-on is re-issued by the driver; ENDX is read-only
            Dsp.Write(r, dspRegs[r]);
        }
        Dsp.Write(0x5c, 0);
        Dsp.ram[0x7c] = dspRegs[0x7c];
        // Envelope levels can't be restored exactly from a snapshot; start voices from their ENVX value.
        for (int ch = 0; ch < 8; ch++)
        {
            Dsp.channel[ch].gain = dspRegs[(ch << 4) | 8] << 4;
            Dsp.channel[ch].adsrState = Dsp.channel[ch].gain > 0 ? 2 : 3;
            // A key-on written just before the snapshot that hasn't sounded yet (still in KON, ENDX
            // cleared, envelope at 0) would otherwise be lost: songs that are one sample started by
            // the driver (Tuff E Nuff's "Jaleco Fanfare") came out silent. Issue it again.
            if ((dspRegs[0x4c] & (1 << ch)) != 0 && (dspRegs[0x7c] & (1 << ch)) == 0 && dspRegs[(ch << 4) | 8] == 0)
                Dsp.channel[ch].keyOn = true;
        }
    }

    private void Cycle()
    {
        if ((Cycles & 0x1f) == 0)
        {
            Dsp.Cycle();
            Samples++;
            SampleDone?.Invoke();
        }
        for (int i = 0; i < 3; i++)
        {
            var t = timer[i];
            if (t.cycles == 0)
            {
                t.cycles = i == 2 ? 16 : 128;
                if (t.enabled)
                {
                    t.divider = (t.divider + 1) & 0xff;
                    if (t.divider == t.target)
                    {
                        t.divider = 0;
                        t.counter = (t.counter + 1) & 0xf;
                    }
                }
            }
            t.cycles--;
        }
        Cycles++;
    }

    private int ReadIo(int adr)
    {
        switch (adr)
        {
            case 0xf0: case 0xf1: case 0xfa: case 0xfb: case 0xfc: return 0;
            case 0xf2: return dspAdr;
            case 0xf3: return Dsp.Read(dspAdr & 0x7f);
            case 0xf4: case 0xf5: case 0xf6: case 0xf7:
                if (EchoPorts) SpinRead(adr - 0xf4);
                return inPorts[adr - 0xf4];
            case 0xf8: case 0xf9: return inPorts[adr - 0xf4];
            case 0xfd: case 0xfe: case 0xff:
                {
                    SpinBreak();
                    int ret = timer[adr - 0xfd].counter;
                    timer[adr - 0xfd].counter = 0;
                    return ret;
                }
        }
        if (romReadable && adr >= 0xffc0) return bootRom[adr - 0xffc0];
        return Ram[adr];
    }

    private void WriteIo(int adr, int val)
    {
        switch (adr)
        {
            case 0xf0: break; // test register
            case 0xf1:
                for (int i = 0; i < 3; i++)
                {
                    bool on = (val & (1 << i)) != 0;
                    if (!timer[i].enabled && on)
                    {
                        timer[i].divider = 0;
                        timer[i].counter = 0;
                    }
                    timer[i].enabled = on;
                }
                if ((val & 0x10) != 0) { inPorts[0] = 0; inPorts[1] = 0; }
                if ((val & 0x20) != 0) { inPorts[2] = 0; inPorts[3] = 0; }
                romReadable = (val & 0x80) != 0;
                break;
            case 0xf2: dspAdr = val; break;
            case 0xf3:
                if (dspAdr < 0x80)
                {
                    SpinBreak();
                    Dsp.Write(dspAdr, val);
                    DspWritten?.Invoke(dspAdr, val);
                }
                break;
            case 0xf4: case 0xf5: case 0xf6: case 0xf7:
                OutPorts[adr - 0xf4] = (byte)val;
                if (adr - 0xf4 == spinPort) spinWrote = true;
                break;
            case 0xf8: case 0xf9: inPorts[adr - 0xf4] = (byte)val; break;
            case 0xfa: case 0xfb: case 0xfc: timer[adr - 0xfa].target = val; break;
        }
        Ram[adr] = (byte)val;
    }

    public int Read(int adr) { Cycle(); return ReadIo(adr & 0xffff); }
    public void Write(int adr, int val) { Cycle(); WriteIo(adr & 0xffff, val & 0xff); }
    public void Idle() => Cycle();
}
