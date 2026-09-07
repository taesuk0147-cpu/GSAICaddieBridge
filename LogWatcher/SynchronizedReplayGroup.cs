using System.IO;
using System.Text.RegularExpressions;
using GSAICaddieBridge.Parsing;

namespace GSAICaddieBridge.Watching;

/// <summary>
/// REPLAY MODE engine for up to 3 log CATEGORIES at once (client_log required - one or more
/// files/rounds; interfacedll_log/sensor_log optional, each also one or more files/rotations).
/// 2026-09-04 reconstruction - see LogParser/InterfaceDllLogParser.cs remarks for why this isn't
/// the original code. 2026-09-04 (later the same day) extended from single-file-per-category to
/// multi-file, so a full day's worth of rotated logs can be merged and SENSOR_IMPACT correlation
/// isn't limited to whatever happens to overlap a single hand-picked file per category - see
/// docs/PROJECT_HANDOFF.md section 13.
///
/// Independent per-file pacing (like plain ReplayLogReader) does NOT preserve true cross-file
/// chronological order when one file's early activity precedes another's first line by hours -
/// interfacedll_log/sensor_log usually start recording earlier than a specific round's
/// client_log, and a day's client_log rotations are themselves separate, non-overlapping
/// sessions. This loads every file up front, tags every line with its real timestamp (each
/// category's own format - client_log's bare/non-prefixed lines and any line interfacedll_log/
/// sensor_log couldn't timestamp inherit the previous timestamped line's time so they're not
/// dropped), merges everything into one globally time-sorted sequence, and replays off ONE
/// shared clock. Because the final merge sorts by absolute timestamp, the ORDER the files
/// themselves are read in (which file first) does not matter for correctness - only each file's
/// own internal (top-to-bottom) line order does.
/// </summary>
public sealed partial class SynchronizedReplayGroup : IDisposable
{
    private static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FallbackDelay = TimeSpan.FromMilliseconds(4);

    [GeneratedRegex(@"(?<y>\d{4})_(?<m>\d{2})_(?<d>\d{2})")]
    private static partial Regex InterfaceDllFileNameDateRegex();

    private readonly IReadOnlyList<string> _clientPaths;
    private readonly IReadOnlyList<string> _interfaceDllPaths;
    private readonly IReadOnlyList<string> _sensorPaths;
    private CancellationTokenSource? _cts;
    private volatile bool _paused;

    public double SpeedMultiplier { get; set; } = 1.0;
    public bool IsPaused => _paused;

    public event Action<string>? ClientLineReceived;
    public event Action<string>? InterfaceDllLineReceived;
    public event Action<string>? SensorLineReceived;
    public event Action<string>? ErrorOccurred;
    public event Action? Completed;

    /// <summary>Anchor date resolved for the FIRST interfacedll_log file's time-only timestamps
    /// (in practice there is usually exactly one), exposed so BridgePipeline.SetInterfaceDllAnchorDate
    /// is given the exact same starting value this group's own merge used (see
    /// MainViewModel.Start) - BridgePipeline's own day-rollover detection takes over from there
    /// as merged lines stream through it.</summary>
    public DateTime InterfaceDllAnchorDate { get; }

    public SynchronizedReplayGroup(IReadOnlyList<string> clientPaths, IReadOnlyList<string> interfaceDllPaths, IReadOnlyList<string> sensorPaths)
    {
        if (clientPaths.Count == 0)
            throw new ArgumentException("At least one client_log file is required.", nameof(clientPaths));

        _clientPaths = clientPaths;
        _interfaceDllPaths = interfaceDllPaths;
        _sensorPaths = sensorPaths;
        InterfaceDllAnchorDate = ResolveInterfaceDllAnchorDate(clientPaths, interfaceDllPaths);
    }

