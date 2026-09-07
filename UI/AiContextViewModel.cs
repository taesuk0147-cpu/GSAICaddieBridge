using System.Globalization;
using GSAICaddieBridge.Export;
using GSAICaddieBridge.Models;

namespace GSAICaddieBridge.UI;

/// <summary>Area 4 (AI 전달 예정 데이터): the human-readable summary plus the raw JSON of the
/// most recent SHOT_READY GsPacket - the only packet meant to trigger AI caddie advice.</summary>
public sealed class AiContextViewModel : ObservableObject
{
    private const string Placeholder = "-";

    private string _eventType = Placeholder;
    private string _user = Placeholder;
    private string _ccName = Placeholder;
    private string _hole = Placeholder;
    private string _par = Placeholder;
    private string _shotNo = Placeholder;
    private string _ready = Placeholder;
    private string _distance = Placeholder;
    private string _lie = Placeholder;
    private string _ballX = Placeholder;
    private string _ballY = Placeholder;
    private string _ballZ = Placeholder;
    private string _jsonText = string.Empty;
    private bool _hasData;

    public string EventType { get => _eventType; private set => SetField(ref _eventType, value); }
    public string User { get => _user; private set => SetField(ref _user, value); }
    public string CcName { get => _ccName; private set => SetField(ref _ccName, value); }
    public string Hole { get => _hole; private set => SetField(ref _hole, value); }
    public string Par { get => _par; private set => SetField(ref _par, value); }
    public string ShotNo { get => _shotNo; private set => SetField(ref _shotNo, value); }
    public string Ready { get => _ready; private set => SetField(ref _ready, value); }
    public string Distance { get => _distance; private set => SetField(ref _distance, value); }
    public string Lie { get => _lie; private set => SetField(ref _lie, value); }
    public string BallX { get => _ballX; private set => SetField(ref _ballX, value); }
    public string BallY { get => _ballY; private set => SetField(ref _ballY, value); }
    public string BallZ { get => _ballZ; private set => SetField(ref _ballZ, value); }
    public string JsonText { get => _jsonText; private set => SetField(ref _jsonText, value); }
    public bool HasData { get => _hasData; private set => SetField(ref _hasData, value); }

    public void Update(GsPacket packet)
    {
        if (packet.Header.EventType != "SHOT_READY")
            return;

        HasData = true;
        EventType = packet.Header.EventType;
        User = packet.User.UserId ?? Placeholder;
        CcName = packet.CurrentPlay.CcName ?? Placeholder;
        Hole = packet.CurrentPlay.Hole?.ToString(CultureInfo.InvariantCulture) ?? Placeholder;
        Par = packet.CurrentPlay.Par?.ToString(CultureInfo.InvariantCulture) ?? Placeholder;
        ShotNo = packet.CurrentPlay.ShotNo?.ToString(CultureInfo.InvariantCulture) ?? Placeholder;
        Ready = packet.CurrentPlay.ShotReady ? "TRUE" : "FALSE";
        Distance = packet.CurrentPlay.RemainingDistance is null ? Placeholder : $"{packet.CurrentPlay.RemainingDistance.Value:0.00} m";
        Lie = packet.CurrentPlay.Lie ?? Placeholder;
        BallX = packet.Position.Ball.X?.ToString("0.000", CultureInfo.InvariantCulture) ?? Placeholder;
        BallY = packet.Position.Ball.Y?.ToString("0.000", CultureInfo.InvariantCulture) ?? Placeholder;
        BallZ = packet.Position.Ball.Z?.ToString("0.000", CultureInfo.InvariantCulture) ?? Placeholder;
        JsonText = GsPacketBuilder.ToJson(packet);
    }
}
