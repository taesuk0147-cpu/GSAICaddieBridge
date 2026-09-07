namespace GSAICaddieBridge.Models;

public enum CaddieEventType
{
    /// <summary>UU1RoundStartState FSM transition - confirmed to occur AFTER CC_START and
    /// BEFORE the first HOLE_START in a real session (2026-09-04, see
    /// docs/PARSING_RULES.md section 12). Produces a packet like the other 6 AI events.</summary>
    ROUND_START,

    CC_START,
    HOLE_START,
    BALL_SLEEP,
    SHOT_READY,
    HOLE_END,

    /// <summary>UU1RoundEndState FSM transition - the round's actual end, however it happened
    /// (normal completion or the player exiting mid-round; both were observed to transition into
    /// this same state, mirroring how HOLE_END doesn't filter on Prev either). Produces a
    /// packet like the other 6 AI events. See docs/PARSING_RULES.md section 12.</summary>
    ROUND_END,

    SHOT_IN_PROGRESS,
    PLAYER_LOGIN,

    /// <summary>interfacedll_log/sensor_log club-impact marker (2026-09-04 reconstruction of the
    /// 3-log pipeline). Internal-only like SHOT_IN_PROGRESS - GsPacketBuilder.Build returns null
    /// for it; it exists purely for Timeline visibility of the two optional auxiliary logs.</summary>
    SENSOR_IMPACT
}

/// <summary>
/// One caddie-relevant occurrence produced by the EventDetector. CaddieEventDetector itself
/// knows nothing about packets/sessions - it leaves Packet null; BridgePipeline fills it in
/// right after receiving the event (see BridgePipeline.EmitPacket), since only the pipeline
/// tracks the session-wide sequence counter.
/// </summary>
public sealed class CaddieEvent
{
    public required CaddieEventType Type { get; init; }
    public required DateTime Timestamp { get; init; }
    public required string EventKey { get; init; }
    public required IReadOnlyList<string> SourceLines { get; init; }
    public GsPacket? Packet { get; set; }

    /// <summary>Optional extra detail for the Timeline message, currently only used by
    /// SENSOR_IMPACT to report whether the other aux log corroborated it within the correlation
    /// window (see CaddieEventDetector.HandleImpactMarker) - never part of the AI packet.</summary>
    public string? Note { get; init; }
}
