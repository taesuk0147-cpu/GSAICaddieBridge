namespace GSAICaddieBridge.Parsing;

/// <summary>
/// Result of splitting one raw GS log line into its standard "[timestamp][frame]" prefix and
/// the remaining message. Not every line in a GS log has this prefix (e.g. pretty-printed JSON
/// blocks the client dumps span several bare lines) - those come back with HasStandardPrefix
/// = false and Content set to the raw text, so they can still be shown in the Raw Log panel.
/// </summary>
public sealed class GsRawLine
{
    public DateTime? Timestamp { get; init; }
    public int? Frame { get; init; }
    public bool HasStandardPrefix { get; init; }
    public required string Content { get; init; }
    public required string RawLine { get; init; }
}