    private static DateTime ResolveInterfaceDllAnchorDate(IReadOnlyList<string> clientPaths, IReadOnlyList<string> interfaceDllPaths)
    {
        if (interfaceDllPaths.Count > 0)
        {
            var m = InterfaceDllFileNameDateRegex().Match(Path.GetFileNameWithoutExtension(interfaceDllPaths[0]));
            if (m.Success)
            {
                return new DateTime(
                    int.Parse(m.Groups["y"].Value), int.Parse(m.Groups["m"].Value), int.Parse(m.Groups["d"].Value));
            }
        }

        foreach (var clientPath in clientPaths)
        {
            foreach (var line in File.ReadLines(clientPath))
            {
                var ts = GsLogLineParser.Parse(line).Timestamp;
                if (ts is not null)
                    return ts.Value.Date;
            }
        }

        return DateTime.Today;
    }

    /// <summary>Client source - Start()/Stop()/Dispose() on THIS one drive the whole group; the
    /// interfacedll/sensor sources below only relay events.</summary>
    public ILogSource CreateClientSource() => new MemberSource(this, Origin.Client, ownsLifecycle: true);

    public ILogSource? CreateInterfaceDllSource() =>
        _interfaceDllPaths.Count == 0 ? null : new MemberSource(this, Origin.InterfaceDll, ownsLifecycle: false);

    public ILogSource? CreateSensorSource() =>
        _sensorPaths.Count == 0 ? null : new MemberSource(this, Origin.Sensor, ownsLifecycle: false);

