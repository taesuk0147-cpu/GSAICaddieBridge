namespace GSAICaddieBridge.Watching;

/// <summary>Common contract for anything that feeds raw log lines into the pipeline, whether
/// from a live-growing GS log file or a replayed one.</summary>
public interface ILogSource : IDisposable
{
    event Action<string>? LineReceived;
    event Action<string>? ErrorOccurred;

    void Start();
    void Stop();
}
