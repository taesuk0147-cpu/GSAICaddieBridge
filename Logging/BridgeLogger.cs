using System.IO;

namespace GSAICaddieBridge.Logging;

/// <summary>The Bridge's own operational log (spec section 17) - separate from the GS log it
/// reads. Written to Logs/bridge_yyyyMMdd.log next to the executable. Never throws: a logging
/// failure must not be allowed to take down the program.</summary>
public sealed class BridgeLogger
{
    public static readonly BridgeLogger Instance = new();

    private readonly object _lock = new();
    private readonly string _logDirectory;

    private BridgeLogger()
    {
        _logDirectory = Path.Combine(AppContext.BaseDirectory, "Logs");
        try
        {
            Directory.CreateDirectory(_logDirectory);
        }
        catch
        {
            // best-effort; if this fails, Write() below will no-op via its own try/catch.
        }
    }

    public void Info(string category, string message) => Write("INFO", category, message);

    public void Error(string category, string message) => Write("ERROR", category, message);

    private void Write(string level, string category, string message)
    {
        try
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {category}: {message}";
            var path = Path.Combine(_logDirectory, $"bridge_{DateTime.Now:yyyyMMdd}.log");
            lock (_lock)
            {
                File.AppendAllLines(path, new[] { line });
            }
        }
        catch
        {
            // swallow - self-logging must never crash the bridge.
        }
    }
}
