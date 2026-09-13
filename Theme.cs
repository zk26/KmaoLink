using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KmaoLink
{
    /// <summary>
    /// 全局尺寸常量（原先散落在 MainForm 里）
    /// </summary>
    public static class Ui
    {
        public const int HeaderH = 62;

        public const int MinW = 300;
        public const int MaxW = 600;
        public const int MinH = 120;
        public const int MaxH = 700;

        // 黏土拟物风：圆角比原来大一圈，边框更厚，看起来更「软」
        public const int Radius = 20;
        public const int CardRadius = 16;
        public const int ButtonRadius = 13;
        public const int IconRadius = 13;

        /// <summary>糖果按钮底部那道「厚度」的高度；按下时主体会压下去贴合它</summary>
        public const int ButtonLip = 3;

        /// <summary>窗口边缘可拉伸的命中宽度</summary>
        public const int ResizeMargin = 6;

        /// <summary>设备卡片距离左右边缘的缩进</summary>
        public const int CardInset = 12;

        // ===== 统一字号 =====
        public const float FontTitle = 13f;     // 窗口标题
        public const float FontBody = 11f;      // 设备名、主文本
        public const float FontSmall = 9f;      // 状态行
        public const float FontTiny = 8.5f;     // 分组小标签
        public const float FontButton = 10f;    // 按钮文字
        public const float FontPill = 8.5f;     // 状态胶囊

        // ===== 动态尺寸 =====
        // 字号是 pt，会随「显示缩放」（DPI）变大，而像素尺寸不会。
        // 所以这些高度一律从字体的真实行高算出来，
        // 否则 125% / 150% 缩放下文字就会被控件切掉（表现就是「显示不全」）。
        private static int _nameRowH;
        private static int _pillH;
        private static int _tinyRowH;
        private static int _iconBoxSize;
        private static int _cardH;
        private static int _recentH;

        /// <summary>设备名那一行需要的高度</summary>
        public static int NameRowH =>
            _nameRowH > 0 ? _nameRowH : (_nameRowH = Math.Max(24, MakeFont(FontBody, FontStyle.Bold).Height + 8));

        /// <summary>状态胶囊需要的高度（上下各留足空隙，字才不会贴着胶囊边）</summary>
        public static int PillH =>
            _pillH > 0 ? _pillH : (_pillH = Math.Max(26, MakeFont(FontPill, FontStyle.Bold).Height + 16));

        /// <summary>「最近连接」小标签那一行需要的高度</summary>
        public static int TinyRowH =>
            _tinyRowH > 0 ? _tinyRowH : (_tinyRowH = Math.Max(16, MakeFont(FontTiny).Height + 4));

        /// <summary>
        /// 设备图标底衬的边长。取两行文字块（名称行 + 状态行）的 64% 左右，
        /// 卡片变高时图标跟着长，但不会大到把右边的文字挤出去。
        /// </summary>
        public static int IconBoxSize =>
            _iconBoxSize > 0
                ? _iconBoxSize
                : (_iconBoxSize = Math.Clamp((int)((NameRowH + 3 + PillH) * 0.64), 38, 50));

        /// <summary>设备卡片高度。+40 是上下总留白，给得宽松一点看着更舒展。</summary>
        public static int CardH =>
            _cardH > 0 ? _cardH : (_cardH = Math.Max(84, NameRowH + 3 + PillH + 40));

        /// <summary>列表每项占的高度（卡片比它矮 8px，留出间距）</summary>
        public static int ItemH => CardH + 8;

        /// <summary>「最近连接」整条的高度</summary>
        public static int RecentH =>
            _recentH > 0 ? _recentH : (_recentH = Math.Max(78, TinyRowH + 2 + NameRowH + 26));

        private static string? _family;

        /// <summary>
        /// 优先使用系统里的圆体（幼圆），没有就退回雅黑。
        /// 「可爱卡通」有一半功劳在字体上，但不能硬编码 ——
        /// 英文版 Windows 不一定装了幼圆，写死会退化成系统默认字体。
        /// </summary>
        public static string FontFamily => _family ??=
            Theme.ResolveFontFamily("幼圆", "YouYuan", "微软雅黑", "Microsoft YaHei UI", "Segoe UI");

        /// <summary>
        /// 取字体。圆体（幼圆）通常只有 Regular 一个字重，直接
        /// <c>new Font(family, size, Bold)</c> 有可能抛「字体不支持样式」，
        /// 所以先问一次 IsStyleAvailable，不支持就退让回 Regular。
        /// </summary>
        public static Font MakeFont(float size, FontStyle style = FontStyle.Regular)
        {
            string family = FontFamily;
            try
            {
                using var ff = new FontFamily(family);
                if (!ff.IsStyleAvailable(style)) style = FontStyle.Regular;
                return new Font(ff, size, style);
            }
            catch
            {
                return new Font(SystemFonts.DefaultFont.FontFamily, size, FontStyle.Regular);
            }
        }
    }

    /// <summary>
    /// 亮色主题 - 清晰易读
    /// </summary>
    public static class Theme
    {
        // ===== 背景（奶油淡紫）=====
        public static readonly Color BgMain = Color.FromArgb(244, 241, 255);
        public static readonly Color BgHeader = Color.White;
        public static readonly Color BgCard = Color.White;
        public static readonly Color BgCardHover = Color.FromArgb(252, 250, 255);
        public static readonly Color BgSubtle = Color.FromArgb(243, 240, 255);
        public static readonly Color BgRecent = Color.FromArgb(238, 234, 255);
        public static readonly Color BgRecentHover = Color.FromArgb(229, 223, 252);

        /// <summary>标题栏 / 最近连接条的竖向渐变起止色</summary>
        public static readonly Color HeaderTop = Color.FromArgb(240, 236, 255);
        public static readonly Color HeaderBottom = Color.White;
        public static readonly Color RecentTop = Color.FromArgb(234, 230, 255);
        public static readonly Color RecentBottom = Color.FromArgb(245, 243, 255);

        // ===== 糖果主色（黏土拟物）=====
        public static readonly Color Accent = Color.FromArgb(91, 110, 245);
        public static readonly Color AccentHover = Color.FromArgb(110, 128, 248);
        public static readonly Color AccentPressed = Color.FromArgb(72, 90, 216);
        public static readonly Color AccentSoft = Color.FromArgb(232, 235, 254);
        public static readonly Color AccentSoftHover = Color.FromArgb(220, 225, 253);
        public static readonly Color AccentText = Color.FromArgb(59, 73, 196);

        /// <summary>
        /// 卡片的硬投影色。卡通风格不用模糊阴影，而是往下一格实色投影，
        /// 做出「贴纸/积木」的厚度感。
        /// </summary>
        public static readonly Color CardShadow = Color.FromArgb(231, 226, 250);
        public static readonly Color CardShadowHover = Color.FromArgb(222, 215, 247);

        // ===== 状态色 =====
        public static readonly Color Success = Color.FromArgb(24, 122, 79);
        public static readonly Color Danger = Color.FromArgb(255, 111, 139);
        public static readonly Color DangerHover = Color.FromArgb(255, 133, 157);
        public static readonly Color DangerPressed = Color.FromArgb(227, 86, 111);
        public static readonly Color DangerSoft = Color.FromArgb(255, 233, 238);
        public static readonly Color DangerSoftHover = Color.FromArgb(255, 221, 229);
        public static readonly Color DangerText = Color.FromArgb(201, 58, 84);

        /// <summary>操作失败提示用的红色</summary>
        public static readonly Color Error = Color.FromArgb(201, 58, 84);
        public static readonly Color ErrorSoftBg = Color.FromArgb(255, 233, 238);

        // ===== 糖果色板（每种设备一套，靠颜色快速辨认）=====
        public static readonly Color Mint = Color.FromArgb(61, 201, 138);
        public static readonly Color MintSoft = Color.FromArgb(224, 248, 237);
        public static readonly Color MintText = Color.FromArgb(24, 122, 79);

        public static readonly Color Lemon = Color.FromArgb(255, 198, 77);
        public static readonly Color LemonSoft = Color.FromArgb(255, 246, 224);
        public static readonly Color LemonText = Color.FromArgb(156, 106, 12);

        public static readonly Color Sky = Color.FromArgb(91, 200, 245);
        public static readonly Color SkySoft = Color.FromArgb(226, 246, 254);
        public static readonly Color SkyText = Color.FromArgb(23, 118, 158);

        public static readonly Color Grape = Color.FromArgb(176, 124, 247);
        public static readonly Color GrapeSoft = Color.FromArgb(243, 234, 254);
        public static readonly Color GrapeText = Color.FromArgb(122, 68, 200);

        public static readonly Color Peach = Color.FromArgb(255, 159, 110);
        public static readonly Color PeachSoft = Color.FromArgb(255, 238, 227);
        public static readonly Color PeachText = Color.FromArgb(191, 95, 43);

        public static readonly Color Pink = Color.FromArgb(255, 111, 139);
        public static readonly Color PinkSoft = Color.FromArgb(255, 233, 238);
        public static readonly Color PinkText = Color.FromArgb(201, 58, 84);

        // 文字（正文对比度均 ≥ 4.5:1）
        public static readonly Color Text1 = Color.FromArgb(43, 37, 69);
        public static readonly Color Text2 = Color.FromArgb(107, 99, 137);
        public static readonly Color Text3 = Color.FromArgb(167, 159, 190);
        public static readonly Color TextWhite = Color.White;

        // 边框（卡通风：略粗、色相偏紫）
        public static readonly Color Border = Color.FromArgb(228, 223, 248);
        public static readonly Color BorderCard = Color.FromArgb(233, 228, 251);

        // 连接状态圆点
        public static readonly Color DotOn = Color.FromArgb(61, 201, 138);
        public static readonly Color DotOff = Color.FromArgb(206, 199, 226);

        // 图标按钮 hover 时柔和的背景色
        public static readonly Color IconHoverBg = Color.FromArgb(242, 237, 255);
        public static readonly Color IconDangerHoverBg = Color.FromArgb(255, 225, 232);

        // 滚动条
        public static readonly Color ScrollThumb = Color.FromArgb(216, 209, 242);
        public static readonly Color ScrollThumbHover = Color.FromArgb(186, 176, 226);

        /// <summary>设备类型（自绘矢量图标用，不再依赖 Emoji）</summary>
        public enum DeviceIconKind
        {
            Headphone,
            Mic,
            Keyboard,
            Mouse,
            Speaker,
            Watch,
            Gamepad,
            Printer,
            Phone,
            Tv,
            Generic
        }

        // 设备名 -> 图标 的映射结果缓存，避免列表每次刷新都重复做字符串匹配
        private static readonly Dictionary<string, (DeviceIconKind kind, string type)> KindCache =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>兼容旧调用：返回 Emoji + 类型名</summary>
        public static (string icon, string type) GetDeviceIcon(string name)
        {
            var (kind, type) = GetDeviceKind(name);
            return (EmojiOf(kind), type);
        }

        /// <summary>识别设备类型</summary>
        public static (DeviceIconKind kind, string type) GetDeviceKind(string name)
        {
            if (string.IsNullOrEmpty(name)) return (DeviceIconKind.Generic, "设备");
            if (KindCache.TryGetValue(name, out var cached)) return cached;

            var resolved = ResolveDeviceKind(name);
            KindCache[name] = resolved;
            return resolved;
        }

        private static string EmojiOf(DeviceIconKind kind) => kind switch
        {
            DeviceIconKind.Headphone => "🎧",
            DeviceIconKind.Mic => "🎤",
            DeviceIconKind.Keyboard => "⌨️",
            DeviceIconKind.Mouse => "🖱️",
            DeviceIconKind.Speaker => "🔊",
            DeviceIconKind.Watch => "⌚",
            DeviceIconKind.Gamepad => "🎮",
            DeviceIconKind.Printer => "🖨️",
            DeviceIconKind.Phone => "📱",
            DeviceIconKind.Tv => "📺",
            _ => "📶"
        };

        private static (DeviceIconKind kind, string type) ResolveDeviceKind(string name)
        {
            string lower = name.ToLower();

            if (Any(lower, "buds", "airpod", "headphone", "headset", "earphone", "wh-", "wf-", "edifier", "freebuds", "耳机"))
                return (DeviceIconKind.Headphone, "耳机");
            if (Any(lower, "mic", "microphone", "dji", "麦克风"))
                return (DeviceIconKind.Mic, "麦克风");
            if (Any(lower, "keyboard", "kbd", "k380", "k480", "k580", "mx keys", "键盘"))
                return (DeviceIconKind.Keyboard, "键盘");
            if (Any(lower, "mouse", "mice", "mx master", "pebble", "鼠标"))
                return (DeviceIconKind.Mouse, "鼠标");
            if (Any(lower, "speaker", "sound", "jbl", "bose", "soundbox", "小爱", "音箱"))
                return (DeviceIconKind.Speaker, "音箱");
            if (Any(lower, "watch", "band", "手环", "手表"))
                return (DeviceIconKind.Watch, "手表");
            if (Any(lower, "controller", "gamepad", "xbox", "dualsense", "switch pro", "手柄"))
                return (DeviceIconKind.Gamepad, "手柄");
            if (Any(lower, "printer", "print", "打印机"))
                return (DeviceIconKind.Printer, "打印机");
            if (Any(lower, "phone", "iphone", "pixel", "galaxy", "redmi", "xiaomi", "huawei", "honor", "手机"))
                return (DeviceIconKind.Phone, "手机");
            if (Any(lower, "tv", "电视", "box"))
                return (DeviceIconKind.Tv, "电视");

            return (DeviceIconKind.Generic, "设备");
        }

        private static bool Any(string text, params string[] keywords)
        {
            foreach (var k in keywords)
                if (text.Contains(k, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ===== 矢量设备图标 =====

        /// <summary>浮点版圆角路径（矢量图标内部使用）</summary>
        private static GraphicsPath RoundRectF(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>
        /// 自绘设备图标（24x24 逻辑坐标，自动缩放填满 bounds）。
        /// 用矢量图形代替 Emoji，避免不同系统字体渲染不一致的问题。
        /// </summary>
        public static void DrawDeviceIcon(Graphics g, DeviceIconKind kind, Rectangle bounds, Color color)
        {
            float s = Math.Min(bounds.Width, bounds.Height) / 24f;
            if (s <= 0) return;

            var prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(bounds.X, bounds.Y);
            g.ScaleTransform(s, s);

            using var pen = new Pen(color, 1.7f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };
            using var brush = new SolidBrush(color);

            switch (kind)
            {
                case DeviceIconKind.Headphone:
                    g.DrawArc(pen, 4, 4, 16, 15, 180, 180);
                    using (var p1 = RoundRectF(3f, 11f, 5.5f, 8f, 2.4f)) g.FillPath(brush, p1);
                    using (var p2 = RoundRectF(15.5f, 11f, 5.5f, 8f, 2.4f)) g.FillPath(brush, p2);
                    break;

                case DeviceIconKind.Mic:
                    using (var p3 = RoundRectF(9.5f, 2.5f, 5f, 11f, 2.5f)) g.FillPath(brush, p3);
                    g.DrawArc(pen, 6.5f, 8f, 11f, 12f, 10, 160);
                    g.DrawLine(pen, 12, 20, 12, 22);
                    g.DrawLine(pen, 9, 22, 15, 22);
                    break;

                case DeviceIconKind.Keyboard:
                    using (var p4 = RoundRectF(2f, 7f, 20f, 10f, 2.5f)) g.DrawPath(pen, p4);
                    for (int r = 0; r < 2; r++)
                        for (int c = 0; c < 5; c++)
                            g.FillRectangle(brush, 5.4f + c * 3f, 10f + r * 3.2f, 1.7f, 1.7f);
                    break;

                case DeviceIconKind.Mouse:
                    using (var p5 = RoundRectF(7f, 3f, 10f, 18f, 5f)) g.DrawPath(pen, p5);
                    g.DrawLine(pen, 12, 6.5f, 12, 10.5f);
                    break;

                case DeviceIconKind.Speaker:
                    using (var p6 = RoundRectF(7f, 2.5f, 10f, 19f, 2.8f)) g.DrawPath(pen, p6);
                    g.DrawEllipse(pen, 10.3f, 5.5f, 3.4f, 3.4f);
                    g.DrawEllipse(pen, 8.6f, 12.5f, 6.8f, 6.8f);
                    break;

                case DeviceIconKind.Watch:
                    using (var p7 = RoundRectF(6f, 7f, 12f, 11f, 3f)) g.DrawPath(pen, p7);
                    using (var p8 = RoundRectF(9f, 2.5f, 6f, 5f, 1.6f)) g.DrawPath(pen, p8);
                    using (var p9 = RoundRectF(9f, 17.5f, 6f, 4.5f, 1.6f)) g.DrawPath(pen, p9);
                    break;

                case DeviceIconKind.Gamepad:
                    using (var p10 = RoundRectF(2f, 8f, 20f, 9f, 4.5f)) g.DrawPath(pen, p10);
                    g.DrawLine(pen, 6f, 12.5f, 10f, 12.5f);
                    g.DrawLine(pen, 8f, 10.5f, 8f, 14.5f);
                    g.FillEllipse(brush, 15.4f, 11.6f, 2.2f, 2.2f);
                    g.FillEllipse(brush, 18.2f, 13.4f, 2.2f, 2.2f);
                    break;

                case DeviceIconKind.Printer:
                    g.FillRectangle(brush, 8f, 3f, 8f, 5.5f);
                    using (var p11 = RoundRectF(3.5f, 8f, 17f, 7f, 1.8f)) g.DrawPath(pen, p11);
                    g.FillRectangle(brush, 8f, 15.5f, 8f, 5f);
                    break;

                case DeviceIconKind.Phone:
                    using (var p12 = RoundRectF(6.5f, 2f, 11f, 20f, 2.8f)) g.DrawPath(pen, p12);
                    g.DrawLine(pen, 10, 19f, 14f, 19f);
                    break;

                case DeviceIconKind.Tv:
                    using (var p13 = RoundRectF(2.5f, 4.5f, 19f, 12f, 2.2f)) g.DrawPath(pen, p13);
                    g.DrawLine(pen, 12, 16.5f, 12, 19.5f);
                    g.DrawLine(pen, 8, 19.5f, 16, 19.5f);
                    break;

                default: // 蓝牙标志
                    g.DrawLine(pen, 12, 3f, 12, 21f);
                    g.DrawLine(pen, 7.5f, 8f, 12f, 12f);
                    g.DrawLine(pen, 7.5f, 16f, 12f, 12f);
                    g.DrawLine(pen, 12f, 12f, 16.5f, 8f);
                    g.DrawLine(pen, 12f, 12f, 16.5f, 16f);
                    break;
            }

            g.ResetTransform();
            g.SmoothingMode = prev;
        }

        // ===== 圆角 =====
        public static GraphicsPath RoundRect(int x, int y, int w, int h, int r)
        {
            var path = new GraphicsPath();
            if (w <= 0 || h <= 0) return path;
            // d 为 0 时 GraphicsPath.AddArc 会抛 ArgumentException("Parameter is not valid.")。
            // 窗口创建过程中可能出现 1x1 这类极小尺寸，必须兜底。
            int d = Math.Min(r, Math.Min(w, h) / 2) * 2;
            if (d < 2) d = 2;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>
        /// 用几层放大的半透明圆角矩形模拟柔和阴影（GDI+ 没有原生阴影）。
        /// strength 越大越明显。
        /// </summary>
        public static void DrawSoftShadow(Graphics g, int x, int y, int w, int h, int radius, int strength = 22)
        {
            if (w <= 0 || h <= 0 || strength <= 0) return;

            var prev = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            for (int i = 3; i >= 1; i--)
            {
                // spread 控制扩散范围，必须小于控件留出的边距，否则会被裁剪掉
                int spread = i;
                using var path = RoundRect(x - spread, y - spread + 1,
                    w + spread * 2, h + spread * 2 + 1, radius + spread);
                using var br = new SolidBrush(Color.FromArgb(strength / (i + 1), 48, 74, 118));
                g.FillPath(br, path);
            }

            g.SmoothingMode = prev;
        }

        /// <summary>
        /// 设备图标配色：每种设备给一套糖果色。
        /// 既可爱，又能靠颜色在主列表里一眼分辨设备类型。
        /// 返回 (底衬色, 图形色)，两者对比度足够。
        /// </summary>
        public static (Color backdrop, Color glyph) DevicePalette(DeviceIconKind kind) => kind switch
        {
            DeviceIconKind.Headphone => (PinkSoft, PinkText),
            DeviceIconKind.Mic => (MintSoft, MintText),
            DeviceIconKind.Keyboard => (LemonSoft, LemonText),
            DeviceIconKind.Mouse => (GrapeSoft, GrapeText),
            DeviceIconKind.Speaker => (PeachSoft, PeachText),
            DeviceIconKind.Watch => (SkySoft, SkyText),
            DeviceIconKind.Gamepad => (GrapeSoft, GrapeText),
            DeviceIconKind.Printer => (SkySoft, SkyText),
            DeviceIconKind.Phone => (MintSoft, MintText),
            DeviceIconKind.Tv => (PeachSoft, PeachText),
            _ => (AccentSoft, AccentText),
        };

        /// <summary>从候选里挑第一个系统已安装的字体族；都没有则退回系统默认字体。</summary>
        public static string ResolveFontFamily(params string[] candidates)
        {
            try
            {
                using var installed = new System.Drawing.Text.InstalledFontCollection();
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in installed.Families) names.Add(f.Name);

                foreach (var c in candidates)
                    if (names.Contains(c)) return c;
            }
            catch
            {
                /* 枚举字体失败就往下走默认值 */
            }

            return SystemFonts.DefaultFont.FontFamily.Name;
        }

        /// <summary>
        /// 圆角裁剪区域。调用方负责在替换或释放控件时 Dispose 返回的 Region。
        /// </summary>
        public static Region RoundedRegion(Size size, int radius)
        {
            using var path = RoundRect(0, 0, size.Width - 1, size.Height - 1, radius);
            return new Region(path);
        }
    }
}
