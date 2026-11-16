using System.Text;

namespace MultiUninstaller;

/// <summary>Simple append-only logger: writes a session log file and raises an event for the UI.</summary>
public static class Log
{
    private static readonly object Gate = new();

    public static string LogDirectory { get; private set; } = "";
    public static string LogFilePath { get; private set; } = "";

    /// <summary>Raised with the already-timestamped line. Handlers must marshal to the UI thread if needed.</summary>
    public static event Action<string>? Message;

    public static void Init()
    {
        LogDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MultiUninstaller", "logs");
        Directory.CreateDirectory(LogDirectory);
        LogFilePath = Path.Combine(LogDirectory, $"uninstall-{DateTime.Now:yyyyMMdd-HHmmss}.log");
    }

    public static void Write(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        lock (Gate)
        {
            try
            {
                File.AppendAllText(LogFilePath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Logging must never crash the app.
            }
        }

        try { Message?.Invoke(line); } catch { /* UI handler must not break the worker */ }
    }
}
