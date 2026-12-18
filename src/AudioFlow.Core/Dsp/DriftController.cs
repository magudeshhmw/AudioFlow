namespace AudioFlow.Core.Dsp;

/// <summary>
/// PI controller that keeps an output's buffered delay at its target by nudging the resampling ratio.
/// Error is measured in seconds (actual delay - target delay). Output ratio &gt; 1 consumes source faster.
/// The integral term converges to the true source/destination clock mismatch, reported as <see cref="DriftPpm"/>.
/// Loop: d(err)/dt = -(ratio - 1 - drift)  →  with PI: ωn = √Ki, ζ = Kp / (2√Ki).  Kp=0.2, Ki=0.02 → ζ≈0.71, settle ≈ 40 s.
/// </summary>
public sealed class DriftController
{
    public double Kp { get; init; } = 0.2;
    public double Ki { get; init; } = 0.02;
    public double MaxCorrection { get; init; } = 0.005;   // ±0.5 % (≈ 8.6 cents, inaudible on gentle changes)
    public double MaxIntegralCorrection { get; init; } = 0.002; // anti-windup: ±2000 ppm of clock drift
    public double SmoothingSeconds { get; init; } = 1.0;  // EMA time constant, filters packet sawtooth jitter

    private double _filtered;
    private double _integral;
    private bool _primed;

    public double FilteredErrorSeconds => _filtered;
    public double DriftPpm => _integral * Ki * 1e6;
    public double Ratio { get; private set; } = 1.0;

    public void Reset(bool keepIntegral = true)
    {
        _filtered = 0;
        _primed = false;
        if (!keepIntegral) _integral = 0;
        Ratio = 1.0 + _integral * Ki;
    }

    /// <summary>Feeds one measurement; <paramref name="dt"/> is the time since the previous update in seconds.</summary>
    public double Update(double errorSeconds, double dt)
    {
        if (dt <= 0) return Ratio;
        if (!_primed) { _filtered = errorSeconds; _primed = true; }
        else
        {
            double a = Math.Min(1.0, dt / SmoothingSeconds);
            _filtered += a * (errorSeconds - _filtered);
        }
        _integral += _filtered * dt;
        double iMax = MaxIntegralCorrection / Ki;
        _integral = Math.Clamp(_integral, -iMax, iMax);
        double corr = Kp * _filtered + Ki * _integral;
        Ratio = 1.0 + Math.Clamp(corr, -MaxCorrection, MaxCorrection);
        return Ratio;
    }
}
