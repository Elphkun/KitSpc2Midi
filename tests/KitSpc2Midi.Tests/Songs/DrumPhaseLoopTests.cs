using KitSpc2Midi.Core.Conversion;

namespace KitSpc2Midi.Tests.Songs;

/// <summary>
/// A drum track that loops at a length of its own lines up with the tune only after many passes.
/// When the tag says the song is much shorter, the tune's own loop is used.
/// </summary>
public class DrumPhaseLoopTests
{
    [Fact]
    public void GetAWeaponLoopsWithItsTuneNotItsHiHat()
    {
        // Mega Man X, "Get a Weapon": the hi-hat pattern runs a little longer than the 4-bar tune,
        // so everything together only repeats after 117 s. Tagged 17 s: intro plus two 6.9 s passes.
        if (Track.Analyze("mmx.rsn", "mmx-22") is not { } a) return;
        Assert.Equal(LoopKind.Loops, a.Loop.Kind);
        Assert.InRange(a.Loop.StartSeconds, 3.6, 4.2);
        Assert.InRange(a.Loop.LengthSeconds, 6.7, 7.1);
    }

    [Fact]
    public void LavosStirsKeepsItsWholeRepeat()
    {
        // Chrono Trigger, "Lavos Stirs": the pitched voices themselves loop at different lengths
        // (1.8 s, 2 s and 6 s), so the sound only repeats after 66 s. No shorter loop is made up.
        if (Track.Analyze("ct.rsn", "ct-s15a") is not { } a) return;
        Assert.Equal(LoopKind.Loops, a.Loop.Kind);
        Assert.InRange(a.Loop.LengthSeconds, 65.5, 66.5);
    }
}
