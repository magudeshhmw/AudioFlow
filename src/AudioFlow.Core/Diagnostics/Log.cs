using System.Collections.Concurrent;
using System.Text;

namespace AudioFlow.Core.Diagnostics;

public enum LogLevel { Debug, Info, Warn, Error }

/// <summary>
/// Minimal thread-safe logger. Audio threads only enqueue; a background writer flushes to disk.
/// Files: %LOCALAPPDATA%\AudioFlow\logs\audioflow-yyyyMMdd.log (7 days kept).
/// </summary>
public static class Log
{
    private static readonly BlockingCollection<string> Queue = new(new ConcurrentQueue<string>(), 10_000);
    private static readonly ConcurrentQueue<string> Recent = new();
    private static Thread? _writer;
    private static string? _directory;
    public static LogLevel MinimumLevel { get; set; } = LogLevel.Info;
    public static bool EchoToConsole { get; set; }
    public static string Directory => _directory ??= Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioFlow", "logs");
    public static event Action<LogLevel, string>? Message;

    public static void Debug(string msg) => Write(LogLevel.Debug, msg);
    public static void Info(string msg) => Write(LogLevel.Info, msg);
    public static void Warn(string msg) => Write(LogLevel.Warn, msg);
    public static void Error(string msg, Exception? ex = null) => Write(LogLevel.Error, ex == null ? msg : $"{msg}: {ex.GetType().Name}: {ex.Message}");

    public static void Write(LogLevel level, string msg)
    {
        if (level < MinimumLevel) return;
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level,-5}] [{Environment.CurrentManagedThreadId,3}] {msg}";
        Recent.Enqueue(line);
        while (Recent.Count > 500) Recent.TryDequeue(out _);
        if (EchoToConsole) Console.Error.WriteLine(line);
        EnsureWriter();
        Queue.TryAdd(line);
        try { Message?.Invoke(level, msg); } catch { /* never let a listener break logging */ }
    }

    public static IReadOnlyList<string> RecentLines() => Recent.ToArray();

    private static void EnsureWriter()
    {
        if (_writer != null) return;
        lock (Queue)
        {
            if (_writer != null) return;
            _writer = new Thread(WriterLoop) { IsBackground = true, Name = "AudioFlow log writer", Priority = ThreadPriority.BelowNormal };
            _writer.Start();
        }
    }

    private static void WriterLoop()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Directory);
            foreach (var old in new DirectoryInfo(Directory).GetFiles("audioflow-*.log").Where(f => f.LastWriteTime < DateTime.Now.AddDays(-7)))
                try { old.Delete(); } catch { }
        }
        catch { }
        foreach (var line in Queue.GetConsumingEnumerable())
        {
            try
            {
                var sb = new StringBuilder(line).AppendLine();
                while (Queue.TryTake(out var more)) sb.AppendLine(more);
                File.AppendAllText(Path.Combine(Directory, $"audioflow-{DateTime.Now:yyyyMMdd}.log"), sb.ToString());
            }
            catch { /* disk issues must not affect audio */ }
        }
    }
}
