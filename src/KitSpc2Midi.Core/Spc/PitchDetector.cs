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

    /// <summary>The best period in samples (with parabolic refinement) and its normalised difference (0 = perfect).</summary>
    private static (double Lag, double Dip) Yin(double[] x) =>
        Yin(x, Math.Min(Window, x.Length / 2), MinLag, Math.Min(MaxLag, x.Length - Math.Min(Window, x.Length / 2) - 1));

    private static (double Lag, double Dip) Yin(double[] x, int w, int minLag, int maxLag)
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
            if (cmnd[tau] < Threshold)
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
