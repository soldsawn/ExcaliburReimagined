namespace Excalibur.Core.Fan;

/// <summary>
/// A named pair of curves (CPU fan follows the CPU, GPU fan the GPU). <see cref="EcAuto"/>
/// is special: it never writes, leaving both fans on the stock EC curve.
/// Built-in curves come from the stock measurement in docs/07 (A.2). <see cref="IsManual"/>
/// profiles are taken literally: no cross-chip support (the safety floors still apply).
/// </summary>
public sealed record FanProfile(string Name, FanCurve CpuCurve, FanCurve GpuCurve, bool IsEcAuto = false, bool IsManual = false)
{
    public FanCurve CurveOf(FanId fan) => fan == FanId.Cpu ? CpuCurve : GpuCurve;

    public static FanProfile EcAuto { get; } = new("EcAuto", FanCurve.Flat(0), FanCurve.Flat(0), IsEcAuto: true);

    // Quiet and Balanced flat over 50-62 C, where the CPU's own sensor sits idle (2026-10-23): the old curves
    // climbed 3-4 points per degree there, and the fans followed every degree. Replayed on that day's recording
    // (with the rise delay) the CPU target changed 111 instead of 236 (Quiet) / 292 (Balanced) times an hour.
    // 62-70 C softened (2026-11-01, user decision): the CPU idles at 60-66 C (median 64 C over 8 days), where the old curves
    // were steepest; replayed on 92 h of history the idle CPU fan fell 48.5 -> 46.2% (Quiet, 47 instead of
    // 50 speed changes an hour) and 57.5 -> 55.1% (Balanced, as many).
    // The cliff to 80% at 70 C moved to 75 C (2026-12-22, user decision, with the floors): in Quiet the CPU sits at 62-69 C 63% of the
    // time, at its foot. Replayed on 290 h of history with the RiseDelay and HysteresisC of that day, light use: CPU fan 52 -> 46%
    // (Quiet) and 57 -> 54% (Balanced), half the time at 80%+, ~1 C warmer; at 80 C and above the fans run as before.
    // A curve must not sit under the floors (80% from 75 C, 90% from 80 C), and from 75 C not under the stock EC (~95%).
    public static FanProfile Quiet { get; } = Same("Quiet", FanCurve.Of((50, 28), (66, 36), (70, 50), (75, 95), (80, 100)));

    public static FanProfile Balanced { get; } = Same("Balanced", FanCurve.Of((50, 40), (66, 48), (70, 60), (75, 95), (80, 100)));

    public static FanProfile Performance { get; } = Same("Performance", FanCurve.Of((50, 45), (55, 60), (60, 80), (65, 100)));

    public static IReadOnlyList<FanProfile> BuiltIn { get; } = [EcAuto, Quiet, Balanced, Performance];

    /// <summary>Fixed percents, used for the time-limited manual mode.</summary>
    public static FanProfile Manual(int cpuPercent, int gpuPercent)
        => new("Manual", FanCurve.Flat(cpuPercent), FanCurve.Flat(gpuPercent), IsManual: true);

    public static FanProfile? FindBuiltIn(string name)
        => BuiltIn.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    private static FanProfile Same(string name, FanCurve curve) => new(name, curve, curve);
}
