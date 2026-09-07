using System.IO;
using System.Text;

namespace GSAICaddieBridge.Watching;

/// <summary>
/// LIVE MODE reader. Polls the selected GS log file for newly appended bytes and never opens it
/// with an exclusive lock, so it can never block GS's own writer (spec section 3).
///
/// Starting position is byte 0: if the Bridge is launched after GS already wrote a chunk of the
/// round (starting "mid-log"), the first poll tick simply drains all of that existing content
/// through the normal pipeline at full speed before settling into live tailing - so state is
/// caught up instead of staying Unknown forever (verification item #1 in the spec).
///
/// Never re-reads bytes it has already delivered, and tolerates a log line that is only
/// partially flushed at the moment we poll (buffers it until the newline shows up).
/// </summary>
public sealed class LiveLogTailReader : ILogSource
{
    private readonly string _filePath;
    private readonly int _pollIntervalMs;
    private CancellationTokenSource? _cts;
    private long _position;
    private readonly StringBuilder _partialLine = new();

    public event Action<string>? LineReceived;
    public event Action<string>? ErrorOccurred;

    public LiveLogTailReader(string filePath, int pollIntervalMs = 200)
    {
        _filePath = filePath;
        _pollIntervalMs = pollIntervalMs;
    }

    public void Start()
    {
        _position = 0;
        _partialLine.Clear();
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
    }

    public void Dispose() => Stop();

    private async Task PollLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                ReadNewContent();
            }
            catch (IOException)
            {
                // GS may hold a brief write lock; just retry on the next tick.
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke(ex.Message);
            }

            try
            {
                await Task.Delay(_pollIntervalMs, token);
            }
            catch (TaskCanceledException)
            {
                return;
            }
        }
    }

    private void ReadNewContent()
    {
        var info = new FileInfo(_filePath);
        if (!info.Exists)
            return;

        if (info.Length < _position)
        {
            // File was truncated or replaced (rotation) - basic v0.1 handling: start over.
            _position = 0;
            _partialLine.Clear();
        }

        if (info.Length == _position)
            return;

        using var fs = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        fs.Seek(_position, SeekOrigin.Begin);
        using var reader = new StreamReader(fs, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        var chunk = reader.ReadToEnd();
        _position = fs.Position;

        if (string.IsNullOrEmpty(chunk))
            return;

        _partialLine.Append(chunk);
        var text = _partialLine.ToString();
        var lines = text.Split('\n');

        for (var i = 0; i < lines.Length - 1; i++)
        {
            LineReceived?.Invoke(lines[i].TrimEnd('\r'));
        }

        _partialLine.Clear();
        _partialLine.Append(lines[^1]);
    }
}
