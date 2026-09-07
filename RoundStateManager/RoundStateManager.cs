using GSAICaddieBridge.Models;

namespace GSAICaddieBridge.RoundState;

/// <summary>
/// Owns the single mutable RoundContext and is the only place allowed to change it. Applies one
/// GS domain event at a time; every Apply* method only ever sets fields that event actually
/// carries, so an incomplete or unrelated log line can never blank out a previously-known good
/// value.
/// Not thread-safe by itself - the pipeline guarantees events are applied from a single
/// processing thread (true by construction now that client_log is the only log source).
/// </summary>
public sealed class RoundStateManager
{
    public RoundContext Current { get; } = new();

    public void ApplyCcSelected(CcSelectedEvent e)
    {
        Current.CcId = e.CcId;
        Current.CcName = e.CcName;
        Current.CurrentHole = null;
        Current.Par = null;
        Current.CurrentShotNumber = 1;
        Current.ShotReady = false;
        ResetShotFields();
        Touch(CaddieEventType.CC_START, e.Timestamp);
    }

    /// <summary>Login identity persists across CC changes within the same app session (not
    /// reset by ApplyCcSelected) - we've never observed a user "log out" mid-session.</summary>
    public void ApplyUserLogin(UserLoginEvent e)
    {
        Current.UserCode = e.UserCode;
        Current.UserId = e.UserId;
        Current.NickName = e.NickName;
    }

    public void ApplyHoleStart(HoleStartEvent e)
    {
        Current.CurrentHole = e.Hole;
        Current.Par = e.Par;
        Current.CurrentShotNumber = 1;
        Current.ShotReady = false;
        ResetShotFields();
        Touch(CaddieEventType.HOLE_START, e.Timestamp);
    }

    public void ApplyBallSleep(BallSleepEvent e)
    {
        Current.PlayerId = e.PlayerId;
        Current.RemainDistance = e.RemainDist;
        Current.SurfaceType = e.SurfaceType;
        Current.BallX = e.X;
        Current.BallY = e.Y;
        Current.BallZ = e.Z;
        Current.PreviousShotDistance = e.ShotDist;
        Current.PreviousCarry = e.Carry;
        Current.PreviousBallFlight = e.BallFlight;
        Current.LastCompletedShotCount = e.ShotCount;
        Current.CurrentShotNumber = e.ShotCount + 1;
        Current.IsCalculating = false;
        Current.ShotReady = false;
        // CalculatingStartedAt is deliberately NOT cleared here (unlike the other "reset per
        // shot" fields) - the "결과 계산 중" banner needs it a moment longer. ApplyShotInProgress
        // overwrites it with the next shot's start time when that shot begins.
        Touch(CaddieEventType.BALL_SLEEP, e.Timestamp);
    }

    public void ApplyHoleOutScore(HoleOutScoreEvent e)
    {
        Current.HoleOutScore = e.Score;
    }

    /// <summary>Fires shortly after HOLE_START/ResetShotFields, before SHOT_READY - fills
    /// position.ball with the player's real tee-box position (2026-09-04, see
    /// docs/PARSING_RULES.md section 12) so the first SHOT_READY of a hole has a position instead
    /// of null the way it did before (only BALL_SLEEP - i.e. the shot's RESULT - ever set it).
    /// State-only, like ApplyHoleOutScore - no CaddieEvent/packet of its own.</summary>
    public void ApplyTeeBallPosition(TeeBallPositionEvent e)
    {
        Current.PlayerId = e.PlayerId;
        Current.BallX = e.X;
        Current.BallY = e.Y;
        Current.BallZ = e.Z;
    }

    /// <summary>Fires after CC_START, before the first HOLE_START (confirmed ordering in a real
    /// session) - doesn't reset anything CC_START/ApplyCcSelected hasn't already reset.</summary>
    public void MarkRoundStart(DateTime timestamp) => Touch(CaddieEventType.ROUND_START, timestamp);

    /// <summary>No RoundContext fields to reset - the round is over, whatever state it ended in
    /// (last hole/shot/position) is exactly what the final packet should reflect.</summary>
    public void MarkRoundEnd(DateTime timestamp) => Touch(CaddieEventType.ROUND_END, timestamp);

    public void ApplyShotInProgress(DateTime timestamp)
    {
        Current.IsCalculating = true;
        Current.CalculatingStartedAt = timestamp;
        Current.ShotReady = false;
        Touch(CaddieEventType.SHOT_IN_PROGRESS, timestamp);
    }

    public void MarkShotReady(DateTime timestamp)
    {
        Current.ShotReady = true;
        Touch(CaddieEventType.SHOT_READY, timestamp);
    }

    public void MarkHoleEnd(DateTime timestamp) => Touch(CaddieEventType.HOLE_END, timestamp);

    public RoundContext Snapshot() => Current.Clone();

    private void Touch(CaddieEventType type, DateTime timestamp)
    {
        Current.LastEvent = type.ToString();
        Current.LastEventTime = timestamp;
    }

    private void ResetShotFields()
    {
        Current.RemainDistance = null;
        Current.SurfaceType = null;
        Current.BallX = null;
        Current.BallY = null;
        Current.BallZ = null;
        Current.PreviousShotDistance = null;
        Current.PreviousCarry = null;
        Current.PreviousBallFlight = null;
        Current.LastCompletedShotCount = null;
        Current.HoleOutScore = null;
    }
}
