namespace Scp4Windows.Core;

/// <summary>Small thread-safe logger: keeps recent lines in memory for the UI and appends to a log file.</summary>
public static class Log
{
    private const int MaxLines = 300;
    private const long MaxFileBytes = 1_000_000;

    private static readonly object Sync = new();
    private static readonly LinkedList<string> Lines = new();
    private static string? _filePath;
    private static long _version;

    public static long Version => Interlocked.Read(ref _version);

    public static void Initialize(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            _filePath = Path.Combine(directory, "scp4windows.log");
            var info = new FileInfo(_filePath);
            if (info.Exists && info.Length > MaxFileBytes)
                File.Move(_filePath, _filePath + ".old", overwrite: true);
        }
        catch
        {
            _filePath = null;
        }
    }

    public static string? FilePath => _filePath;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        string line = $"{DateTime.Now:HH:mm:ss} {level,-5} {message}";
        lock (Sync)
        {
            Lines.AddLast(line);
            while (Lines.Count > MaxLines) Lines.RemoveFirst();
            Interlocked.Increment(ref _version);
            if (_filePath is not null)
            {
                try
                {
                    File.AppendAllText(_filePath, $"{DateTime.Now:yyyy-MM-dd} {line}{Environment.NewLine}");
                }
                catch
                {
                    // Logging must never take the app down.
                }
            }
        }
    }

    public static string[] Snapshot()
    {
        lock (Sync) return Lines.ToArray();
    }
}
