namespace Tahimik;

/// <param name="X">-1 is Lo (warm), 1 is Hi (thin and clear).</param>
/// <param name="Y">-1 is soft, 1 is bright. The top half also adds echo.</param>
/// <param name="Gain">Fader gain in dB, from -60 to 12.</param>
public record Voice(double X, double Y, double Gain)
{
    public const double Least = -60, Most = 12;
}

/// <summary>The color panel and fader. Changes glide so that moving them never clicks.</summary>
sealed class Tone
{
    readonly Shelf low = new(false, 220), high = new(true, 3500), air = new(true, 6000);
    readonly float[] echo = new float[Denoisers.Rate * 180 / 1000];
    double x, y, gain = 1, wet; int at;

    /// <summary>Changes the samples in place.</summary>
    public void Process(float[] audio, Voice voice)
    {
        for (int start = 0; start < audio.Length; start += 480)
        {
            var part = audio.AsSpan(start, Math.Min(480, audio.Length - start));
            x += (voice.X - x) * .2; y += (voice.Y - y) * .2;
            low.Set(-9 * x); high.Set(7 * x); air.Set(8 * y);
            double target = voice.Gain <= Voice.Least ? 0 : Math.Pow(10, voice.Gain / 20), wetTarget = Math.Max(0, voice.Y - .5) * .7;
            double g = gain, w = wet, dg = (target - g) * .3 / part.Length, dw = (wetTarget - w) * .3 / part.Length;
            for (int i = 0; i < part.Length; i++)
            {
                double v = air.Next(high.Next(low.Next(part[i]))), late = echo[at];
                echo[at] = (float)(v + late * .35); if (++at == echo.Length) at = 0;
                g += dg; w += dw;
                part[i] = (float)((v + late * w) * g);
            }
            gain = g; wet = w;
        }
        Leveler.Limit(audio);
    }

    /// <summary>Shelf filter from the RBJ audio EQ cookbook.</summary>
    sealed class Shelf(bool top, double frequency)
    {
        double b0 = 1, b1, b2, a1, a2, s1, s2, set;
        public void Set(double db)
        {
            if (Math.Abs(db) < .01) db = 0;
            if (Math.Abs(db - set) < .005) return;
            set = db;
            double a = Math.Pow(10, db / 40), w = 2 * Math.PI * frequency / Denoisers.Rate, c = Math.Cos(w) * (top ? -1 : 1), q = Math.Sqrt(2 * a) * Math.Sin(w), n = a + 1 + (a - 1) * c + q, sign = top ? -1 : 1;
            b0 = a * (a + 1 - (a - 1) * c + q) / n; b1 = sign * 2 * a * (a - 1 - (a + 1) * c) / n; b2 = a * (a + 1 - (a - 1) * c - q) / n;
            a1 = sign * -2 * (a - 1 + (a + 1) * c) / n; a2 = (a + 1 + (a - 1) * c - q) / n;
        }
        public double Next(double v) { double y = b0 * v + s1 + 1e-20; s1 = b1 * v - a1 * y + s2; s2 = b2 * v - a2 * y; return y; }
    }
}
