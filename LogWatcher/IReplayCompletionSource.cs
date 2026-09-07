namespace GSAICaddieBridge.Watching;

/// <summary>Implemented by anything that can finish a REPLAY pass and needs to tell
/// BridgePipeline so it can stop monitoring automatically. Kept separate from ILogSource since
/// LIVE sources never "complete".</summary>
public interface IReplayCompletionSource
{
    event Action? Completed;
}
