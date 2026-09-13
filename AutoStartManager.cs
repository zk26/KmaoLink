using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace KmaoLink
{
    /// <summary>
    /// 开机自启管理器
    /// </summary>
    public static class AutoStartManager
    {
        private const string AppName = "KmaoLink";
        private const string RegistryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

        /// <summary>
        /// 检查是否已设置开机自启
        /// </summary>
        public static bool IsAutoStartEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RegistryPath, false);
                return key?.GetValue(AppName) != null;
            }
            catch (Exception ex)
            {
                Logger.Write($"读取开机自启状态失败: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 设置开机自启
        /// </summary>
        public static bool SetAutoStart(bool enable)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RegistryPath, true);
                if (key == null) return false;

                if (!enable)
                {
                    key.DeleteValue(AppName, false);
                    return true;
                }

                string? appPath = ResolveExecutablePath();
                if (string.IsNullOrEmpty(appPath)) return false;

                key.SetValue(AppName, $"\"{appPath}\"");
                return true;
            }
            catch (Exception ex)
            {
                Logger.Write($"设置开机自启失败: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 解析可执行文件路径。
        /// Environment.ProcessPath 优先 —— 单文件发布时 Assembly.Location 可能为空。
        /// </summary>
        private static string ResolveExecutablePath()
        {
            if (!string.IsNullOrEmpty(Environment.ProcessPath) && File.Exists(Environment.ProcessPath))
                return Environment.ProcessPath;

            // 单文件发布下 Assembly.Location 恒为空，回退到应用基目录
            string candidate = Path.Combine(AppContext.BaseDirectory,
                Assembly.GetEntryAssembly()?.GetName().Name + ".exe");
            return File.Exists(candidate) ? candidate : string.Empty;
        }

        /// <summary>
        /// 切换开机自启状态，返回切换后的状态
        /// </summary>
        public static bool ToggleAutoStart()
        {
            bool next = !IsAutoStartEnabled();
            return SetAutoStart(next) ? next : IsAutoStartEnabled();
        }
    }
}
