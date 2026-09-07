using GSAICaddieBridge.Detection;
using GSAICaddieBridge.Export;
using GSAICaddieBridge.Logging;
using GSAICaddieBridge.Models;
using GSAICaddieBridge.Parsing;
using GSAICaddieBridge.RoundState;
using GSAICaddieBridge.Watching;

namespace GSAICaddieBridge;

/// <summary>
/// Composition root wiring the pipeline:
///   GS Log (client_log, required) -> LogWatcher -> LogParser -> EventDetector -> RoundStateManager
///          -> GsPacketBuilder -> UI
///   interfacedll_log / sensor_log (both optional) -> LogWatcher -> aux LogParser -> EventDetector
///          (SENSOR_IMPACT only - internal monitoring, never touches RoundStateManager or the AI
///          packet; see Models/CaddieEvent.cs and JsonExporter/GsPacketBuilder.cs)
///
/// client_log alone is the only source the AI Caddie Context Packet v1.0 needs (2026-09-04
/// redesign) - the two aux logs were added back on top of that, 2026-09-04, at the user's request
/// (see docs/PROJECT_HANDOFF.md section 11). Because they're optional, LIVE mode can once again
/// have up to 3 independent polling tasks (LiveLogTailReader per attached source) calling into
/// this pipeline concurrently, so _stateLock is back too - scoped tightly around
/// parse+detect+packet-build only, released *before* raising CaddieEventDetected (MainViewModel's
/// handler does a blocking Dispatcher.Invoke; holding the lock across that would stall the other
/// pollers). REPLAY has no such risk when SynchronizedReplayGroup is used (one shared clock, one
/// thread by design) but the lock is harmless there either way.
///
/// One instance is created per monitoring session (Live or Replay) so state never leaks between
/// an old file/session and a new one. Every step that can throw is guarded so a single malformed
/// or unexpected log line can never bring the whole Bridge down.
/// </summary>
public sealed class BridgePipeline : IDisposable
{
    private const int SourceLineBufferSize = 8;

    private readonly object _stateLock = new();
    private readonly RoundStateManager _stateManager = new();
    private readonly CaddieEventDetector _detector;
    private readonly List<string> _recentRawLines = new();

    private ILogSource? _clientSource;
    private ILogSource? _interfaceDllSource;
    private ILogSource? _sensorSource;

    /// <summary>LIVE mode default (matches the removed original's behavior): interfacedll_log's
    /// time-only lines are anchored to "today" unless REPLAY overrides it via
    /// SetInterfaceDllAnchorDate before Start() - see MainViewModel.Start.</summary>
    private DateTime _interfaceDllAnchorDate = DateTime.Today;
    private TimeSpan? _lastInterfaceDllTimeOfDay;

    public event Action<string>? RawLineReceived;
    public event Action<CaddieEvent>? CaddieEventDetected;
    public event Action<string>? ErrorOccurred;
    public event Action? SourceCompleted;

    public RoundStateManager StateManager => _stateManager;

    public BridgePipeline()
    {
        _detector = new CaddieEventDetector(_stateManager);
    }

    public void SetInterfaceDllAnchorDate(DateTime date)
    {
        _interfaceDllAnchorDate = date.Date;
        _lastInterfaceDllTimeOfDay = null;
    }

    public void AttachClient(ILogSource source)
    {
        DetachClient();
        _clientSource = source;
        source.LineReceived += OnClientLine;
        source.ErrorOccurred += OnSourceError;
        if (source is IReplayCompletionSource replay)
            replay.Completed += () => SourceCompleted?.Invoke();
    }

    public void AttachInterfaceDll(ILogSource source)
    {
        DetachInterfaceDll();
        _interfaceDllSource = source;
        source.LineReceived += OnInterfaceDllLine;
        source.ErrorOccurred += OnSourceError;
    }

    public void AttachSensor(ILogSource source)
    {
        DetachSensor();
        _sensorSource = source;
        source.LineReceived += OnSensorLine;
        source.ErrorOccurred += OnSourceError;
    }

    /// <summary>Starts every currently-attached source. Safe to call unconditionally after
    /// Attach* calls regardless of how many/which sources were attached - for a
    /// SynchronizedReplayGroup, only the client source's Start() actually does anything (it owns
    /// the shared clock); the aux sources' Start() are harmless no-ops in that case.</summary>
    public void StartAttachedSources()
    {
        _clientSource?.Start();
        _interfaceDllSource?.Start();
        _sensorSource?.Start();
    }

