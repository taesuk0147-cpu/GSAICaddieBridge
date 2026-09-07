namespace GSAICaddieBridge.Models;

/// <summary>
/// Strongly-typed representations of the GS log patterns confirmed by direct analysis of a
/// real GS session log (U1Project / Golfzon engine, see docs/PARSING_RULES.md). These are the
/// only patterns the Parser recognizes - nothing here is guessed.
/// </summary>
public abstract class GsDomainEvent
{
    public required DateTime Timestamp { get; init; }
    public required string SourceLine { get; init; }
}

/// <summary>UU1AICCSelectionData::SetSelectedCCID(...) &lt;CcName&gt; [&lt;CcId&gt;]</summary>
public sealed class CcSelectedEvent : GsDomainEvent
{
    public required string CcName { get; init; }
    public required string CcId { get; init; }
}

/// <summary>UU1RoundHoleStartState::Initialize(...) Hole : N Par : N</summary>
public sealed class HoleStartEvent : GsDomainEvent
{
    public required int Hole { get; init; }
    public required int Par { get; init; }
}

/// <summary>UU1Player::BallSleep(...) Hole : N Player : X, ShotCount : N, ShotDist : F, RemainDist : F,
/// SurfaceType : X, Carry : F, BallFlights : X, Pos : {X=F Y=F Z=F}</summary>
public sealed class BallSleepEvent : GsDomainEvent
{
    public required int Hole { get; init; }
    public required string PlayerId { get; init; }
    public required int ShotCount { get; init; }
    public required double ShotDist { get; init; }
    public required double RemainDist { get; init; }
    public required string SurfaceType { get; init; }
    public required double Carry { get; init; }
    public required string BallFlight { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }
    public required double Z { get; init; }
}

/// <summary>AU1GolfGameMode::OnFSMStateChanged(...) Prev = X, New = Y - the FSM transition line
/// that fires exactly once per round-state change (used to detect SHOT_READY and HOLE_END).</summary>
public sealed class FsmTransitionEvent : GsDomainEvent
{
    public required string Prev { get; init; }
    public required string New { get; init; }
}

/// <summary>UU1GolfRule::UpdateHoleOutScore(...) Player : X HoleOutScore : Y</summary>
public sealed class HoleOutScoreEvent : GsDomainEvent
{
    public required string PlayerId { get; init; }
    public required string Score { get; init; }
}

/// <summary>U1BillingLog: [UserCode] = 0 , [UserID] = guest_1 , [NickName] = PLAYER1 ,
/// [GameNumber] = N - the "who is logged in" identity info requested explicitly (this had no
/// packet representation before - client_log only otherwise carries the in-round nickname via
/// BallSleep's "Player" field, never UserCode/UserID).</summary>
public sealed class UserLoginEvent : GsDomainEvent
{
    public required string UserCode { get; init; }
    public required string UserId { get; init; }
    public required string NickName { get; init; }
}

/// <summary>UU1Player::SetTeeBallPosition(...) Player Hole : N TeeType : X X: F Y : F Z : F -
/// fires once per hole, shortly after HOLE_START (while the FSM is in PreShotReadyState, before
/// the SHOT_READY transition) - gives the player's actual standing position for their tee shot,
/// confirmed 2026-09-04 (docs/PARSING_RULES.md section 12). State-only, like HoleOutScoreEvent -
/// no CaddieEvent/packet of its own; it just fills position.ball in time for SHOT_READY (the
/// first shot of a hole otherwise had no position at all until BALL_SLEEP produced one).</summary>
public sealed class TeeBallPositionEvent : GsDomainEvent
{
    public required int Hole { get; init; }
    public required string PlayerId { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }
    public required double Z { get; init; }
}

/// <summary>Which optional auxiliary log a club-impact marker came from - see
/// LogParser/InterfaceDllLogParser.cs and LogParser/SensorLogParser.cs. Neither log is client_log,
/// so this never carries CC/hole/shot data of its own; it only marks a moment in time.</summary>
public enum ImpactMarkerSource { InterfaceDll, Sensor }

/// <summary>GZ_NOTI_CLUB_IMPACT marker from interfacedll_log or sensor_log (2026-09-04
/// reconstruction of the 3-log pipeline - see InterfaceDllLogParser.cs remarks). Internal
/// monitoring only: it never produces an AI packet (see JsonExporter/GsPacketBuilder.cs), only a
/// Real-time Event Timeline row, same as SHOT_IN_PROGRESS.</summary>
public sealed class ImpactMarkerEvent : GsDomainEvent
{
    public required ImpactMarkerSource Source { get; init; }
}
