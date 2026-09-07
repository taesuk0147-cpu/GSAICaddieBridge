namespace GSAICaddieBridge.Models;

/// <summary>
/// The Bridge's single source of truth for "what is currently happening in the round". Fields
/// are only ever updated when a new, confirmed value arrives from the GS log - never overwritten
/// with null/Unknown just because a given log line didn't happen to mention them. Trimmed to
/// exactly what the AI Caddie Context Packet v1.0 needs (plus PlayerId, which the UI's "User"
/// display falls back to when no real login has happened yet) - no sensor/physics detail, no
/// club tracking (dropped in the v1.0 packet redesign; neither appears anywhere in the fixed
/// packet structure or the new UI field list).
/// </summary>
public sealed class RoundContext
{
    public string? CcId { get; set; }
    public string? CcName { get; set; }

    /// <summary>In-round nickname from BallSleep's "Player" field - the fallback identifier for
    /// the packet's user.userId when no real login (UserId below) has been seen yet.</summary>
    public string? PlayerId { get; set; }

    /// <summary>Login identity from U1BillingLog's [UserCode]/[UserID]/[NickName] line. Persists
    /// for the whole app session, not just one round - a user doesn't "log out" mid-session in
    /// what we've seen.</summary>
    public string? UserCode { get; set; }
    public string? UserId { get; set; }
    public string? NickName { get; set; }

    public int? CurrentHole { get; set; }
    public int? Par { get; set; }

    /// <summary>1-based shot number for the shot the player is about to take.</summary>
    public int CurrentShotNumber { get; set; } = 1;

    /// <summary>True only in the window between a SHOT_READY FSM transition and the next swing
    /// starting (or a new hole/CC beginning) - mirrors currentPlay.shotReady in the AI packet.</summary>
    public bool ShotReady { get; set; }

    public double? RemainDistance { get; set; }
    public string? SurfaceType { get; set; }

    public double? BallX { get; set; }
    public double? BallY { get; set; }
    public double? BallZ { get; set; }

    /// <summary>No GS log source exists for pin position in this version - these are declared so
    /// GsPacketBuilder has somewhere to read a confirmed value from if a future log reveals one,
    /// but nothing currently ever sets them (position.pin is always null in the packet - never
    /// estimated).</summary>
    public double? PinX { get; set; }
    public double? PinY { get; set; }
    public double? PinZ { get; set; }

    public double? PreviousShotDistance { get; set; }
    public double? PreviousCarry { get; set; }
    public string? PreviousBallFlight { get; set; }
    public int? LastCompletedShotCount { get; set; }

    /// <summary>Feeds previousShot.result - a hole-level score (e.g. "DoubleBogey"), only known
    /// once a hole finishes, so it reads null for most of a hole's shots. Real per-shot outcome
    /// text was seen once in a raw log line (UpdateShotResult ... ShotResultType) but its format
    /// was never explicitly requested, so it isn't parsed - HoleOutScore is what was asked for.</summary>
    public string? HoleOutScore { get; set; }

    /// <summary>True from the moment a shot is struck (ShotReadyState -> ShotState) until the
    /// result lands (BALL_SLEEP) - the ball-flight simulation delay the client_log alone can't
    /// otherwise explain (confirmed 6-10s gap vs. real sensor impact time).</summary>
    public bool IsCalculating { get; set; }
    public DateTime? CalculatingStartedAt { get; set; }

    public string? LastEvent { get; set; }
    public DateTime? LastEventTime { get; set; }

    public RoundContext Clone() => (RoundContext)MemberwiseClone();
}
