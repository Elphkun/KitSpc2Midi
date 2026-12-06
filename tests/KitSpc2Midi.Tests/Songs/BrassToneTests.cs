namespace KitSpc2Midi.Tests.Songs;

/// <summary>
/// A sample's tone is measured at the period that fits it best (its loop, or near its tuned key),
/// so a bright brass sample no longer reads as a pure, string-like tone.
/// </summary>
public class BrassToneTests
{
    [Fact]
    public void ChronoTriggerFanfareTrumpetIsBrass()
    {
        // Chrono Trigger, "Courage and Pride": the fanfare sample was guessed as strings.
        if (Track.Analyze("ct.rsn", "ct-113") is not { } a) return;
        Assert.InRange(a.Song.Instruments[0x22].Program, 56, 63);
    }

    [Fact]
    public void ChronoTriggerThemeStaysTrumpet()
    {
        if (Track.Analyze("ct.rsn", "ct-102a") is not { } a) return;
        Assert.Contains(a.Song.Instruments.Values, i => i.Program is >= 56 and <= 63);
    }
}
