using System.Globalization;
using System.Text.RegularExpressions;

namespace GSAICaddieBridge.Parsing;

/// <summary>
/// Splits a raw GS log line into timestamp/frame/content. Confirmed format from a real GS
/// session log:
///   [2026.08.28-09.12.06:410][828]U1: UU1Player::BallSleep(2334) Hole : 1 ...
/// </summary>
public static partial class GsLogLineParser
{
    [GeneratedRegex(@"^\[(?<ts>\d{4}\.\d{2}\.\d{2}-\d{2}\.\d{2}\.\d{2}:\d{3})\]\[\s*(?<frame>\d+)\](?<rest>.*)$")]
    private static partial Regex PrefixRegex();

    private const string TimestampFormat = "yyyy.MM.dd-HH.mm.ss:fff";

    public static GsRawLine Parse(string rawLine)
    {
        var match = PrefixRegex().Match(rawLine);
        if (!match.Success)
        {
            return new GsRawLine
            {
                HasStandardPrefix = false,
                Content = rawLine,
                RawLine = rawLine
            };
        }

        DateTime? ts = DateTime.TryParseExact(
            match.Groups["ts"].Value, TimestampFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsed)
            ? parsed
            : null;

        return new GsRawLine
        {
            HasStandardPrefix = true,
            Timestamp = ts,
            Frame = int.TryParse(match.Groups["frame"].Value, out var frame) ? frame : null,
            Content = match.Groups["rest"].Value,
            RawLine = rawLine
        };
    }
}
