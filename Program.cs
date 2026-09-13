using System;
using System.Windows.Forms;

namespace KmaoLink
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            // 已有实例在运行：唤起它的窗口后直接退出
            if (!SingleInstance.TryAcquire())
            {
                SingleInstance.SignalExistingInstance();
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.ThreadException += (s, e) => Logger.Error("UI 线程未处理异常", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                Logger.Error("非 UI 线程未处理异常", e.ExceptionObject as Exception);

            try
            {
                // 监听其它实例发来的「显示窗口」广播
                using var listener = SingleInstance.StartListening();
                Application.Run(new MainForm());
            }
            catch (Exception ex)
            {
                Logger.Error("启动失败", ex);
                MessageBox.Show(
                    $"启动失败：\n{ex.Message}\n\n日志目录：{Logger.DirectoryPath}",
                    "KmaoLink 错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SingleInstance.Release();
            }
        }
    }
}
