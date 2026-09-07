using System.Globalization;
using System.Text.RegularExpressions;
using GSAICaddieBridge.Models;

namespace GSAICaddieBridge.Parsing;

/// <summary>
/// Recognizes the small set of GS log patterns this Bridge cares about. Every pattern here was
/// taken verbatim from a real GS session log - see docs/PARSING_RULES.md for the source lines
/// each regex was built from. Anything that doesn't match one of these is simply not a caddie
/// event and is ignored (still shown as a raw line, never invented).
///
/// Trimmed to the AI Caddie Context Packet v1.0 scope: club selection, raw-vs-item-corrected
/// sensor detail, and GameNo/session_id tracking were all dropped in that redesign (none of them
/// appear anywhere in the fixed packet structure or the new UI field list).
/// </summary>
public static partial class GsEventParser
{
    // UU1AICCSelectionData::SetSelectedCCID(529) 골프존카운티 안성H [100000436]
    [GeneratedRegex(@"UU1AICCSelectionData::SetSelectedCCID\(\d+\)\s*(?<ccname>.+?)\s*\[(?<ccid>\d+)\]\s*$")]
    private static partial Regex CcSelectedRegex();

    // UU1RoundHoleStartState::Initialize(154) Hole : 1 Par : 4
    [GeneratedRegex(@"UU1RoundHoleStartState::Initialize\(\d+\)\s*Hole\s*:\s*(?<hole>\d+)\s*Par\s*:\s*(?<par>\d+)")]
    private static partial Regex HoleStartRegex();

    // UU1Player::BallSleep(2334) Hole : 1 Player : PLAYER1, ShotCount : 1, ShotDist : 255.00,
    // RemainDist : 95.19, SurfaceType : Fairway, Carry : 243.98, BallFlights : Straight,
    // Pos : {X=36242.365 Y=20377.459 Z=824.953}
    // Player is [^,]+? (not \w+) because a real logged-in user's display name is bracketed
    // (confirmed: "Player : [송민석]," breaks \w+ entirely, silently dropping every BALL_SLEEP
    // for any non-guest player - found via review, verified 0/80 matched before this fix on a
    // real session).
    [GeneratedRegex(
        @"UU1Player::BallSleep\(\d+\)\s*Hole\s*:\s*(?<hole>\d+)\s*Player\s*:\s*(?<player>[^,]+?),\s*" +
        @"ShotCount\s*:\s*(?<shotcount>\d+),\s*ShotDist\s*:\s*(?<shotdist>[-\d.]+),\s*" +
        @"RemainDist\s*:\s*(?<remaindist>[-\d.]+),\s*SurfaceType\s*:\s*(?<surface>\w+),\s*" +
        @"Carry\s*:\s*(?<carry>[-\d.]+),\s*BallFlights\s*:\s*(?<flight>\w+),\s*" +
        @"Pos\s*:\s*\{X=(?<x>[-\d.]+)\s*Y=(?<y>[-\d.]+)\s*Z=(?<z>[-\d.]+)\}")]
    private static partial Regex BallSleepRegex();

    // AU1GolfGameMode::OnFSMStateChanged(781) [OnFSMStateChanged] Prev = U1RoundPreShotReadyState, New = U1RoundShotReadyState
    [GeneratedRegex(@"OnFSMStateChanged\(\d+\)\s*\[OnFSMStateChanged\]\s*Prev\s*=\s*(?<prev>\w+),\s*New\s*=\s*(?<new>\w+)")]
    private static partial Regex FsmTransitionRegex();

    // UU1GolfRule::UpdateHoleOutScore(2405) Player : PLAYER1 HoleOutScore : DoubleBogey
    // Player is .+? (not \w+) - same bracketed-name issue as BallSleep above.
    [GeneratedRegex(@"UU1GolfRule::UpdateHoleOutScore\(\d+\)\s*Player\s*:\s*(?<player>.+?)\s*HoleOutScore\s*:\s*(?<score>\w+)")]
    private static partial Regex HoleOutScoreRegex();

    // UU1Player::SetTeeBallPosition(1440) PLAYER1 Hole : 1 TeeType : Front X: 12001.388638 Y : -9929.285458 Z : -6126.169099
    // Fires once per hole (twice if the player re-tees, e.g. after an OB - same X/Y/Z both times,
    // confirmed 2026-09-04). Player is .+? (not \w+) - same bracketed-name reasoning as BallSleep/
    // HoleOutScore above, though a blank Player was never observed here (see docs/PARSING_RULES.md
    // section 12 - unlike BallSleep, this line never appears during practice/driving-range play).
    [GeneratedRegex(@"UU1Player::SetTeeBallPosition\(\d+\)\s*(?<player>.+?)\s+Hole\s*:\s*(?<hole>\d+)\s*TeeType\s*:\s*\w+\s*X\s*:\s*(?<x>[-\d.]+)\s*Y\s*:\s*(?<y>[-\d.]+)\s*Z\s*:\s*(?<z>[-\d.]+)")]
    private static partial Regex TeeBallPositionRegex();

