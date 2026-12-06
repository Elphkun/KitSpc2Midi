using System.Xml;
using System.Xml.Linq;
using KitSpc2Midi.Core.Notation;

namespace KitSpc2Midi.Tests.Songs;

/// <summary>
/// A note still sounding at the end-repeat bar line is tied over it into the start of the loop,
/// or left to ring when the loop doesn't start with that key.
/// </summary>
public class RepeatTieTests
{
    [Fact]
    public void CatastropheTiesIntoTheRepeat()
    {
        // Final Fantasy VI, "Catastrophe": the strings hold over the loop's end.
        if (Track.Analyze("ff6.rsn", "ff6-302") is not { } a) return;
        var q = a.Sheet;
        Assert.NotNull(q.RepeatStartUnit);
        int start = q.RepeatStartUnit!.Value, end = q.RepeatEndUnit!.Value;
        var held = q.Parts.SelectMany(p => p.Notes.Where(n => n.TieOut.Count + n.LetRing.Count > 0).Select(n => (p, n))).ToList();
        Assert.NotEmpty(held);
        foreach (var (p, n) in held)
        {
            Assert.Equal(end, n.End);
            foreach (int k in n.TieOut)
                Assert.Contains(p.Notes, m => m.Keys.Contains(k) && m.Start <= start && m.End > start);
        }

        // The score's last bar starts a tie (or a let-ring) for each key held over the repeat.
        var sb = new StringWriter();
        using (var w = XmlWriter.Create(sb)) MusicXmlWriter.Write(q, w);
        var doc = XDocument.Parse(sb.ToString());
        int intoRepeat = doc.Descendants("part").Sum(p => p.Elements("measure").Last().Descendants("tie").Count(t => (string?)t.Attribute("type") == "start")
            + p.Elements("measure").Last().Descendants("tied").Count(t => (string?)t.Attribute("type") == "let-ring"));
        Assert.True(intoRepeat >= held.Sum(h => h.n.TieOut.Count + h.n.LetRing.Count));
    }
}
