using KitSpc2Midi.Core.Emulation;
using KitSpc2Midi.Core.Spc;

namespace KitSpc2Midi.Tests;

public class EmulationTests
{
    /// <summary>Load a tiny program at $0200 and run it to its STOP.</summary>
    private static Apu Run(params byte[] program)
    {
        var apu = new Apu();
        var ram = new byte[0x10000];
        program.CopyTo(ram, 0x200);
        ram[0xf1] = 0x80;
        apu.RestoreIo(ram, new byte[0x80], new byte[64]);
        apu.Cpu.SetState(0x200, 0, 0, 0, 0, 0xef);
        for (int i = 0; i < 1000 && !apu.Cpu.stopped; i++) apu.Cpu.RunOpcode();
        return apu;
    }

    [Fact]
    public void ArithmeticAndFlags()
    {
        // MOV A,#$7F ; ADC A,#$01 (sets V and N) ; MOV $10,A ; STOP
        var apu = Run(0xe8, 0x7f, 0x88, 0x01, 0xc4, 0x10, 0xff);
        Assert.Equal(0x80, apu.Ram[0x10]);
        Assert.True(apu.Cpu.v);
        Assert.True(apu.Cpu.n);
        Assert.False(apu.Cpu.c);
    }

    [Fact]
    public void MultiplyAndDivide()
    {
        // MOV A,#12 ; MOV Y,#34 ; MUL YA ; MOVW $20,YA ; MOV X,#7 ; DIV YA,X ; MOV $22,A ; MOV $23,Y ; STOP
        var apu = Run(0xe8, 12, 0x8d, 34, 0xcf, 0xda, 0x20, 0xcd, 7, 0x9e, 0xc4, 0x22, 0xcb, 0x23, 0xff);
        Assert.Equal(408 & 0xff, apu.Ram[0x20]);
        Assert.Equal(408 >> 8, apu.Ram[0x21]);
        Assert.Equal(408 / 7, apu.Ram[0x22]);
        Assert.Equal(408 % 7, apu.Ram[0x23]);
    }

    [Fact]
    public void LoopAndBranch()
    {
        // MOV X,#5 ; MOV A,#0 ; loop: CLRC ; ADC A,#3 ; DEC X ; BNE loop ; MOV $30,A ; STOP
        var apu = Run(0xcd, 5, 0xe8, 0, 0x60, 0x88, 3, 0x1d, 0xd0, 0xfa, 0xc4, 0x30, 0xff);
        Assert.Equal(15, apu.Ram[0x30]);
    }

    [Fact]
    public void DspWritesGoThroughF2F3()
    {
        // MOV $F2,#$02 ; MOV $F3,#$34 ; STOP
        var apu = Run(0x8f, 0x02, 0xf2, 0x8f, 0x34, 0xf3, 0xff);
        Assert.Equal(0x34, apu.Dsp.channel[0].pitch & 0xff);
    }

    [Fact]
    public void BrrDecodesAndFindsLoop()
    {
        var ram = new byte[0x10000];
        // Two blocks: a square wave at shift 12, filter 0; the second block ends and loops back to the first.
        for (int b = 0; b < 2; b++)
        {
            int at = 0x1000 + b * 9;
            ram[at] = (byte)(0xc0 | (b == 1 ? 3 : 0));
            for (int i = 1; i < 9; i++) ram[at + i] = i <= 4 ? (byte)0x77 : (byte)0x99;
        }
        var s = SampleBank.Decode(ram, 0, 0x1000, 0x1000);
        Assert.Equal(32, s.Pcm.Length);
        Assert.Equal(0, s.LoopStart);
        Assert.True(s.Pcm[0] > 0 && s.Pcm[15] < 0);
    }

    [Fact]
    public void PitchDetectorFindsA440()
    {
        // A looped sine wave of exactly 440 Hz at 32 kHz needs a whole number of cycles in the loop:
        // 11 cycles in 800 samples is 440 Hz.
        var pcm = new short[800];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(8000 * Math.Sin(2 * Math.PI * 11 * i / 800.0));
        var s = new BrrSample { Index = 0, StartAddress = 0, LoopAddress = 0, Pcm = pcm, LoopStart = 0, Hash = "" };
        var (key, clarity) = PitchDetector.Detect(s);
        Assert.NotNull(key);
        Assert.InRange(key!.Value, 68.9, 69.1);
        Assert.True(clarity > 0.9);
    }
}
