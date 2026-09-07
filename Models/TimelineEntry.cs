namespace GSAICaddieBridge.Models;

public enum TimelineLevel
{
    LogLine,
    ContextUpdate,
    ShotReady,
    Info,
    Error
}

/// <summary>One row in the Real-time Event Timeline (spec section 12, area 3).</summary>
public sealed class TimelineEntry
{
    public required DateTime Time { get; init; }
    public required string Category { get; init; }
    public required string Message { get; init; }
    public required TimelineLevel Level { get; init; }
    public IReadOnlyList<string> SourceLines { get; init; } = Array.Empty<string>();

    /// <summary>The GsPacket this event produced, pre-serialized - lets the Timeline be browsed
    /// "순차적으로" (in sequence) with each entry's exact wire packet visible on selection.</summary>
    public string? PacketJson { get; init; }
}
