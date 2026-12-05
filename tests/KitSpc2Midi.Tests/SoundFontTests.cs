using System.Text;
using KitSpc2Midi.Core.SoundFont;

namespace KitSpc2Midi.Tests;

public class SoundFontTests
{
    [Fact]
    public void WritesAWellFormedSoundFont()
    {
        var pcm = new short[64];
        for (int i = 0; i < pcm.Length; i++) pcm[i] = (short)(i % 16 < 8 ? 4000 : -4000);
        var samples = new[] { new Sf2Sample("square", pcm, 32000, 0, 81.7), new Sf2Sample("click", new short[100], 32000, -1, 60) };
        string path = Path.Combine(Path.GetTempPath(), $"kit-{Guid.NewGuid():N}.sf2");
        try
        {
            Sf2Writer.Write(path, "test", samples, new[] { new Sf2Preset("square", 0, 0, 0) }, new[] { new Sf2Drum(38, 1, -2) });
            var d = File.ReadAllBytes(path);
            Assert.Equal("RIFF", Encoding.ASCII.GetString(d, 0, 4));
            Assert.Equal(d.Length - 8, BitConverter.ToInt32(d, 4));
            Assert.Equal("sfbk", Encoding.ASCII.GetString(d, 8, 4));
            string all = Encoding.ASCII.GetString(d);
            foreach (var id in new[] { "INFO", "ifil", "sdta", "smpl", "pdta", "phdr", "pbag", "pmod", "pgen", "inst", "ibag", "imod", "igen", "shdr" })
                Assert.Contains(id, all);
            // phdr holds the melodic preset, the drum kit (bank 128) and the terminator, 38 bytes each.
            int phdr = all.IndexOf("phdr", StringComparison.Ordinal);
            Assert.Equal(3 * 38, BitConverter.ToInt32(d, phdr + 4));
            Assert.Equal(128, BitConverter.ToUInt16(d, phdr + 8 + 38 + 22));
        }
        finally { File.Delete(path); }
    }
}
