using System.Globalization;
using System.Text.RegularExpressions;
using GSAICaddieBridge.Models;

namespace GSAICaddieBridge.Parsing;

/// <summary>
/// Recognizes the club-impact marker in interfacedll_log (Golfzon sensor interface DLL debug
/// log). Confirmed from a real session sample
/// (C:\Users\owner\Downloads\log\크리스탈밸리\interfacedll_log\GSDATA_2026_08_27.log):
///   [07:53:14.024][INFO] [NOTI] GZ_NOTI_CLUB_IMPACT: param1=1, param2=628546860640
/// param1=1 marks the impact edge - checked against the real sample, these lines are spaced
/// seconds/tens-of-seconds apart (one per shot), so no extra de-dup is needed the way BALL_SLEEP
/// needed one. param1=0 lines exist too (more frequent - a reset/off signal) and are ignored.
/// Lines carry time-of-day only (no date) - callers supply an anchor date.
///
/// NOTE: this file (and SensorLogParser.cs, LogWatcher/SynchronizedReplayGroup.cs, and the
/// SENSOR_IMPACT wiring in CaddieEventDetector/BridgePipeline) is a 2026-09-04 RECONSTRUCTION.
/// The original interfacedll_log/sensor_log integration was deliberately deleted earlier the
/// same day as part of the v1.0 packet redesign (this project has no git), and the user then
/// asked for it back - the exact original regex/correlation-window constants could not be
/// recovered from anywhere, so this was rebuilt fresh from the real log samples and re-verified
/// against them. See docs/PROJECT_HANDOFF.md section 11.
/// </summary>
public static partial class InterfaceDllLogParser
{
    [GeneratedRegex(@"^\[(?<ts>\d{2}:\d{2}:\d{2}\.\d{3})\]\[INFO\]\s*\[NOTI\]\s*GZ_NOTI_CLUB_IMPACT:\s*param1=1")]
    private static partial Regex ImpactRegex();

    [GeneratedRegex(@"^\[(?<ts>\d{2}:\d{2}:\d{2}\.\d{3})\]")]
    private static partial Regex TimePrefixRegex();

    private const string TimeFormat = "HH:mm:ss.fff";

    /// <summary>anchorDate supplies the calendar date missing from this log's time-only prefix.
    /// Stateless - a caller merging a whole file (SynchronizedReplayGroup) is responsible for
    /// rolling the anchor forward a day when time-of-day goes backwards (midnight rollover).</summary>
    public static GsDomainEvent? Parse(string rawLine, DateTime anchorDate)
    {
        var m = ImpactRegex().Match(rawLine);
        if (!m.Success)
            return null;

        var timeOfDay = TryGetTimeOfDay(rawLine);
        if (timeOfDay is null)
            return null;

        return new ImpactMarkerEvent
        {
            Timestamp = anchorDate.Date + timeOfDay.Value,
            SourceLine = rawLine,
            Source = ImpactMarkerSource.InterfaceDll
        };
    }

    /// <summary>Extracts just the time-of-day prefix, for callers (SynchronizedReplayGroup) that
    /// need to pace/merge every line by timestamp regardless of whether it's an impact marker.</summary>
    public static TimeSpan? TryGetTimeOfDay(string rawLine)
    {
        var m = TimePrefixRegex().Match(rawLine);
        if (!m.Success)
            return null;
        return DateTime.TryParseExact(m.Groups["ts"].Value, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t.TimeOfDay
            : null;
    }
}
