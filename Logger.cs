using System;
using System.IO;

namespace KmaoLink
{
    /// <summary>
    /// 统一日志出口（原先崩溃日志写在 Program、调试日志用 [Conditional("DEBUG")] 写在 BluetoothManager，
    /// 发布版拿不到任何诊断信息）
    /// </summary>
    internal static class Logger
    {
        private static readonly string LogDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KmaoLink");

        private static readonly object Sync = new();

        public static string DirectoryPath => LogDir;

        public static void Write(string message)
        {
            try
            {
                lock (Sync)
                {
                    Directory.CreateDirectory(LogDir);
                    File.AppendAllText(Path.Combine(LogDir, "debug.log"),
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
                }
            }
            catch
            {
                /* 日志失败不能影响主流程 */
            }
        }

        /// <summary>在资源管理器里打开日志所在目录，方便用户取日志排查</summary>
        public static void OpenLogFolder()
        {
            try
            {
                Directory.CreateDirectory(LogDir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = LogDir,
                    UseShellExecute = true
                });
            }
            catch { /* 打不开就算了，不影响主功能 */ }
        }

        public static void Error(string context, Exception? ex)
        {
            try
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {context}");
                for (var cur = ex; cur != null; cur = cur.InnerException)
                {
                    sb.AppendLine($"  {cur.GetType().Name}: {cur.Message}");
                    if (!string.IsNullOrEmpty(cur.StackTrace)) sb.AppendLine(cur.StackTrace);
                }

                lock (Sync)
                {
                    Directory.CreateDirectory(LogDir);
                    File.AppendAllText(Path.Combine(LogDir, "crash.log"),
                        sb.AppendLine().ToString());
                }
            }
            catch
            {
                /* ignore */
            }
        }
    }
}