    private void Start()
    {
        _paused = false;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => RunAsync(_cts.Token));
    }

    private void Stop() => _cts?.Cancel();
    public void Pause() => _paused = true;
    public void Resume() => _paused = false;
    public void Dispose() => Stop();

    private enum Origin { Client, InterfaceDll, Sensor }
    private sealed record MergedLine(DateTime Timestamp, Origin Origin, string Text);

    private async Task RunAsync(CancellationToken token)
    {
        List<MergedLine> merged;
        try
        {
            merged = LoadAndMerge();
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke(ex.Message);
            return;
        }

        DateTime? previousTs = null;
        try
        {
            foreach (var line in merged)
            {
                if (token.IsCancellationRequested)
                    return;

                while (_paused)
                {
                    if (token.IsCancellationRequested)
                        return;
                    await Task.Delay(50, token);
                }

                var delay = FallbackDelay;
                if (previousTs is not null)
                {
                    var gap = line.Timestamp - previousTs.Value;
                    delay = gap <= TimeSpan.Zero ? TimeSpan.Zero : gap > MaxGap ? MaxGap : gap;
                }
                previousTs = line.Timestamp;

                var speed = SpeedMultiplier <= 0 ? 1.0 : SpeedMultiplier;
                var scaledMs = delay.TotalMilliseconds / speed;
                if (scaledMs > 0)
                    await Task.Delay(TimeSpan.FromMilliseconds(scaledMs), token);

                switch (line.Origin)
                {
                    case Origin.Client: ClientLineReceived?.Invoke(line.Text); break;
                    case Origin.InterfaceDll: InterfaceDllLineReceived?.Invoke(line.Text); break;
                    case Origin.Sensor: SensorLineReceived?.Invoke(line.Text); break;
                }
            }

            Completed?.Invoke();
        }
        catch (TaskCanceledException)
        {
            // Stop() was called - not an error.
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke(ex.Message);
        }
    }

    private List<MergedLine> LoadAndMerge()
    {
        var all = new List<MergedLine>();

        // Each client_log file is its own separate round/session (different GameNo) - reset the
        // "last known timestamp" fallback at each file boundary so a leading untimestamped line
        // in file N+1 can never inherit file N's last timestamp.
        foreach (var clientPath in _clientPaths)
        {
            DateTime? lastClientTs = null;
            foreach (var line in File.ReadLines(clientPath))
            {
                var ts = GsLogLineParser.Parse(line).Timestamp;
                if (ts is not null)
                    lastClientTs = ts;
                all.Add(new MergedLine(lastClientTs ?? DateTime.MinValue, Origin.Client, line));
            }
        }

        // Running anchor/rollover state carries ACROSS interfacedll_log files (there is usually
        // only one covering a whole day) - but a file whose own name carries a date resets the
        // anchor to that authoritative value first.
        var anchor = InterfaceDllAnchorDate;
        TimeSpan? lastTimeOfDay = null;
        foreach (var interfaceDllPath in _interfaceDllPaths)
        {
            var fileNameMatch = InterfaceDllFileNameDateRegex().Match(Path.GetFileNameWithoutExtension(interfaceDllPath));
            if (fileNameMatch.Success)
            {
                anchor = new DateTime(
                    int.Parse(fileNameMatch.Groups["y"].Value), int.Parse(fileNameMatch.Groups["m"].Value), int.Parse(fileNameMatch.Groups["d"].Value));
                lastTimeOfDay = null;
            }

            foreach (var line in File.ReadLines(interfaceDllPath))
            {
                var timeOfDay = InterfaceDllLogParser.TryGetTimeOfDay(line);
                if (timeOfDay is not null)
                {
                    // Midnight rollover: time-of-day dropping sharply means the calendar day advanced.
                    if (lastTimeOfDay is not null && timeOfDay.Value < lastTimeOfDay.Value - TimeSpan.FromHours(1))
                        anchor = anchor.AddDays(1);
                    lastTimeOfDay = timeOfDay;
                }

                var ts = timeOfDay is null ? (DateTime?)null : anchor.Date + timeOfDay.Value;
                all.Add(new MergedLine(ts ?? DateTime.MinValue, Origin.InterfaceDll, line));
            }
        }

        // sensor_log lines always carry a full date, so no anchor/rollover tracking is needed -
        // each file's fallback-for-untimestamped-lines still resets per file, same reasoning as
        // client_log above.
        foreach (var sensorPath in _sensorPaths)
        {
            DateTime? lastSensorTs = null;
            foreach (var line in File.ReadLines(sensorPath))
            {
                var ts = SensorLogParser.TryGetTimestamp(line);
                if (ts is not null)
                    lastSensorTs = ts;
                all.Add(new MergedLine(lastSensorTs ?? DateTime.MinValue, Origin.Sensor, line));
            }
        }

        // OrderBy is a stable sort - lines that share a timestamp (or the DateTime.MinValue
        // placeholder before any timestamped line has appeared yet in that file) keep their
        // original read order. This is also what makes file READ order irrelevant to
        // correctness - only each file's own internal line order matters.
        return all.OrderBy(l => l.Timestamp).ToList();
    }

    private sealed class MemberSource : ILogSource, IReplayCompletionSource
    {
        private readonly SynchronizedReplayGroup _group;
        private readonly bool _ownsLifecycle;

        public event Action<string>? LineReceived;
        public event Action<string>? ErrorOccurred;
        public event Action? Completed;

        public MemberSource(SynchronizedReplayGroup group, Origin origin, bool ownsLifecycle)
        {
            _group = group;
            _ownsLifecycle = ownsLifecycle;

            switch (origin)
            {
                case Origin.Client:
                    group.ClientLineReceived += OnLine;
                    break;
                case Origin.InterfaceDll:
                    group.InterfaceDllLineReceived += OnLine;
                    break;
                case Origin.Sensor:
                    group.SensorLineReceived += OnLine;
                    break;
            }

            group.ErrorOccurred += OnError;
            group.Completed += OnCompleted;
        }

        private void OnLine(string line) => LineReceived?.Invoke(line);
        private void OnError(string message) => ErrorOccurred?.Invoke(message);
        private void OnCompleted() => Completed?.Invoke();

        public void Start()
        {
            if (_ownsLifecycle)
                _group.Start();
        }

        public void Stop()
        {
            if (_ownsLifecycle)
                _group.Stop();
        }

        public void Dispose()
        {
            if (_ownsLifecycle)
                _group.Dispose();
        }
    }
}
