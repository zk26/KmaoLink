using System;
using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows.Forms;

namespace KmaoLink
{
    /// <summary>
    /// 应用设置
    /// </summary>
    public class AppSettings
    {
        public int WindowX { get; set; } = -1;
        public int WindowY { get; set; } = -1;
        public int WindowWidth { get; set; } = 380;
        public int WindowHeight { get; set; } = 0;
        public bool AutoStart { get; set; } = false;

        /// <summary>启动后只驻留托盘，不弹出窗口。
        /// 字段名刻意与旧版本的 StartMinimized 不同：旧版该值默认为 true 但从未生效，
        /// 沿用同一名称会让老用户升级后窗口不再自动显示。</summary>
        public bool StartToTray { get; set; } = false;

        /// <summary>状态轮询间隔（毫秒），会被限制在 2s ~ 60s</summary>
        public int RefreshInterval { get; set; } = 5000;

        /// <summary>最近连接过的设备名</summary>
        public string? LastDevice { get; set; } = null;

        /// <summary>窗口置顶</summary>
        public bool AlwaysOnTop { get; set; } = true;

        public int EffectiveRefreshInterval =>
            Math.Clamp(RefreshInterval, MinRefreshInterval, MaxRefreshInterval);

        public const int MinRefreshInterval = 2000;
        public const int MaxRefreshInterval = 60000;
    }

    /// <summary>
    /// 设置管理器 - 使用 JSON 文件存储
    /// </summary>
    public static class SettingsManager
    {
        private static readonly string SettingsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "KmaoLink"
        );

        private static readonly string SettingsFile = Path.Combine(SettingsDir, "settings.json");

        // UI 线程、托盘菜单、蓝牙回调都可能同时写设置，必须串行化
        private static readonly object Sync = new();

        private static AppSettings? _settings;

        private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

        /// <summary>
        /// 加载设置（返回副本语义上的单例，修改后需调用 Save/Update）
        /// </summary>
        public static AppSettings Load()
        {
            lock (Sync)
            {
                if (_settings != null) return _settings;

                try
                {
                    if (File.Exists(SettingsFile))
                    {
                        string json = File.ReadAllText(SettingsFile);
                        _settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                    }
                    else
                    {
                        _settings = new AppSettings();
                    }
                }
                catch (Exception ex)
                {
                    Logger.Write($"读取设置失败，使用默认值: {ex.Message}");
                    _settings = new AppSettings();
                }

                return _settings;
            }
        }

        /// <summary>
        /// 保存设置（先写临时文件再原子替换，避免写一半崩溃导致配置损坏）
        /// </summary>
        public static void Save()
        {
            lock (Sync)
            {
                if (_settings == null) return;

                try
                {
                    Directory.CreateDirectory(SettingsDir);
                    string json = JsonSerializer.Serialize(_settings, WriteOptions);

                    string tmp = SettingsFile + ".tmp";
                    File.WriteAllText(tmp, json);
                    File.Move(tmp, SettingsFile, overwrite: true);
                }
                catch (Exception ex)
                {
                    Logger.Write($"保存设置失败: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// 保存窗口位置
        /// </summary>
        public static void SaveWindowPosition(Point location)
        {
            Update(s =>
            {
                s.WindowX = location.X;
                s.WindowY = location.Y;
            });
        }

        /// <summary>
        /// 获取保存的窗口位置；若该位置已不在任何屏幕内（换显示器 / 拔屏）则返回 null
        /// </summary>
        public static Point? GetSavedPosition()
        {
            var settings = Load();
            if (settings.WindowX < 0 && settings.WindowY < 0) return null;

            var candidate = new Point(settings.WindowX, settings.WindowY);
            try
            {
                foreach (var screen in Screen.AllScreens)
                {
                    var bounds = screen.WorkingArea;
                    if (candidate.X >= bounds.Left - 200 && candidate.X < bounds.Right &&
                        candidate.Y >= bounds.Top - 50 && candidate.Y < bounds.Bottom)
                    {
                        return candidate;
                    }
                }
            }
            catch { /* Screen 不可用则用默认位置 */ }

            return null;
        }

        /// <summary>
        /// 更新设置并立即落盘
        /// </summary>
        public static void Update(Action<AppSettings> updater)
        {
            lock (Sync)
            {
                var settings = Load();
                updater(settings);
                SaveInternal(settings);
            }
        }

        private static void SaveInternal(AppSettings settings)
        {
            try
            {
                Directory.CreateDirectory(SettingsDir);
                string json = JsonSerializer.Serialize(settings, WriteOptions);
                string tmp = SettingsFile + ".tmp";
                File.WriteAllText(tmp, json);
                File.Move(tmp, SettingsFile, overwrite: true);
            }
            catch (Exception ex)
            {
                Logger.Write($"保存设置失败: {ex.Message}");
            }
        }
    }
}
