using System.Text;

namespace LuminaTray.Core.Services;

/// <summary>
/// 极简滚动日志。只保留最近 200KB，写盘失败会静默忽略——日志不应该影响主流程。
/// </summary>
public static class Log
{
    private const long MaxBytes = 200 * 1024;
    private static readonly object Gate = new();
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LuminaTray");
    private static string FilePath => Path.Combine(Dir, "lumina.log");
    private static readonly StringBuilder Buffer = new();
    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

    public static string DirectoryPath => Dir;

    public static void Write(string message)
    {
        lock (Gate)
        {
            Buffer.Append('[').Append(Clock.ElapsedMilliseconds).Append("ms] ").AppendLine(message);
            // 日志只在生命周期节点与失败路径上写，频率极低，直接落盘最省心
            FlushLocked();
        }
    }

    public static void Flush()
    {
        lock (Gate) FlushLocked();
    }

    private static void FlushLocked()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var path = FilePath;
            if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
            {
                var backup = path + ".1";
                if (File.Exists(backup)) File.Delete(backup);
                File.Move(path, backup);
            }
            File.AppendAllText(path, Buffer.ToString());
            Buffer.Clear();
        }
        catch
        {
            // 忽略：日志不是关键路径
        }
    }
}