    // U1BillingLog: Display: [UserCode] = 0 , [UserID] = guest_1 , [NickName] = PLAYER1 , [GameNumber] = 1027229985
    // Confirmed across 3 real sessions (guest and real logged-in accounts alike). NickName can be
    // bracketed for a real account (e.g. "[송민석]") - captured as-is, never stripped/guessed.
    [GeneratedRegex(@"\[UserCode\]\s*=\s*(?<usercode>\S+)\s*,\s*\[UserID\]\s*=\s*(?<userid>\S+)\s*,\s*\[NickName\]\s*=\s*(?<nickname>[^,]+?)\s*,\s*\[GameNumber\]\s*=\s*(?<gamenumber>\d+)")]
    private static partial Regex UserLoginRegex();

    public static GsDomainEvent? Parse(GsRawLine line)
    {
        if (!line.HasStandardPrefix || line.Timestamp is null)
            return null;

        var content = line.Content;
        var ts = line.Timestamp.Value;

        var m = BallSleepRegex().Match(content);
        if (m.Success)
        {
            // Blank Player (literally "Player : ,") marks a driving-range/practice swing, not a
            // real round shot - confirmed 2026-09-04 against real client_log data: 153/153 such
            // lines in one session occurred BEFORE that session's CC_START (leftover practice
            // data from the day before, in the same un-rotated file), and 0 occurred AFTER
            // CC_START in any of 4 real rounds checked. This is a content-only check (never
            // state/CcName-based) so it can't reintroduce the "suppress until CcName known"
            // regression already reverted once (docs/EVENTS.md) - a legitimate mid-round-start
            // session with no CC_START in the file at all had 80/80 real (non-blank) BallSleep
            // lines and is completely unaffected by this check.
            if (string.IsNullOrWhiteSpace(m.Groups["player"].Value))
                return null;

            return new BallSleepEvent
            {
                Timestamp = ts,
                SourceLine = line.RawLine,
                Hole = int.Parse(m.Groups["hole"].Value, CultureInfo.InvariantCulture),
                PlayerId = m.Groups["player"].Value,
                ShotCount = int.Parse(m.Groups["shotcount"].Value, CultureInfo.InvariantCulture),
                ShotDist = double.Parse(m.Groups["shotdist"].Value, CultureInfo.InvariantCulture),
                RemainDist = double.Parse(m.Groups["remaindist"].Value, CultureInfo.InvariantCulture),
                SurfaceType = m.Groups["surface"].Value,
                Carry = double.Parse(m.Groups["carry"].Value, CultureInfo.InvariantCulture),
                BallFlight = m.Groups["flight"].Value,
                X = double.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture),
                Y = double.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture),
                Z = double.Parse(m.Groups["z"].Value, CultureInfo.InvariantCulture)
            };
        }

        m = HoleStartRegex().Match(content);
        if (m.Success)
        {
            return new HoleStartEvent
            {
                Timestamp = ts,
                SourceLine = line.RawLine,
                Hole = int.Parse(m.Groups["hole"].Value, CultureInfo.InvariantCulture),
                Par = int.Parse(m.Groups["par"].Value, CultureInfo.InvariantCulture)
            };
        }

        m = CcSelectedRegex().Match(content);
        if (m.Success)
        {
            return new CcSelectedEvent
            {
                Timestamp = ts,
                SourceLine = line.RawLine,
                CcName = m.Groups["ccname"].Value.Trim(),
                CcId = m.Groups["ccid"].Value
            };
        }

        m = FsmTransitionRegex().Match(content);
        if (m.Success)
        {
            return new FsmTransitionEvent
            {
                Timestamp = ts,
                SourceLine = line.RawLine,
                Prev = m.Groups["prev"].Value,
                New = m.Groups["new"].Value
            };
        }

        m = HoleOutScoreRegex().Match(content);
        if (m.Success)
        {
            return new HoleOutScoreEvent
            {
                Timestamp = ts,
                SourceLine = line.RawLine,
                PlayerId = m.Groups["player"].Value,
                Score = m.Groups["score"].Value
            };
        }

        m = TeeBallPositionRegex().Match(content);
        if (m.Success)
        {
            return new TeeBallPositionEvent
            {
                Timestamp = ts,
                SourceLine = line.RawLine,
                Hole = int.Parse(m.Groups["hole"].Value, CultureInfo.InvariantCulture),
                PlayerId = m.Groups["player"].Value,
                X = double.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture),
                Y = double.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture),
                Z = double.Parse(m.Groups["z"].Value, CultureInfo.InvariantCulture)
            };
        }

        m = UserLoginRegex().Match(content);
        if (m.Success)
        {
            return new UserLoginEvent
            {
                Timestamp = ts,
                SourceLine = line.RawLine,
                UserCode = m.Groups["usercode"].Value,
                UserId = m.Groups["userid"].Value,
                NickName = m.Groups["nickname"].Value
            };
        }

        return null;
    }
}
