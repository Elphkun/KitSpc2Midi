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
    private static (double Lag, double Dip) Yin(double[] x)
    {
        int w = Math.Min(Window, x.Length / 2);
        int maxLag = Math.Min(MaxLag, x.Length - w - 1);
        if (maxLag <= MinLag) return (0, 1);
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
        for (int tau = MinLag; tau <= maxLag; tau++)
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
            best = MinLag;
            for (int tau = MinLag; tau <= maxLag; tau++) if (cmnd[tau] < cmnd[best]) best = tau;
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
