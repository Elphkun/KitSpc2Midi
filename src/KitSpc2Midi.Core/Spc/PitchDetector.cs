namespace KitSpc2Midi.Core.Spc;

/// <summary>
/// Finds the pitch a sample sounds at when played at its own rate, with the YIN method
/// (de Cheveigné and Kawahara, 2002). A looped sample is analysed over its loop, which is
/// the part that sounds for the length of a held note.
/// </summary>
public static class PitchDetector
{
    private const int Rate = 32000;
    private const int Window = 2048;
    private const int MinLag = 8;     // 4 kHz
    private const int MaxLag = 2048;  // 15.6 Hz
    private const double Threshold = 0.12;

    public static (double? Key, double Clarity) Detect(BrrSample s)
    {
        var x = AnalysisSignal(s);
        if (x == null) return (null, 0);
        var (lag, dip) = Yin(x);
        if (lag <= 0) return (null, 0);
        // A loop repeats exactly after its own length, so YIN finds a perfect period there even
        // when the loop holds several cycles of a tone that drifts a little from one to the next
        // (Fatal Fury Special's brass rip: 54 cycles of F#6 in a 1,168-sample loop, read as A0;
        // its synth basses: 2 to 4 cycles, read two octaves down). A clear shorter period that
        // fits the loop a whole number of times, give or take, is the tone's.
        int loopLen = s.Loops ? s.Pcm.Length - s.LoopStart : 0;
        if (loopLen >= LongLoop && Math.Abs(lag - loopLen) <= 2)
        {
            if (ShorterPeriod(x, (int)Math.Round(lag) - 2) is (double inner, double innerDip)
                && loopLen / inner >= MinCycles - 0.1 && Math.Abs(loopLen / inner - Math.Round(loopLen / inner)) <= CycleSlack)
                (lag, dip) = (inner, innerDip);
            // No tone inside it, and it crosses zero again and again: a loop of noise (a rumble,
            // a cymbal's wash; Super Street Fighter II's "Blanka" drums). That it repeats is no
            // pitch: it's as clear as the clearest period inside it. (Shifts within a tenth of the
            // loop still line it up with itself, nearly; Ryuuko no Ken 2's hiss dips at 1193 of 1200.)
            else if (Crossings(s.Pcm, s.LoopStart) >= NoiseCrossings)
                dip = Math.Max(dip, Yin(x, Math.Min(Window, x.Length / 2), MinLag, (int)Math.Round(lag * 0.9), 0).Dip);
        }
        double hz = Rate / lag;
        double key = 69 + 12 * Math.Log2(hz / 440.0);
        return (key, Math.Clamp(1 - dip, 0, 1));
    }

    /// <summary>
    /// The pitch over the stretch of the sample the song's notes actually play, from
    /// <paramref name="from"/> to <paramref name="to"/> (in samples, read as the DSP reads them:
    /// past the end it goes round the loop). Short windows along the stretch, each looking for a
    /// period near the one <paramref name="nearKey"/> gives (half to twice it, so no octave
    /// jumps); the result is their median. Null when the stretch is too short or unclear, or
    /// when its pitch doesn't glide steadily one way: a noisy attack (Chrono Trigger's flute in
    /// ct-304) wobbles around the loop's pitch rather than drifting from another one.
    /// </summary>
    public static double? DetectStretch(BrrSample s, int from, int to, double nearKey)
    {
        var pcm = s.Pcm;
        if (pcm.Length == 0) return null;
        double period = Rate / (440 * Math.Pow(2, (nearKey - 69) / 12));
        int maxLag = (int)Math.Ceiling(period * 1.5);
        int minLag = Math.Max(MinLag, (int)Math.Floor(period / 1.5));
        int w = Math.Max(256, (int)(period * 3));
        if (maxLag > MaxLag || to - from < w + maxLag) return null;
        int loopLen = s.Loops ? pcm.Length - s.LoopStart : 0;
        double At(int p) => p < pcm.Length ? pcm[p] : loopLen > 0 ? pcm[s.LoopStart + (p - s.LoopStart) % loopLen] : 0;

        var keys = new List<double>();
        int hop = Math.Max(64, w / 4);
        for (int start = from; start + w + maxLag <= to; start += hop)
        {
            var x = new double[w + maxLag + 2];
            for (int i = 0; i < x.Length; i++) x[i] = At(start + i);
            var (lag, dip) = Yin(x, w, minLag, maxLag);
            if (lag <= 0 || dip > 0.3) continue;
            keys.Add(69 + 12 * Math.Log2(Rate / lag / 440.0));
        }
        if (keys.Count < 3) return null;
        if (Math.Abs(RankCorrelation(keys)) < 0.6) return null;
        var sorted = keys.OrderBy(k => k).ToList();
        return sorted[sorted.Count / 2];
    }

