using System.IO;

namespace Winmc.Core;

/// <summary>简单的日志：写文件 + 抛出事件供界面显示。</summary>
public static class Log
{
    static readonly object Gate = new();
    static string FilePath => Path.Combine(Paths.LogDir, $"launcher-{DateTime.Now:yyyyMMdd}.log");

    public static event Action<string> OnLog;

    public static void Info(string msg) => Write("INFO", msg, false);
    public static void Warn(string msg) => Write("WARN", msg, false);
    public static void Error(string msg) => Write("ERROR", msg, true);

    public static void Write(string level, string msg, bool isError)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] [{level}] {msg}";
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Paths.LogDir);
                File.AppendAllText(FilePath, line + Environment.NewLine);
            }
        }
        catch { /* 日志失败不影响主流程 */ }

        OnLog?.Invoke(line);
    }
}