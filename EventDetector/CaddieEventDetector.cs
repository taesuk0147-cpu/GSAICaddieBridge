using GSAICaddieBridge.Models;
using GSAICaddieBridge.RoundState;

namespace GSAICaddieBridge.Detection;

/// <summary>
/// Turns a stream of GsDomainEvent into caddie-relevant CaddieEvent occurrences, applying each
/// one to the RoundStateManager along the way. Guards against duplicate events with an
/// EventKey cache (spec section 10): CcName + Hole + ShotCount + EventType, cleared whenever a
/// new CC is selected (i.e. a new round starts) so it never grows unbounded across sessions.
///
/// FSM transition lines are the trigger for SHOT_READY and HOLE_END; BallSleep/HoleStart/
/// CcSelected carry their own data directly.
///
/// Process() returns the emitted CaddieEvent directly (at most one per call - every Handle*
/// method below has exactly one Emit(...) return path) rather than raising an event, so the
/// caller (BridgePipeline) can build and hand off the resulting packet while still holding
/// whatever lock protects RoundStateManager, with no dynamic event subscription per call.
/// </summary>
public sealed class CaddieEventDetector
{
    private const string ShotReadyState = "U1RoundShotReadyState";
    private const string PreShotReadyState = "U1RoundPreShotReadyState";
    private const string ShotState = "U1RoundShotState";
    private const string HoleEndState = "U1RoundHoleEndState";
    private const string RoundStartState = "U1RoundStartState";
    private const string RoundEndState = "U1RoundEndState";

    /// <summary>How close two aux-log impact markers (one from interfacedll_log, one from
    /// sensor_log) must be to count as the same physical impact. Widened well past the ~7-9ms
    /// cross-log offset the original (deleted) implementation reportedly measured, since that
    /// exact figure could not be recovered and this is a fresh reconstruction from real samples -
    /// see InterfaceDllLogParser.cs remarks.</summary>
    private static readonly TimeSpan ImpactCorrelationWindow = TimeSpan.FromMilliseconds(200);

    private readonly RoundStateManager _state;
    private readonly HashSet<string> _processedKeys = new();

    // Last-seen timestamp per aux log, for SENSOR_IMPACT correlation. Deliberately only ever
    // compared against a marker's OWN timestamp when it arrives (never buffered waiting for the
    // other log to "catch up") - consistent with the no-look-ahead principle this whole class
    // already follows for client_log.
    private DateTime? _lastInterfaceDllImpact;
    private DateTime? _lastSensorImpact;

    public CaddieEventDetector(RoundStateManager state)
    {
        _state = state;
    }

    public CaddieEvent? Process(GsDomainEvent domainEvent, IReadOnlyList<string> sourceLines)
    {
        // No CcName-known gate here (tried once, reverted): a real client_log file can carry
        // leftover practice activity before a same-file CC_START, but a real session
        // ("송민석" sample) can also legitimately start mid-round with NO CC_START ever present
        // in that file - forward-only processing can't tell those two apart in advance, so
        // suppressing "until CcName is known" would silently drop an entire valid mid-round
        // session forever. The seq-collision problem this was meant to solve is instead fixed at
        // the source: BridgePipeline's seq counter is now strictly monotonic and never resets, so
        // nothing needs to be suppressed to keep it unique.
        return domainEvent switch
        {
            CcSelectedEvent cc => HandleCcSelected(cc, sourceLines),
            HoleStartEvent holeStart => HandleHoleStart(holeStart, sourceLines),
            BallSleepEvent ballSleep => HandleBallSleep(ballSleep, sourceLines),
            HoleOutScoreEvent holeOutScore => ApplyOnly(() => _state.ApplyHoleOutScore(holeOutScore)),
            TeeBallPositionEvent teePos => ApplyOnly(() => _state.ApplyTeeBallPosition(teePos)),
            UserLoginEvent userLogin => HandleUserLogin(userLogin, sourceLines),
            FsmTransitionEvent fsm => HandleFsmTransition(fsm, sourceLines),
            ImpactMarkerEvent impact => HandleImpactMarker(impact, sourceLines),
            _ => null
        };
    }

    private static CaddieEvent? ApplyOnly(Action apply)
    {
        apply();
        return null;
    }

    private CaddieEvent? HandleCcSelected(CcSelectedEvent cc, IReadOnlyList<string> sourceLines)
    {
        var key = $"{cc.CcName}_CC_START";
        if (!_processedKeys.Add(key))
            return null;

        // New CC == new round: old per-round dedup keys no longer apply.
        _processedKeys.Clear();
        _processedKeys.Add(key);

        _state.ApplyCcSelected(cc);
        return Emit(CaddieEventType.CC_START, cc.Timestamp, key, sourceLines);
    }

    private CaddieEvent? HandleHoleStart(HoleStartEvent holeStart, IReadOnlyList<string> sourceLines)
    {
        var ccName = _state.Current.CcName ?? "Unknown";
        var key = $"{ccName}_{holeStart.Hole}_HOLE_START";
        if (!_processedKeys.Add(key))
            return null;

        _state.ApplyHoleStart(holeStart);
        return Emit(CaddieEventType.HOLE_START, holeStart.Timestamp, key, sourceLines);
    }

    private CaddieEvent? HandleBallSleep(BallSleepEvent ballSleep, IReadOnlyList<string> sourceLines)
    {
        var ccName = _state.Current.CcName ?? "Unknown";
        var key = $"{ccName}_{ballSleep.Hole}_{ballSleep.ShotCount}_BALL_SLEEP";
        if (!_processedKeys.Add(key))
            return null;

        _state.ApplyBallSleep(ballSleep);
        return Emit(CaddieEventType.BALL_SLEEP, ballSleep.Timestamp, key, sourceLines);
    }