    public void DetachAll()
    {
        DetachClient();
        DetachInterfaceDll();
        DetachSensor();
    }

    private void DetachClient()
    {
        if (_clientSource is null)
            return;
        _clientSource.LineReceived -= OnClientLine;
        _clientSource.ErrorOccurred -= OnSourceError;
        _clientSource.Stop();
        _clientSource.Dispose();
        _clientSource = null;
    }

    private void DetachInterfaceDll()
    {
        if (_interfaceDllSource is null)
            return;
        _interfaceDllSource.LineReceived -= OnInterfaceDllLine;
        _interfaceDllSource.ErrorOccurred -= OnSourceError;
        _interfaceDllSource.Stop();
        _interfaceDllSource.Dispose();
        _interfaceDllSource = null;
    }

    private void DetachSensor()
    {
        if (_sensorSource is null)
            return;
        _sensorSource.LineReceived -= OnSensorLine;
        _sensorSource.ErrorOccurred -= OnSourceError;
        _sensorSource.Stop();
        _sensorSource.Dispose();
        _sensorSource = null;
    }

    private void OnSourceError(string message)
    {
        BridgeLogger.Instance.Error("LogSource", message);
        ErrorOccurred?.Invoke(message);
    }

    private void OnClientLine(string rawLine)
    {
        RawLineReceived?.Invoke(rawLine);

        lock (_stateLock)
        {
            _recentRawLines.Add(rawLine);
            if (_recentRawLines.Count > SourceLineBufferSize)
                _recentRawLines.RemoveAt(0);
        }

        GsRawLine parsed;
        try
        {
            parsed = GsLogLineParser.Parse(rawLine);
        }
        catch (Exception ex)
        {
            OnSourceError($"Line parse error: {ex.Message}");
            return;
        }

        if (!parsed.HasStandardPrefix)
            return;

        GsDomainEvent? domainEvent;
        try
        {
            domainEvent = GsEventParser.Parse(parsed);
        }
        catch (Exception ex)
        {
            OnSourceError($"Event parse error: {ex.Message}");
            return;
        }

        if (domainEvent is null)
            return;

        ProcessDomainEvent(domainEvent, new List<string>(_recentRawLines));
    }

    private void OnInterfaceDllLine(string rawLine)
    {
        var timeOfDay = InterfaceDllLogParser.TryGetTimeOfDay(rawLine);
        if (timeOfDay is not null)
        {
            lock (_stateLock)
            {
                // Midnight rollover during a long LIVE session: time-of-day dropping sharply
                // means the calendar day advanced. Not a concern for a single REPLAY pass, which
                // instead uses SynchronizedReplayGroup's own pre-resolved anchor.
                if (_lastInterfaceDllTimeOfDay is not null && timeOfDay.Value < _lastInterfaceDllTimeOfDay.Value - TimeSpan.FromHours(1))
                    _interfaceDllAnchorDate = _interfaceDllAnchorDate.AddDays(1);
                _lastInterfaceDllTimeOfDay = timeOfDay;
            }
        }

        GsDomainEvent? domainEvent;
        try
        {
            domainEvent = InterfaceDllLogParser.Parse(rawLine, _interfaceDllAnchorDate);
        }
        catch (Exception ex)
        {
            OnSourceError($"interfacedll_log parse error: {ex.Message}");
            return;
        }

        if (domainEvent is null)
            return;

        ProcessDomainEvent(domainEvent, new List<string> { rawLine });
    }

    private void OnSensorLine(string rawLine)
    {
        GsDomainEvent? domainEvent;
        try
        {
            domainEvent = SensorLogParser.Parse(rawLine);
        }
        catch (Exception ex)
        {
            OnSourceError($"sensor_log parse error: {ex.Message}");
            return;
        }

        if (domainEvent is null)
            return;

        ProcessDomainEvent(domainEvent, new List<string> { rawLine });
    }

    private void ProcessDomainEvent(GsDomainEvent domainEvent, IReadOnlyList<string> sourceSnapshot)
    {
        CaddieEvent? emitted;
        try
        {
            lock (_stateLock)
            {
                emitted = _detector.Process(domainEvent, sourceSnapshot);
                if (emitted is not null)
                    emitted.Packet = GsPacketBuilder.Build(emitted, _stateManager.Current);
            }
        }
        catch (Exception ex)
        {
            OnSourceError($"Detector error: {ex.Message}");
            emitted = null;
        }

        if (emitted is not null)
            CaddieEventDetected?.Invoke(emitted);
    }

    public void Dispose() => DetachAll();
}
