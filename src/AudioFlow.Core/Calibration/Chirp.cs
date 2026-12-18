namespace AudioFlow.Core.Calibration;

/// <summary>The measurement sound: a short exponential sweep. Its autocorrelation is one sharp peak, so its arrival time can be found to well under a millisecond even with background noise.</summary>
public static class Chirp
{
    public const double Seconds = 0.12;
    public const double StartHz = 600, EndHz = 7000;

    public static float[] Generate(int sampleRate)
    {
        int n = (int)Math.Round(Seconds * sampleRate);
        var x = new float[n];
        double k = Math.Log(EndHz / StartHz);
        int fade = Math.Max(1, (int)(0.005 * sampleRate));
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / sampleRate;
            double phase = 2 * Math.PI * StartHz * Seconds / k * (Math.Exp(t / Seconds * k) - 1);
            double w = 1;
            if (i < fade) w = 0.5 - 0.5 * Math.Cos(Math.PI * i / fade);
            else if (i >= n - fade) w = 0.5 - 0.5 * Math.Cos(Math.PI * (n - 1 - i) / fade);
            x[i] = (float)(Math.Sin(phase) * w);
        }
        return x;
    }
}