    /// <summary>Spearman's rank correlation between the order of the values and the values: ±1 for a steady glide.</summary>
    private static double RankCorrelation(List<double> values)
    {
        int n = values.Count;
        var rank = new double[n];
        var order = Enumerable.Range(0, n).OrderBy(i => values[i]).ToArray();
        for (int i = 0; i < n;)
        {
            int j = i;
            while (j + 1 < n && values[order[j + 1]] == values[order[i]]) j++;
            for (int k = i; k <= j; k++) rank[order[k]] = (i + j) / 2.0;
            i = j + 1;
        }
        double mean = (n - 1) / 2.0, sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < n; i++)
        {
            sxy += (i - mean) * (rank[i] - mean);
            sxx += (i - mean) * (i - mean);
            syy += (rank[i] - mean) * (rank[i] - mean);
        }
        return sxx == 0 || syy == 0 ? 0 : sxy / Math.Sqrt(sxx * syy);
    }

    /// <summary>
    /// The key of the sample's strongest partial, folded to within a tritone of
    /// <paramref name="nearKey"/>. For a sound whose overtones aren't harmonic (a struck bell or
    /// mallet: Final Fantasy VI's piano-like hit in "Dancing Mad", partials at 230, 297 and 441 Hz)
    /// YIN can settle on a period that matches none of them; the loudest partial is what the ear
    /// takes as the note. Null for silence or a sample too short to measure.
    /// </summary>
    public static double? StrongestPartialKey(BrrSample s, double nearKey)
    {
        var pcm = s.Pcm;
        int n = 8192;
        int start;
        double[] x;
        if (s.Loops && pcm.Length - s.LoopStart >= 16)
        {
            start = s.LoopStart;
            int loopLen = pcm.Length - s.LoopStart;
            x = new double[n];
            for (int i = 0; i < n; i++) x[i] = pcm[s.LoopStart + i % loopLen];
        }
        else
        {
            start = Math.Min(pcm.Length / 10, 512);
            while (n > 1024 && pcm.Length - start < n) n /= 2;
            if (pcm.Length - start < n) return null;
            x = new double[n];
            for (int i = 0; i < n; i++) x[i] = pcm[start + i];
        }
        for (int i = 0; i < n; i++) x[i] *= 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1));
        var mag = Magnitudes(x);
        int lo = Math.Max(2, (int)(30.0 * n / Rate)), hi = Math.Min(mag.Length - 2, (int)(4000.0 * n / Rate));
        int best = -1;
        for (int i = lo; i <= hi; i++)
            if (mag[i] > mag[i - 1] && mag[i] >= mag[i + 1] && (best < 0 || mag[i] > mag[best])) best = i;
        if (best < 0 || mag[best] <= 0) return null;
        double a = mag[best - 1], b = mag[best], c = mag[best + 1];
        double den = a - 2 * b + c;
        double bin = best + (Math.Abs(den) > 1e-12 ? 0.5 * (a - c) / den : 0);
        double key = 69 + 12 * Math.Log2(bin * Rate / n / 440.0);
        while (key > nearKey + 6) key -= 12;
        while (key < nearKey - 6) key += 12;
        return key;
    }

    /// <summary>Magnitude spectrum (radix-2 FFT; the length must be a power of two).</summary>
    private static double[] Magnitudes(double[] x)
    {
        int n = x.Length;
        var re = (double[])x.Clone();
        var im = new double[n];
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            for (int i = 0; i < n; i += len)
                for (int k = 0; k < len / 2; k++)
                {
                    double wr = Math.Cos(ang * k), wi = Math.Sin(ang * k);
                    double ur = re[i + k], ui = im[i + k];
                    double vr = re[i + k + len / 2] * wr - im[i + k + len / 2] * wi;
                    double vi = re[i + k + len / 2] * wi + im[i + k + len / 2] * wr;
                    re[i + k] = ur + vr; im[i + k] = ui + vi;
                    re[i + k + len / 2] = ur - vr; im[i + k + len / 2] = ui - vi;
                }
        }
        var mag = new double[n / 2];
        for (int i = 0; i < n / 2; i++) mag[i] = Math.Sqrt(re[i] * re[i] + im[i] * im[i]);
        return mag;
    }

    /// <summary>The steady part of the sample, long enough for the longest lag.</summary>
    private static double[]? AnalysisSignal(BrrSample s)
    {
        int need = Window + MaxLag + 2;
        var pcm = s.Pcm;
        var x = new double[need];
        if (s.Loops && pcm.Length - s.LoopStart >= 16)
        {
            // Play into the loop the way the DSP would: the intro, then the loop over and over.
            // Start the window after the intro so an attack doesn't blur the pitch.
            int loopLen = pcm.Length - s.LoopStart;
            int skip = Math.Max(0, s.LoopStart);
            for (int i = 0; i < need; i++)
            {
                int p = skip + i;
                if (p >= pcm.Length) p = s.LoopStart + (p - s.LoopStart) % loopLen;
                x[i] = pcm[p];
            }
        }
        else
        {
            // One-shot: use what follows the attack, if there's enough of it.
            int start = Math.Min(pcm.Length / 10, 512);
            if (pcm.Length - start < Window + 64) return null;
            int len = Math.Min(need, pcm.Length - start);
            for (int i = 0; i < len; i++) x[i] = pcm[start + i];
            if (len < need) Array.Resize(ref x, len);
        }
        double energy = 0;
        foreach (var v in x) energy += v * v;
        return energy / x.Length < 4 ? null : x; // silence
    }

    /// <summary>A loop this long (samples) may hold many cycles rather than one.</summary>
    private const int LongLoop = 256;
    /// <summary>Zero crossings in a loop with no tone inside it that make it noise rather than one long cycle.</summary>
    private const int NoiseCrossings = 32;

    private static int Crossings(short[] pcm, int from)
    {
        int n = 0;
        for (int i = from + 1; i < pcm.Length; i++) if ((pcm[i - 1] < 0) != (pcm[i] < 0)) n++;
        return n;
    }

    /// <summary>Cycles of the shorter period the loop must hold.</summary>
    private const int MinCycles = 2;
    /// <summary>How far from a whole number of cycles the loop may be.</summary>
    private const double CycleSlack = 0.15;
    /// <summary>How clear a period inside a loop must be to stand for the loop's tone.</summary>
    private const double InnerThreshold = 0.4;

    /// <summary>
    /// The first period under <paramref name="below"/> whose dip is under <see cref="InnerThreshold"/>,
    /// or null; or a whole multiple of it that lines up clearly better. A rough tone can half
    /// repeat at half its period, and the full one is the pitch (Ryuuko no Ken 2's "The Farm":
    /// a loop of three cycles dips 0.25 at a sixth and 0.15 at a third).
    /// </summary>
    private static (double Lag, double Dip)? ShorterPeriod(double[] x, int below)
    {
        int w = Math.Min(Window, x.Length / 2);
        int max = Math.Min(below, x.Length - w - 1);
        var (lag, dip) = Yin(x, w, MinLag, max, InnerThreshold);
        if (lag <= 0 || dip >= InnerThreshold) return null;
        // Shifts near the loop's length line it up with itself again, nearly: not a period inside it.
        var (deep, deepDip) = Yin(x, w, MinLag, Math.Min(max, (int)(below * 0.9)), 0);
        double ratio = deep / lag;
        if (deep > 0 && deepDip <= dip - MultipleGain && ratio >= 1.5 && Math.Abs(ratio - Math.Round(ratio)) <= CycleSlack)
            return (deep, deepDip);
        return (lag, dip);
    }

    /// <summary>How much deeper a multiple of the first period inside a loop must dip to be the period.</summary>
    private const double MultipleGain = 0.08;

    /// <summary>The best period in samples (with parabolic refinement) and its normalised difference (0 = perfect).</summary>
    private static (double Lag, double Dip) Yin(double[] x) =>
        Yin(x, Math.Min(Window, x.Length / 2), MinLag, Math.Min(MaxLag, x.Length - Math.Min(Window, x.Length / 2) - 1));

    private static (double Lag, double Dip) Yin(double[] x, int w, int minLag, int maxLag, double threshold = Threshold)
    {
        if (maxLag <= minLag) return (0, 1);
        var d = new double[maxLag + 2];
        for (int tau = 1; tau <= maxLag + 1; tau++)
        {
            double sum = 0;
            for (int j = 0; j < w; j++)
            {
                double diff = x[j] - x[j + tau];
                sum += diff * diff;
            }
            d[tau] = sum;
        }
        // Cumulative mean normalised difference.
        var cmnd = new double[maxLag + 2];
        cmnd[0] = 1;
        double running = 0;
        for (int tau = 1; tau <= maxLag + 1; tau++)
        {
            running += d[tau];
            cmnd[tau] = running == 0 ? 1 : d[tau] * tau / running;
        }

        int best = -1;
        for (int tau = minLag; tau <= maxLag; tau++)
        {
            if (cmnd[tau] < threshold)
            {
                while (tau + 1 <= maxLag && cmnd[tau + 1] < cmnd[tau]) tau++;
                best = tau;
                break;
            }
        }
        if (best < 0)
        {
            // No clear dip: take the deepest one, and let the clarity say how much to trust it.
            best = minLag;
            for (int tau = minLag; tau <= maxLag; tau++) if (cmnd[tau] < cmnd[best]) best = tau;
        }

        double lag = best;
        if (best > 1 && best < maxLag)
        {
            double a = cmnd[best - 1], b = cmnd[best], c = cmnd[best + 1];
            double den = a - 2 * b + c;
            if (Math.Abs(den) > 1e-12) lag = best + 0.5 * (a - c) / den;
        }
        return (lag, cmnd[best]);
    }
}