    private CaddieEvent? HandleUserLogin(UserLoginEvent userLogin, IReadOnlyList<string> sourceLines)
    {
        var previous = (_state.Current.UserCode, _state.Current.UserId, _state.Current.NickName);
        _state.ApplyUserLogin(userLogin);

        // The billing line repeats verbatim several times per session (confirmed - 3x in real
        // samples) - only announce it once, or again if it genuinely changed (past-state
        // comparison only, same pattern as CLUB_CHANGE).
        if (previous == (userLogin.UserCode, userLogin.UserId, userLogin.NickName))
            return null;

        var key = $"LOGIN_{userLogin.UserCode}_{userLogin.UserId}_{userLogin.Timestamp:O}";
        return Emit(CaddieEventType.PLAYER_LOGIN, userLogin.Timestamp, key, sourceLines);
    }

    private CaddieEvent? HandleFsmTransition(FsmTransitionEvent fsm, IReadOnlyList<string> sourceLines)
    {
        if (fsm.Prev == PreShotReadyState && fsm.New == ShotReadyState)
        {
            var ccName = _state.Current.CcName ?? "Unknown";
            var hole = _state.Current.CurrentHole ?? 0;
            var shotNo = _state.Current.CurrentShotNumber;
            var key = $"{ccName}_{hole}_{shotNo}_SHOT_READY";
            if (!_processedKeys.Add(key))
                return null;

            _state.MarkShotReady(fsm.Timestamp);
            return Emit(CaddieEventType.SHOT_READY, fsm.Timestamp, key, sourceLines);
        }

        if (fsm.Prev == ShotReadyState && fsm.New == ShotState)
        {
            // The swing itself has started - result won't land until BALL_SLEEP, which is
            // confirmed to lag 6-10s behind the real (sensor-timed) impact due to ball-flight
            // simulation. This is purely "did this single line just happen", no look-ahead.
            var ccName = _state.Current.CcName ?? "Unknown";
            var hole = _state.Current.CurrentHole ?? 0;
            var shotNo = _state.Current.CurrentShotNumber;
            var key = $"{ccName}_{hole}_{shotNo}_SHOT_IN_PROGRESS";
            if (!_processedKeys.Add(key))
                return null;

            _state.ApplyShotInProgress(fsm.Timestamp);
            return Emit(CaddieEventType.SHOT_IN_PROGRESS, fsm.Timestamp, key, sourceLines);
        }

        if (fsm.New == HoleEndState)
        {
            // Widened to match on New alone: a normal hole-out flows ShotEndState -> HoleEndState,
            // but a manually-skipped hole flows ShotReadyState -> HoleEndState directly. Filtering
            // on a specific Prev value would silently miss the skip case.
            var ccName = _state.Current.CcName ?? "Unknown";
            var hole = _state.Current.CurrentHole ?? 0;
            var key = $"{ccName}_{hole}_HOLE_END";
            if (!_processedKeys.Add(key))
                return null;

            _state.MarkHoleEnd(fsm.Timestamp);
            return Emit(CaddieEventType.HOLE_END, fsm.Timestamp, key, sourceLines);
        }

        if (fsm.New == RoundStartState)
        {
            var ccName = _state.Current.CcName ?? "Unknown";
            var key = $"{ccName}_ROUND_START";
            if (!_processedKeys.Add(key))
                return null;

            _state.MarkRoundStart(fsm.Timestamp);
            return Emit(CaddieEventType.ROUND_START, fsm.Timestamp, key, sourceLines);
        }

        if (fsm.New == RoundEndState)
        {
            // Widened to match on New alone, same reasoning as HOLE_END above: a real sample
            // showed this reached both from a normal in-round state AND from a practice/training
            // state before any CC_START (docs/PARSING_RULES.md section 12) - "however the round
            // ended" is deliberately not narrowed to one specific Prev value.
            var ccName = _state.Current.CcName ?? "Unknown";
            var key = $"{ccName}_ROUND_END";
            if (!_processedKeys.Add(key))
                return null;

            _state.MarkRoundEnd(fsm.Timestamp);
            return Emit(CaddieEventType.ROUND_END, fsm.Timestamp, key, sourceLines);
        }

        return null;
    }

    private CaddieEvent? HandleImpactMarker(ImpactMarkerEvent impact, IReadOnlyList<string> sourceLines)
    {
        var otherPrevious = impact.Source == ImpactMarkerSource.InterfaceDll ? _lastSensorImpact : _lastInterfaceDllImpact;
        var otherLabel = impact.Source == ImpactMarkerSource.InterfaceDll ? "sensor_log" : "interfacedll_log";

        if (impact.Source == ImpactMarkerSource.InterfaceDll)
            _lastInterfaceDllImpact = impact.Timestamp;
        else
            _lastSensorImpact = impact.Timestamp;

        var key = $"SENSOR_IMPACT_{impact.Source}_{impact.Timestamp:O}";
        if (!_processedKeys.Add(key))
            return null;

        string note;
        if (otherPrevious is { } other && (impact.Timestamp - other).Duration() <= ImpactCorrelationWindow)
            note = $"{otherLabel} 마커와 매칭됨 (Δ{(impact.Timestamp - other).Duration().TotalMilliseconds:F0}ms)";
        else
            note = $"{impact.Source} 단일 소스 (correlation window 내 {otherLabel} 마커 없음)";

        return Emit(CaddieEventType.SENSOR_IMPACT, impact.Timestamp, key, sourceLines, note);
    }

    private static CaddieEvent Emit(CaddieEventType type, DateTime timestamp, string key, IReadOnlyList<string> sourceLines, string? note = null) => new()
    {
        Type = type,
        Timestamp = timestamp,
        EventKey = key,
        SourceLines = sourceLines,
        Note = note
    };
}
