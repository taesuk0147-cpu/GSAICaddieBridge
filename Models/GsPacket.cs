namespace GSAICaddieBridge.Models;

/// <summary>
/// The fixed "AI Caddie Context Packet v1.0" - the locked wire structure this Bridge hands to
/// an AI caddie engine, built by JsonExporter/GsPacketBuilder.cs from the current RoundContext
/// whenever one of the 6 canonical events fires (CC_START/HOLE_START/SHOT_READY/SHOT_RESULT/
/// HOLE_END/PLAYER_LOGIN). Every block is always present; individual fields are null only when
/// the GS log genuinely hasn't confirmed them yet - never fabricated or guessed (e.g. Pin
/// position, CourseContext, PlayerContext have no GS log source at all in this version and are
/// therefore always null/empty).
/// </summary>
public sealed class GsPacket
{
    public required PacketHeader Header { get; init; }
    public required UserContext User { get; init; }
    public required CurrentPlayContext CurrentPlay { get; init; }
    public required PositionContext Position { get; init; }
    public required CourseContext CourseContext { get; init; }
    public required PlayerContext PlayerContext { get; init; }
    public required PreviousShotContext PreviousShot { get; init; }
}

public sealed class PacketHeader
{
    public string Version { get; init; } = "1.0";
    public required string EventType { get; init; }

    /// <summary>ISO-8601 with a fixed +09:00 (KST) offset - client_log timestamps carry no
    /// timezone of their own, but this Bridge only ever runs against Korean GS installations.</summary>
    public required string Timestamp { get; init; }
    public string Source { get; init; } = "GS";
}

/// <summary>Login/identification only - never anything auth-sensitive (no passwords, tokens, or
/// keys). LoginState/LoginType/PlayerNo have no confirmed GS log source in this version and stay
/// null rather than being guessed.</summary>
public sealed class UserContext
{
    public string? UserId { get; init; }
    public string? LoginState { get; init; }
    public string? LoginType { get; init; }
    public string? PlayerNo { get; init; }
}

public sealed class CurrentPlayContext
{
    public string? CcId { get; init; }
    public string? CcName { get; init; }
    public int? Hole { get; init; }
    public int? Par { get; init; }
    public int? ShotNo { get; init; }
    public bool ShotReady { get; init; }
    public double? RemainingDistance { get; init; }
    public string? Lie { get; init; }
}

public sealed class Vector3Payload
{
    public double? X { get; init; }
    public double? Y { get; init; }
    public double? Z { get; init; }
}

/// <summary>Ball is the confirmed post-BallSleep position. Pin has no source in the current GS
/// logs and is always null - not estimated.</summary>
public sealed class PositionContext
{
    public required Vector3Payload Ball { get; init; }
    public required Vector3Payload Pin { get; init; }
}

/// <summary>Reserved for future course-DB integration (hazards/OB/elevation/heading) - v0.1 has
/// no GS log source for any of this, so it's always empty/null. Never fabricated.</summary>
public sealed class CourseContext
{
    public List<string> Hazards { get; init; } = new();
    public List<string> Ob { get; init; } = new();
    public double? Elevation { get; init; }
    public double? Heading { get; init; }
}

/// <summary>Reserved for future personalized-caddie integration (per-player club distances, miss
/// tendencies, etc.) - not derivable from GS logs, always null in this version.</summary>
public sealed class PlayerContext
{
    public double? ClubDistance { get; init; }
    public string? MissPattern { get; init; }
    public string? ShotShape { get; init; }
    public string? Condition { get; init; }
}

/// <summary>Optional context, not required for a SHOT_READY packet to be valid - GS log may not
/// have a previous shot yet (first shot of a round) or a hole score yet (mid-hole).</summary>
public sealed class PreviousShotContext
{
    public double? Distance { get; init; }
    public double? Carry { get; init; }
    public string? BallFlight { get; init; }
    public string? Result { get; init; }
}
