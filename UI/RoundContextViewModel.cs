using System.Globalization;
using GSAICaddieBridge.Models;

namespace GSAICaddieBridge.UI;

/// <summary>Display-ready mirror of RoundContext for Area 2 (Current Round Context) - the "Core"
/// fields the AI packet actually needs. Unknown values render as "-". Each field has a paired
/// "*Flash" flag that briefly turns true when the field's value changes, so a live test session
/// is easy to follow with the eye. Previous-shot ("Optional") fields are exposed here too but
/// intentionally have no flash - they matter less than the Core fields per the packet's own
/// prioritization. Future fields (hazards/OB/elevation/heading/club distance/miss pattern) have
/// no GS log source at all and are rendered as static "-" placeholders directly in XAML, not as
/// ViewModel properties - there is nothing that will ever change them in this version.</summary>
public sealed class RoundContextViewModel : ObservableObject
{
    private const string Placeholder = "-";
    private static readonly TimeSpan FlashDuration = TimeSpan.FromMilliseconds(700);

    private string _user = Placeholder;
    private string _ccId = Placeholder;
    private string _ccName = Placeholder;
    private string _hole = Placeholder;
    private string _par = Placeholder;
    private string _shotNo = Placeholder;
    private string _ready = Placeholder;
    private string _remainDistance = Placeholder;
    private string _lie = Placeholder;
    private string _ballPosition = Placeholder;
    private string _pinPosition = Placeholder;
    private string _previousShotDistance = Placeholder;
    private string _previousCarry = Placeholder;
    private string _previousBallFlight = Placeholder;
    private string _previousResult = Placeholder;
    private bool _isCalculating;

    public string User { get => _user; private set => SetField(ref _user, value); }
    public string CcId { get => _ccId; private set => SetField(ref _ccId, value); }
    public string CcName { get => _ccName; private set => SetField(ref _ccName, value); }
    public string Hole { get => _hole; private set => SetField(ref _hole, value); }
    public string Par { get => _par; private set => SetField(ref _par, value); }
    public string ShotNo { get => _shotNo; private set => SetField(ref _shotNo, value); }
    public string Ready { get => _ready; private set => SetField(ref _ready, value); }
    public string RemainDistance { get => _remainDistance; private set => SetField(ref _remainDistance, value); }
    public string Lie { get => _lie; private set => SetField(ref _lie, value); }
    public string BallPosition { get => _ballPosition; private set => SetField(ref _ballPosition, value); }
    public string PinPosition { get => _pinPosition; private set => SetField(ref _pinPosition, value); }

    public string PreviousShotDistance { get => _previousShotDistance; private set => SetField(ref _previousShotDistance, value); }
    public string PreviousCarry { get => _previousCarry; private set => SetField(ref _previousCarry, value); }
    public string PreviousBallFlight { get => _previousBallFlight; private set => SetField(ref _previousBallFlight, value); }
    public string PreviousResult { get => _previousResult; private set => SetField(ref _previousResult, value); }

    /// <summary>True from swing-start (client_log ShotState transition) until BALL_SLEEP lands
    /// the result - the confirmed 6-10s ball-flight simulation delay.</summary>
    public bool IsCalculating { get => _isCalculating; private set => SetField(ref _isCalculating, value); }

    private bool _ccFlash, _holeFlash, _parFlash, _shotNoFlash, _readyFlash, _remainDistanceFlash, _lieFlash, _ballPositionFlash;
    public bool CcFlash { get => _ccFlash; private set => SetField(ref _ccFlash, value); }
    public bool HoleFlash { get => _holeFlash; private set => SetField(ref _holeFlash, value); }
    public bool ParFlash { get => _parFlash; private set => SetField(ref _parFlash, value); }
    public bool ShotNoFlash { get => _shotNoFlash; private set => SetField(ref _shotNoFlash, value); }
    public bool ReadyFlash { get => _readyFlash; private set => SetField(ref _readyFlash, value); }
    public bool RemainDistanceFlash { get => _remainDistanceFlash; private set => SetField(ref _remainDistanceFlash, value); }
    public bool LieFlash { get => _lieFlash; private set => SetField(ref _lieFlash, value); }
    public bool BallPositionFlash { get => _ballPositionFlash; private set => SetField(ref _ballPositionFlash, value); }

    public void Update(RoundContext state)
    {
        SetWithFlash(state.UserId ?? state.PlayerId ?? Placeholder, User, v => User = v, _ => { });
        SetWithFlash(state.CcId ?? Placeholder, CcId, v => CcId = v, f => CcFlash = f);
        SetWithFlash(state.CcName ?? Placeholder, CcName, v => CcName = v, _ => { });
        SetWithFlash(Fmt(state.CurrentHole), Hole, v => Hole = v, f => HoleFlash = f);
        SetWithFlash(Fmt(state.Par), Par, v => Par = v, f => ParFlash = f);
        SetWithFlash(state.CurrentHole is null ? Placeholder : state.CurrentShotNumber.ToString(CultureInfo.InvariantCulture), ShotNo, v => ShotNo = v, f => ShotNoFlash = f);
        SetWithFlash(state.ShotReady ? "TRUE" : "FALSE", Ready, v => Ready = v, f => ReadyFlash = f);
        SetWithFlash(FmtMeters(state.RemainDistance), RemainDistance, v => RemainDistance = v, f => RemainDistanceFlash = f);
        SetWithFlash(state.SurfaceType ?? Placeholder, Lie, v => Lie = v, f => LieFlash = f);
        SetWithFlash(FmtPosition(state.BallX, state.BallY, state.BallZ), BallPosition, v => BallPosition = v, f => BallPositionFlash = f);
        SetWithFlash(FmtPosition(state.PinX, state.PinY, state.PinZ), PinPosition, v => PinPosition = v, _ => { });

        SetWithFlash(FmtMeters(state.PreviousShotDistance), PreviousShotDistance, v => PreviousShotDistance = v, _ => { });
        SetWithFlash(FmtMeters(state.PreviousCarry), PreviousCarry, v => PreviousCarry = v, _ => { });
        SetWithFlash(state.PreviousBallFlight ?? Placeholder, PreviousBallFlight, v => PreviousBallFlight = v, _ => { });
        SetWithFlash(state.HoleOutScore ?? Placeholder, PreviousResult, v => PreviousResult = v, _ => { });

        IsCalculating = state.IsCalculating;
    }

    private void SetWithFlash(string newValue, string currentValue, Action<string> setter, Action<bool> setFlash)
    {
        if (newValue == currentValue)
            return;
        setter(newValue);
        _ = FlashAsync(setFlash);
    }

    private static async Task FlashAsync(Action<bool> setFlash)
    {
        setFlash(true);
        await Task.Delay(FlashDuration);
        setFlash(false);
    }

    private static string Fmt(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? Placeholder;

    private static string FmtMeters(double? value) => value is null ? Placeholder : $"{value.Value:0.00} m";

    private static string FmtPosition(double? x, double? y, double? z) =>
        x is null || y is null || z is null ? Placeholder : $"{x:0.000} / {y:0.000} / {z:0.000}";
}
