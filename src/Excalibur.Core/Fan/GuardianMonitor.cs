namespace Excalibur.Core.Fan;

public enum GuardianAction { None, ResetToAuto }

public readonly record struct GuardianVerdict(GuardianAction Action, string? Reason, bool ServiceAlive);

public sealed record GuardianOptions
{
    /// <summary>
    /// The heartbeat must change at least this often for the service to count as alive. A live service can go
    /// quiet for 14 s when the firmware's WMI sensor call stalls (on battery under load, 2026-10-22), so 10 s was too short.
    /// </summary>
    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromSeconds(20);
    /// <summary>Shorter grace when the heartbeat's process no longer exists.</summary>
    public TimeSpan StaleAfterProcessGone { get; init; } = TimeSpan.FromSeconds(3);
    public int CpuHotC { get; init; } = 90;
    public int GpuHotC { get; init; } = 88;
    /// <summary>
    /// Consecutive hot evaluations before the guardian overrides a live service. The fan percent comes
    /// from the RPM, which trails a new target by a few seconds, so this spans about 8 s.
    /// </summary>
    public int HotEvaluations { get; init; } = 5;
    /// <summary>
    /// The same while the service is in its <see cref="StartGrace"/> (about 18 s): there it keeps the fans slow through short heat on
    /// purpose, and the guardian took the fans from a healthy service 5 times (2026-11-25..12-17), each time in the first minute.
    /// </summary>
    public int HotEvaluationsStarting { get; init; } = 10;
    /// <summary>
    /// When hot, a fan running below this percent while the service holds the fans counts as the service misbehaving.
    /// Not 90: when the hot rule ends the GPU fan follows the CPU at 90%, which its RPM reads as 89%, while the
    /// guardian's slower sensor still sees 90+ C (7 false resets on 2026-10-23).
    /// </summary>
    public int HotMinPercent { get; init; } = 80;
    /// <summary>The guardian cannot see the targets, so after overriding a live service it waits this long before doing it again.</summary>
    public TimeSpan HotCooldown { get; init; } = TimeSpan.FromSeconds(60);
    /// <summary>
    /// Two evaluations this far apart (normally 2 s; a stalled firmware read is cut at 5 s) mean the machine slept: the
    /// service gets a new window. On 2026-11-11 the guardian woke first and wrote 0xFF twice, at the EC's busiest moment.
    /// </summary>
    public TimeSpan SleepGap { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// The guardian's decision logic, separate from its host so it can be tested. The guardian
/// never writes anything but 0xFF (EC automatic), and normally reads nothing from the EC: it
/// sees the firmware's WMI sensors and the service's heartbeat. It acts when:
/// <list type="number">
///   <item>the fan service is not alive, i.e. its heartbeat sequence stopped changing: hand the
///   fans back once, without reading the targets first (the EC never undoes a target by itself,
///   docs/06 persist-test, and 0xFF is the safe direction). A failed hand-back is retried every
///   evaluation until <see cref="HandedBack"/> is called;</item>
///   <item>the service is alive and holds the fans, but a chip stays very hot while a fan runs
///   below <see cref="GuardianOptions.HotMinPercent"/>: the service is misbehaving.</item>
/// </list>
/// Time is a monotonic value from the host (Stopwatch, which also counts sleep), so clock changes do not matter.
/// </summary>
public sealed class GuardianMonitor(GuardianOptions? options = null)
{
    private readonly GuardianOptions _o = options ?? new GuardianOptions();
    private long? _lastSequence;
    private TimeSpan _lastChange;
    private bool _started;
    private int _hotCount;
    private bool _handedBack;
    private TimeSpan? _lastHandBack;
    private TimeSpan _lastEvaluation;

    /// <param name="heartbeat">The last heartbeat file contents, or null if missing.</param>
    /// <param name="sensors">A fresh WMI sensor reading, or null if it could not be read.</param>
    /// <param name="heartbeatProcessAlive">Whether the process id in the heartbeat still exists.</param>
    /// <param name="now">Monotonic time.</param>
    public GuardianVerdict Evaluate(HeartbeatRecord? heartbeat, FanSensors? sensors, bool heartbeatProcessAlive, TimeSpan now)
    {
        bool slept = _started && now - _lastEvaluation >= _o.SleepGap;
        _lastEvaluation = now;
        if (!_started || slept)
        {
            // Give an already running (or just resumed) service one full window before judging it.
            _started = true;
            _lastSequence = heartbeat?.Sequence;
            _lastChange = now;
            _hotCount = 0;
        }
        else if (heartbeat?.Sequence != _lastSequence)
        {
            _lastSequence = heartbeat?.Sequence;
            _lastChange = now;
        }

        var quiet = now - _lastChange;
        bool alive = heartbeat is not null
            && quiet < _o.StaleAfter
            && (heartbeatProcessAlive || quiet < _o.StaleAfterProcessGone);

        if (!alive)
        {
            _hotCount = 0;
            return _handedBack
                ? new GuardianVerdict(GuardianAction.None, null, false)
                : new GuardianVerdict(GuardianAction.ResetToAuto, $"the fan service is not alive (quiet {quiet.TotalSeconds:F0} s)", false);
        }
        _handedBack = false;

        if (sensors is null || heartbeat is not { HoldsFans: true })
        {
            _hotCount = 0;
            return new GuardianVerdict(GuardianAction.None, null, true);
        }

        bool hot = sensors.CpuTempC >= _o.CpuHotC || sensors.GpuTempC >= _o.GpuHotC;
        _hotCount = hot ? _hotCount + 1 : 0;
        bool slow = Slow(sensors.CpuAppliedPercent, heartbeat.Value.CpuTarget) || Slow(sensors.GpuAppliedPercent, heartbeat.Value.GpuTarget);
        bool cooledDown = _lastHandBack is not { } last || now - last >= _o.HotCooldown;
        if (_hotCount >= (heartbeat.Value.Starting ? _o.HotEvaluationsStarting : _o.HotEvaluations) && slow && cooledDown)
        {
            _hotCount = 0;
            return new GuardianVerdict(GuardianAction.ResetToAuto,
                $"CPU {sensors.CpuTempC}C / GPU {sensors.GpuTempC}C while the service runs the fans at {sensors.CpuAppliedPercent}% / {sensors.GpuAppliedPercent}%", true);
        }
        return new GuardianVerdict(GuardianAction.None, null, true);
    }

    // A fan below the minimum whose target is already at or above it is still spinning up, not held low: at a cold
    // start (2026-10-27 12:26) the fans read 80% / 79% eight seconds after the service asked 100%, and the reset that
    // followed came with an ACPI 15. A target the heartbeat does not carry counts as low, as before.
    private bool Slow(int applied, FanTarget? target) =>
        applied < _o.HotMinPercent && !(target is { IsAuto: false } t && t.Percent >= _o.HotMinPercent);

    /// <summary>The host calls this after a hand-back succeeded.</summary>
    public void HandedBack(TimeSpan now)
    {
        _handedBack = true;
        _lastHandBack = now;
    }
}
