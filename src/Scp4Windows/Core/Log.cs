namespace Scp4Windows.Core;

/// <summary>Small thread-safe logger: keeps recent lines in memory for the UI and appends to a log file.</summary>
public static class Log
{
    private const int MaxLines = 300;

    /// <summary>Above this size the log moves to scp4windows.log.old and a new one starts (settable for tests).</summary>
    internal static long MaxFileBytes { get; set; } = 1_000_000;

    private static readonly object Sync = new();
    private static readonly LinkedList<string> Lines = new();
    private static string? _filePath;
    private static long _fileBytes; // size of the log file, kept up to date as lines are added
    private static long _version;

    public static long Version => Interlocked.Read(ref _version);

    public static void Initialize(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            lock (Sync)
            {
                _filePath = Path.Combine(directory, "scp4windows.log");
                var info = new FileInfo(_filePath);
                _fileBytes = info.Exists ? info.Length : 0;
                if (_fileBytes > MaxFileBytes) StartNewFile();
            }
        }
        catch
        {
            _filePath = null;
        }
    }

    /// <summary>Moves the current log to .old (replacing the previous one) so the log never grows without limit.</summary>
    private static void StartNewFile()
    {
        File.Move(_filePath!, _filePath + ".old", overwrite: true);
        _fileBytes = 0;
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
                    string text = $"{DateTime.Now:yyyy-MM-dd} {line}{Environment.NewLine}";
                    File.AppendAllText(_filePath, text);
                    // Checked as it grows, not only at startup: Scp4Windows can run for weeks in the tray.
                    _fileBytes += System.Text.Encoding.UTF8.GetByteCount(text);
                    if (_fileBytes > MaxFileBytes) StartNewFile();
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
