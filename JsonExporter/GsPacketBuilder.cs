using System.Text.Encodings.Web;
using System.Text.Json;
using GSAICaddieBridge.Models;

namespace GSAICaddieBridge.Export;

/// <summary>
/// Builds the locked "AI Caddie Context Packet v1.0" from the current RoundContext at the moment
/// a CaddieEvent fires. This is the only bridge between "GS log analysis" and "AI-facing wire
/// format" - kept as one small, deliberate seam so the two can evolve independently.
/// </summary>
public static class GsPacketBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Null for CaddieEventType.SHOT_IN_PROGRESS - it has no place in the fixed v1.0
    /// packet structure (internal Timeline/state-tracking only, per the caddie principle that by
    /// the time a swing has started it's too late to advise on it).</summary>
    public static GsPacket? Build(CaddieEvent e, RoundContext state)
    {
        var eventType = EventTypeFor(e.Type);
        if (eventType is null)
            return null;

        return new GsPacket
        {
            Header = new PacketHeader
            {
                EventType = eventType,
                Timestamp = FormatTimestamp(e.Timestamp)
            },
            User = new UserContext
            {
                // Falls back to the in-round nickname (e.g. "PLAYER1") when no real login has
                // been seen yet - never a guessed/validated login ID (spec section 4).
                UserId = state.UserId ?? state.PlayerId
            },
            CurrentPlay = new CurrentPlayContext
            {
                CcId = state.CcId,
                CcName = state.CcName,
                Hole = state.CurrentHole,
                Par = state.Par,
                ShotNo = state.CurrentHole is null ? null : state.CurrentShotNumber,
                ShotReady = state.ShotReady,
                RemainingDistance = state.RemainDistance,
                Lie = state.SurfaceType
            },
            Position = new PositionContext
            {
                Ball = new Vector3Payload { X = state.BallX, Y = state.BallY, Z = state.BallZ },
                Pin = new Vector3Payload { X = state.PinX, Y = state.PinY, Z = state.PinZ }
            },
            CourseContext = new CourseContext(),
            PlayerContext = new PlayerContext(),
            PreviousShot = new PreviousShotContext
            {
                Distance = state.PreviousShotDistance,
                Carry = state.PreviousCarry,
                BallFlight = state.PreviousBallFlight,
                Result = state.HoleOutScore
            }
        };
    }

    private static string? EventTypeFor(CaddieEventType type) => type switch
    {
        CaddieEventType.ROUND_START => "ROUND_START",
        CaddieEventType.CC_START => "CC_START",
        CaddieEventType.HOLE_START => "HOLE_START",
        CaddieEventType.SHOT_READY => "SHOT_READY",
        CaddieEventType.BALL_SLEEP => "SHOT_RESULT",
        CaddieEventType.HOLE_END => "HOLE_END",
        CaddieEventType.ROUND_END => "ROUND_END",
        CaddieEventType.PLAYER_LOGIN => "PLAYER_LOGIN",
        _ => null // SHOT_IN_PROGRESS, SENSOR_IMPACT - internal only, see their CaddieEventType remarks
    };

    public static string ToJson(GsPacket packet) => JsonSerializer.Serialize(packet, JsonOptions);

    /// <summary>client_log only carries millisecond precision; +09:00 is a fixed KST offset (this
    /// Bridge only ever runs against Korean GS installations, and client_log timestamps carry no
    /// zone of their own) - never a computed/guessed offset.</summary>
    private static string FormatTimestamp(DateTime ts) => ts.ToString("yyyy-MM-ddTHH:mm:ss.fff") + "+09:00";
}
