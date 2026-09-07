using System.Globalization;
using System.Text.RegularExpressions;
using GSAICaddieBridge.Models;

namespace GSAICaddieBridge.Parsing;

/// <summary>
/// Recognizes the club-impact marker in sensor_log (Golfzon TV/vision sensor log). Confirmed
/// from a real session sample
/// (C:\Users\owner\Downloads\log\크리스탈밸리\sensor_log\TVlog_20260827_0.log):
///   [2026/08/27_14:53:07.345][11932] CGzUIManager::OnPostCommand() GZ_NOTI_CLUB_IMPACT  :1
/// ":1" marks impact confirmed (":0" is a reset/no-impact notification and is ignored). Unlike
/// interfacedll_log this line carries a full date, so no anchor date is needed.
///
/// See InterfaceDllLogParser.cs for the note on this being a 2026-09-04 reconstruction.
/// </summary>
public static partial class SensorLogParser
{
    [GeneratedRegex(@"^\[(?<ts>\d{4}/\d{2}/\d{2}_\d{2}:\d{2}:\d{2}\.\d{3})\]\[\d+\]\s*CGzUIManager::OnPostCommand\(\)\s*GZ_NOTI_CLUB_IMPACT\s*:1")]
    private static partial Regex ImpactRegex();

    [GeneratedRegex(@"^\[(?<ts>\d{4}/\d{2}/\d{2}_\d{2}:\d{2}:\d{2}\.\d{3})\]")]
    private static partial Regex TimestampPrefixRegex();

    private const string TimestampFormat = "yyyy/MM/dd_HH:mm:ss.fff";

    public static GsDomainEvent? Parse(string rawLine)
    {
        var m = ImpactRegex().Match(rawLine);
        if (!m.Success)
            return null;

        var ts = TryGetTimestamp(rawLine);
        if (ts is null)
            return null;

        return new ImpactMarkerEvent
        {
            Timestamp = ts.Value,
            SourceLine = rawLine,
            Source = ImpactMarkerSource.Sensor
        };
    }

    /// <summary>See InterfaceDllLogParser.TryGetTimeOfDay - the SynchronizedReplayGroup analogue
    /// for a log that already carries a full date.</summary>
    public static DateTime? TryGetTimestamp(string rawLine)
    {
        var m = TimestampPrefixRegex().Match(rawLine);
        if (!m.Success)
            return null;
        return DateTime.TryParseExact(m.Groups["ts"].Value, TimestampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var ts)
            ? ts
            : null;
    }
}
