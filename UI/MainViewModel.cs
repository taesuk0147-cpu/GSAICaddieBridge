using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using GSAICaddieBridge.Export;
using GSAICaddieBridge.Logging;
using GSAICaddieBridge.Models;
using GSAICaddieBridge.Watching;
using Microsoft.Win32;

namespace GSAICaddieBridge.UI;

public enum OperatingMode { Live, Replay }

/// <summary>The MainWindow's view model: owns UI-facing state and wires user actions (file
/// select, start/stop, mode/speed selection) to a BridgePipeline instance.</summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const int MaxTimelineEntries = 300;
    private const int MaxRawLogLines = 400;
    private const int MaxAllPackets = 5000;

    private readonly ConcurrentQueue<string> _rawLineBuffer = new();
    private readonly DispatcherTimer _rawLogFlushTimer;

    private BridgePipeline? _pipeline;
    private SynchronizedReplayGroup? _syncGroup;

    /// <summary>One or more files per category (2026-09-04 - see
    /// docs/PROJECT_HANDOFF.md section 13). REPLAY merges every file across all categories onto
    /// one shared real-timestamp clock via SynchronizedReplayGroup, regardless of how many files
    /// were picked - a single client_log file with nothing else behaves exactly as before.</summary>
    private List<string> _clientLogPaths = new();
    private List<string> _interfaceDllLogPaths = new();
    private List<string> _sensorLogPaths = new();
    private bool _isMonitoring;
    private OperatingMode _mode = OperatingMode.Live;
    private double _replaySpeed = 1.0;
    private bool _isPaused;
    private DateTime? _lastLogReceivedTime;
    private long _totalLinesReceived;
    private TimelineEntry? _selectedTimelineEntry;
    private GsPacket? _selectedPacket;

    public RoundContextViewModel CurrentContext { get; } = new();
    public AiContextViewModel AiContext { get; } = new();
    public ObservableCollection<TimelineEntry> Timeline { get; } = new();
    public ObservableCollection<string> RawLogLines { get; } = new();

    /// <summary>Every packet built this session, in the exact order they were generated - the
    /// full log, separate from the Timeline's capped/curated view, so nothing generated is ever
    /// hidden.</summary>
    public ObservableCollection<GsPacket> AllPackets { get; } = new();

    public RelayCommand SelectClientLogCommand { get; }
    public RelayCommand SelectInterfaceDllLogCommand { get; }
    public RelayCommand SelectSensorLogCommand { get; }
    public RelayCommand SelectSessionFolderCommand { get; }
    public RelayCommand StartCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand SetLiveModeCommand { get; }
    public RelayCommand SetReplayModeCommand { get; }
    public RelayCommand SetSpeedCommand { get; }
    public RelayCommand PauseResumeCommand { get; }
    public RelayCommand CopyJsonCommand { get; }
    public RelayCommand CopyAllPacketsCommand { get; }

    /// <summary>Display text for the selected client_log file(s) - drives all 8 AI-facing events
    /// plus SHOT_IN_PROGRESS. Multiple files (e.g. a whole day's rotations) are each their own
    /// separate round/session.</summary>
    public string? ClientLogPath => DisplayPathsFor(_clientLogPaths);

    /// <summary>Display text for the selected interfacedll_log file(s) - optional, see
    /// docs/PROJECT_HANDOFF.md section 11/13. Feeds SENSOR_IMPACT (interfacedll_log's half of the
    /// correlation) into the Timeline only, never the AI packet.</summary>
    public string? InterfaceDllLogPath => DisplayPathsFor(_interfaceDllLogPaths);

    /// <summary>Display text for the selected sensor_log file(s) - optional, see
    /// docs/PROJECT_HANDOFF.md section 11/13. Feeds SENSOR_IMPACT (sensor_log's half of the
    /// correlation) into the Timeline only, never the AI packet.</summary>
    public string? SensorLogPath => DisplayPathsFor(_sensorLogPaths);

    private static string? DisplayPathsFor(IReadOnlyList<string> paths) => paths.Count switch
    {
        0 => null,
        1 => paths[0],
        _ => $"{Path.GetFileName(paths[0])} 외 {paths.Count - 1}개"
    };

    private void SetClientLogPaths(IEnumerable<string> paths)
    {
        _clientLogPaths = paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        OnPropertyChanged(nameof(ClientLogPath));
        RefreshCommandStates();
    }

    private void SetInterfaceDllLogPaths(IEnumerable<string> paths)
    {
        _interfaceDllLogPaths = paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        OnPropertyChanged(nameof(InterfaceDllLogPath));
    }

    private void SetSensorLogPaths(IEnumerable<string> paths)
    {
        _sensorLogPaths = paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        OnPropertyChanged(nameof(SensorLogPath));
    }

    public bool IsMonitoring
    {
        get => _isMonitoring;
        private set
        {
            if (SetField(ref _isMonitoring, value))
            {
                OnPropertyChanged(nameof(MonitoringStatusText));
                OnPropertyChanged(nameof(MonitoringBrush));
                RefreshCommandStates();
            }
        }
    }

    public OperatingMode Mode
    {
        get => _mode;
        private set
        {
            if (SetField(ref _mode, value))
            {
                OnPropertyChanged(nameof(IsLiveMode));
                OnPropertyChanged(nameof(IsReplayMode));
            }
        }
    }

    public bool IsLiveMode => Mode == OperatingMode.Live;
    public bool IsReplayMode => Mode == OperatingMode.Replay;

    public double ReplaySpeed
    {
        get => _replaySpeed;
        private set
        {
            if (SetField(ref _replaySpeed, value) && _syncGroup is not null)
                _syncGroup.SpeedMultiplier = value;
        }
    }

    public bool IsPaused
    {
        get => _isPaused;
        private set
        {
            if (SetField(ref _isPaused, value))
                OnPropertyChanged(nameof(PauseResumeLabel));
        }
    }

    public string PauseResumeLabel => IsPaused ? "Resume" : "Pause";

    public DateTime? LastLogReceivedTime
    {
        get => _lastLogReceivedTime;
        private set => SetField(ref _lastLogReceivedTime, value);
    }

    public long TotalLinesReceived
    {
        get => _totalLinesReceived;
        private set => SetField(ref _totalLinesReceived, value);
    }

    public string MonitoringStatusText => IsMonitoring ? "● Monitoring" : "● Idle";

    public Brush MonitoringBrush => IsMonitoring
        ? new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E))
        : new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF));

    public TimelineEntry? SelectedTimelineEntry
    {
        get => _selectedTimelineEntry;
        set
        {
            if (SetField(ref _selectedTimelineEntry, value))
            {
                OnPropertyChanged(nameof(SelectedSourceLog));
                OnPropertyChanged(nameof(SelectedPacketJson));
            }
        }
    }

    public string SelectedSourceLog => SelectedTimelineEntry is null
        ? string.Empty
        : string.Join(Environment.NewLine, SelectedTimelineEntry.SourceLines);

    /// <summary>The exact wire packet the selected Timeline row produced - lets every event be
    /// inspected "순차적으로" (in sequence) by browsing the Timeline, not just the latest SHOT_READY.
    /// Null (not empty) when the row has no packet, so the XAML NullToVisibilityConverter hides
    /// the panel the same way it does for SelectedTimelineEntry itself.</summary>
    public string? SelectedPacketJson => SelectedTimelineEntry?.PacketJson;

    /// <summary>Selection within the full "All Packets" log (separate from the Timeline
    /// selection above) - lets every packet ever generated this session be inspected, not just
    /// the curated/capped Timeline view.</summary>
    public GsPacket? SelectedPacket
    {
        get => _selectedPacket;
        set
        {
            if (SetField(ref _selectedPacket, value))
                OnPropertyChanged(nameof(SelectedPacketFullJson));
        }
    }

    public string? SelectedPacketFullJson => SelectedPacket is null ? null : GsPacketBuilder.ToJson(SelectedPacket);

    public MainViewModel()
    {
        SelectClientLogCommand = new RelayCommand(_ => SelectClientLog());
        SelectInterfaceDllLogCommand = new RelayCommand(_ => SelectInterfaceDllLog());
        SelectSensorLogCommand = new RelayCommand(_ => SelectSensorLog());
        SelectSessionFolderCommand = new RelayCommand(_ => SelectSessionFolder());
        StartCommand = new RelayCommand(_ => Start(), _ => !IsMonitoring && !string.IsNullOrEmpty(ClientLogPath));
        StopCommand = new RelayCommand(_ => Stop(), _ => IsMonitoring);
        SetLiveModeCommand = new RelayCommand(_ => Mode = OperatingMode.Live, _ => !IsMonitoring);
        SetReplayModeCommand = new RelayCommand(_ => Mode = OperatingMode.Replay, _ => !IsMonitoring);
        SetSpeedCommand = new RelayCommand(p => ReplaySpeed = double.Parse((string)p!, CultureInfo.InvariantCulture));
        PauseResumeCommand = new RelayCommand(_ => TogglePause(), _ => IsMonitoring && IsReplayMode);
        CopyJsonCommand = new RelayCommand(_ => CopyJson(), _ => AiContext.HasData);
        CopyAllPacketsCommand = new RelayCommand(_ => CopyAllPackets(), _ => AllPackets.Count > 0);

        _rawLogFlushTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _rawLogFlushTimer.Tick += (_, _) => FlushRawLogBuffer();
    }

    private void RefreshCommandStates()
    {
        StartCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        SetLiveModeCommand.RaiseCanExecuteChanged();
        SetReplayModeCommand.RaiseCanExecuteChanged();
        PauseResumeCommand.RaiseCanExecuteChanged();
    }

    private void SelectClientLog()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Client Log 파일 선택 (캐디 이벤트를 판단하는 로그) - 여러 개(하루치 로테이션) 선택 가능",
            Filter = "Log files (*.log;*.txt)|*.log;*.txt|All files (*.*)|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() == true)
            SetClientLogPaths(dialog.FileNames);
    }

    private void SelectInterfaceDllLog()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Interface DLL Log 파일 선택 (선택 사항 - SENSOR_IMPACT 내부 모니터링용, 여러 개 선택 가능)",
            Filter = "Log files (*.log;*.txt)|*.log;*.txt|All files (*.*)|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() == true)
            SetInterfaceDllLogPaths(dialog.FileNames);
    }

    private void SelectSensorLog()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Sensor Log 파일 선택 (선택 사항 - SENSOR_IMPACT 내부 모니터링용, 여러 개/로테이션 전체 선택 가능)",
            Filter = "Log files (*.log;*.txt)|*.log;*.txt|All files (*.*)|*.*",
            Multiselect = true
        };
        if (dialog.ShowDialog() == true)
            SetSensorLogPaths(dialog.FileNames);
    }

    /// <summary>Auto-fills all 3 categories from the user's own convention:
    /// &lt;folder&gt;/{client_log,interfacedll_log,sensor_log}/*.log - picks EVERY *.log file in
    /// each subfolder (not just the first), so pointing this at a whole day's raw log dump (e.g.
    /// client_log with several rounds, sensor_log with many rotations) uses all of it - see
    /// docs/PROJECT_HANDOFF.md section 13. client_log subfolder is required; the other two are
    /// left empty if their subfolder is missing/empty.</summary>
    private void SelectSessionFolder()
    {
        var dialog = new OpenFolderDialog { Title = "세션 폴더 선택 (client_log/interfacedll_log/sensor_log 하위 폴더 - 폴더당 파일 전체 사용)" };
        if (dialog.ShowDialog() != true)
            return;

        var root = dialog.FolderName;
        var clientFiles = FindLogFiles(Path.Combine(root, "client_log"));
        if (clientFiles.Count > 0)
            SetClientLogPaths(clientFiles);
        SetInterfaceDllLogPaths(FindLogFiles(Path.Combine(root, "interfacedll_log")));
        SetSensorLogPaths(FindLogFiles(Path.Combine(root, "sensor_log")));
    }

    private static List<string> FindLogFiles(string directory)
    {
        if (!Directory.Exists(directory))
            return new List<string>();
        return Directory.EnumerateFiles(directory, "*.log").ToList();
    }

    private void Start()
    {
        if (_clientLogPaths.Count == 0)
            return;

        _pipeline?.Dispose();
        _syncGroup = null;
        _pipeline = new BridgePipeline();
        _pipeline.RawLineReceived += OnRawLine;
        _pipeline.CaddieEventDetected += e => Application.Current.Dispatcher.Invoke(() => OnCaddieEvent(e));
        _pipeline.ErrorOccurred += msg => Application.Current.Dispatcher.Invoke(() => AddTimeline("ERROR", msg, TimelineLevel.Error));
        _pipeline.SourceCompleted += () => Application.Current.Dispatcher.Invoke(() =>
        {
            AddTimeline("REPLAY", "재생 완료", TimelineLevel.Info);
            Stop();
        });

        if (Mode == OperatingMode.Replay)
        {
            // Always via SynchronizedReplayGroup, regardless of file count - a lone client_log
            // file with nothing else behaves exactly like the old single-file path did (the
            // group just merges one category). See docs/PROJECT_HANDOFF.md section 13 for why
            // this replaced the old "3-file merge only if aux logs are present, else plain
            // ReplayLogReader" branch.
            var group = new SynchronizedReplayGroup(_clientLogPaths, _interfaceDllLogPaths, _sensorLogPaths)
            {
                SpeedMultiplier = ReplaySpeed
            };
            _syncGroup = group;
            _pipeline.SetInterfaceDllAnchorDate(group.InterfaceDllAnchorDate);
            _pipeline.AttachClient(group.CreateClientSource());
            if (group.CreateInterfaceDllSource() is { } ifdll)
                _pipeline.AttachInterfaceDll(ifdll);
            if (group.CreateSensorSource() is { } sensor)
                _pipeline.AttachSensor(sensor);
            _pipeline.StartAttachedSources();
        }
        else
        {
            // LIVE tails ONE actively-growing file per category - multi-file selection only
            // makes sense for REPLAY (reviewing a whole day's rotated history). If several files
            // were picked, use the last one (alphabetically latest, i.e. the most recent
            // rotation - most likely to still be the active/open file).
            var clientSource = new LiveLogTailReader(_clientLogPaths[^1]);
            _pipeline.AttachClient(clientSource);
            if (_interfaceDllLogPaths.Count > 0)
            {
                _pipeline.SetInterfaceDllAnchorDate(DateTime.Today);
                var ifdllSource = new LiveLogTailReader(_interfaceDllLogPaths[^1]);
                _pipeline.AttachInterfaceDll(ifdllSource);
            }
            if (_sensorLogPaths.Count > 0)
            {
                var sensorSource = new LiveLogTailReader(_sensorLogPaths[^1]);
                _pipeline.AttachSensor(sensorSource);
            }
            _pipeline.StartAttachedSources();
        }

        IsPaused = false;
        TotalLinesReceived = 0;
        Timeline.Clear();
        RawLogLines.Clear();
        AllPackets.Clear();
        _rawLogFlushTimer.Start();
        IsMonitoring = true;

        var modeLabel = Mode == OperatingMode.Replay ? "REPLAY" : "LIVE";
        AddTimeline("MONITOR", $"모니터링 시작 ({modeLabel})", TimelineLevel.Info);
        BridgeLogger.Instance.Info("Monitor", $"Started mode={modeLabel} client={ClientLogPath}");
    }

    private void Stop()
    {
        if (!IsMonitoring)
            return;

        _rawLogFlushTimer.Stop();
        FlushRawLogBuffer();
        _pipeline?.Dispose();
        _pipeline = null;
        _syncGroup = null;
        IsMonitoring = false;
        AddTimeline("MONITOR", "모니터링 중지", TimelineLevel.Info);
        BridgeLogger.Instance.Info("Monitor", "Stopped");
    }

    private void TogglePause()
    {
        if (_syncGroup is null)
            return;

        var pausing = !_syncGroup.IsPaused;
        if (pausing) _syncGroup.Pause(); else _syncGroup.Resume();
        IsPaused = pausing;
    }

    private void CopyJson()
    {
        if (!string.IsNullOrEmpty(AiContext.JsonText))
            Clipboard.SetText(AiContext.JsonText);
    }

    private void CopyAllPackets()
    {
        if (AllPackets.Count == 0)
            return;
        var text = string.Join(Environment.NewLine + Environment.NewLine, AllPackets.Select(GsPacketBuilder.ToJson));
        Clipboard.SetText(text);
    }

    private void AddPacket(GsPacket? packet)
    {
        if (packet is null)
            return;
        AllPackets.Add(packet);
        while (AllPackets.Count > MaxAllPackets)
            AllPackets.RemoveAt(0);
        CopyAllPacketsCommand.RaiseCanExecuteChanged();
    }

    private void OnRawLine(string line)
    {
        Interlocked.Increment(ref _totalLinesReceived);
        _rawLineBuffer.Enqueue(line);
        while (_rawLineBuffer.Count > MaxRawLogLines && _rawLineBuffer.TryDequeue(out _)) { }
    }

    private void FlushRawLogBuffer()
    {
        var snapshot = _rawLineBuffer.ToArray();
        RawLogLines.Clear();
        foreach (var line in snapshot)
            RawLogLines.Add(line);

        LastLogReceivedTime = DateTime.Now;
        OnPropertyChanged(nameof(TotalLinesReceived));
    }

    private void OnCaddieEvent(CaddieEvent e)
    {
        var pipeline = _pipeline;
        if (pipeline is null)
            return;

        CurrentContext.Update(pipeline.StateManager.Current);
        AddPacket(e.Packet);

        switch (e.Type)
        {
            case CaddieEventType.ROUND_START:
                AddTimeline("ROUND_START", "감지", TimelineLevel.ContextUpdate, e.SourceLines, e.Packet);
                break;
            case CaddieEventType.ROUND_END:
                AddTimeline("ROUND_END", "감지", TimelineLevel.ContextUpdate, e.SourceLines, e.Packet);
                break;
            case CaddieEventType.CC_START:
                AddTimeline("CC_START", "감지", TimelineLevel.ContextUpdate, e.SourceLines, e.Packet);
                break;
            case CaddieEventType.HOLE_START:
                AddTimeline("HOLE_START", "감지", TimelineLevel.ContextUpdate, e.SourceLines, e.Packet);
                break;
            case CaddieEventType.BALL_SLEEP:
                AddTimeline("SHOT_RESULT", "감지", TimelineLevel.ContextUpdate, e.SourceLines, e.Packet);
                AddTimeline("CONTEXT", "업데이트", TimelineLevel.ContextUpdate, e.SourceLines);
                AddTimeline("CALCULATING", "종료 (결과 수신)", TimelineLevel.ContextUpdate, e.SourceLines);
                break;
            case CaddieEventType.SHOT_READY:
                AddTimeline("SHOT_READY", "감지", TimelineLevel.ShotReady, e.SourceLines, e.Packet);
                if (e.Packet is not null)
                {
                    AiContext.Update(e.Packet);
                    AddTimeline("AI_CONTEXT", "생성", TimelineLevel.ShotReady, e.SourceLines);
                    AddTimeline("JSON", "생성 완료", TimelineLevel.ShotReady, e.SourceLines, e.Packet);
                }
                break;
            case CaddieEventType.HOLE_END:
                AddTimeline("HOLE_END", "감지", TimelineLevel.ContextUpdate, e.SourceLines, e.Packet);
                break;
            case CaddieEventType.SHOT_IN_PROGRESS:
                AddTimeline("CALCULATING", "시작 (스윙 감지, 결과 대기 중)", TimelineLevel.Info, e.SourceLines);
                break;
            case CaddieEventType.PLAYER_LOGIN:
                AddTimeline("PLAYER_LOGIN", $"감지 ({pipeline.StateManager.Current.NickName}, {pipeline.StateManager.Current.UserId})", TimelineLevel.ContextUpdate, e.SourceLines, e.Packet);
                break;
            case CaddieEventType.SENSOR_IMPACT:
                AddTimeline("SENSOR_IMPACT", e.Note ?? "감지", TimelineLevel.Info, e.SourceLines);
                break;
        }
    }

    private void AddTimeline(string category, string message, TimelineLevel level, IReadOnlyList<string>? sourceLines = null, GsPacket? packet = null)
    {
        Timeline.Add(new TimelineEntry
        {
            Time = DateTime.Now,
            Category = category,
            Message = message,
            Level = level,
            SourceLines = sourceLines ?? Array.Empty<string>(),
            PacketJson = packet is null ? null : GsPacketBuilder.ToJson(packet)
        });

        while (Timeline.Count > MaxTimelineEntries)
            Timeline.RemoveAt(0);
    }

    public void Dispose()
    {
        _rawLogFlushTimer.Stop();
        _pipeline?.Dispose();
    }
}
