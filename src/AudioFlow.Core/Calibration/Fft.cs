namespace AudioFlow.Core.Calibration;

/// <summary>In-place radix-2 complex FFT (length must be a power of two).</summary>
internal static class Fft
{
    public static void Transform(double[] re, double[] im, bool inverse)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = 2 * Math.PI / len * (inverse ? 1 : -1);
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi;
                    re[a] += xr; im[a] += xi;
                    double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
                }
            }
        }
        if (inverse) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
    }

    public static int NextPow2(int n) { int p = 1; while (p < n) p <<= 1; return p; }

    /// <summary>r[l] = Σ x[l+i]·h[i] for l in [0, x.Length − h.Length].</summary>
    public static double[] CrossCorrelate(float[] x, float[] h)
    {
        int n = NextPow2(x.Length + h.Length);
        var xr = new double[n]; var xi = new double[n];
        var hr = new double[n]; var hi = new double[n];
        for (int i = 0; i < x.Length; i++) xr[i] = x[i];
        for (int i = 0; i < h.Length; i++) hr[i] = h[i];
        Transform(xr, xi, false);
        Transform(hr, hi, false);
        for (int i = 0; i < n; i++)
        {
            // X · conj(H)
            double r = xr[i] * hr[i] + xi[i] * hi[i];
            double im = xi[i] * hr[i] - xr[i] * hi[i];
            xr[i] = r; xi[i] = im;
        }
        Transform(xr, xi, true);
        int valid = Math.Max(0, x.Length - h.Length + 1);
        var result = new double[valid];
        Array.Copy(xr, result, valid);
        return result;
    }
}
