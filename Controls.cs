using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KmaoLink
{
    /// <summary>
    /// 圆角自绘按钮。
    /// 用 OnPaint 画圆角背景取代 Button.Region —— Region 不会被控件 Dispose 回收，
    /// 列表反复重建时会持续泄漏 GDI 对象。
    /// </summary>
    internal class RoundedButton : Button
    {
        private Color _baseBack = Theme.Accent;
        private Color _hoverBack = Theme.AccentHover;
        private Color _disabledBack = Theme.Text3;
        private bool _hovered;
        private bool _pressed;
        private bool _busy;

        private float _spin;
        private Timer? _spinTimer;

        private Color _textColor = Theme.TextWhite;
        private Color _borderColor = Color.Transparent;
        private Color _disabledText = Color.Empty;

        public int Radius { get; set; } = Ui.ButtonRadius;

        /// <summary>按钮文字颜色</summary>
        public Color TextColor
        {
            get => _textColor;
            set { _textColor = value; Invalidate(); }
        }

        /// <summary>描边颜色；Alpha 为 0 表示不描边</summary>
        public Color BorderColor
        {
            get => _borderColor;
            set { _borderColor = value; Invalidate(); }
        }

        /// <summary>禁用时的文字颜色；留空则按底色自动推断</summary>
        public Color DisabledTextColor
        {
            get => _disabledText;
            set { _disabledText = value; Invalidate(); }
        }

        /// <summary>
        /// 是否为「深底浅字」的实心样式。
        /// 浅底按钮不能画顶部高光和底部暗边 —— 那层半透明黑在浅色上会变成一条灰边。
        /// </summary>
        private bool IsSolidStyle => _textColor.GetBrightness() > 0.7f;

        /// <summary>
        /// 忙碌状态：按钮内显示旋转的圆环，替代原来干巴巴的「...」。
        /// </summary>
        public bool Busy
        {
            get => _busy;
            set
            {
                if (_busy == value) return;
                _busy = value;

                if (_busy)
                {
                    _spinTimer ??= new Timer { Interval = 40 };
                    _spinTimer.Tick -= OnSpinTick;
                    _spinTimer.Tick += OnSpinTick;
                    _spinTimer.Start();
                }
                else
                {
                    if (_spinTimer != null)
                    {
                        _spinTimer.Stop();
                        _spinTimer.Tick -= OnSpinTick;
                    }
                }

                Enabled = !_busy;
                Invalidate();
            }
        }

        private void OnSpinTick(object? sender, EventArgs e)
        {
            _spin = (_spin + 0.22f) % 1f;
            Invalidate();
        }

        public Color BaseBackColor
        {
            get => _baseBack;
            set { _baseBack = value; if (!_hovered) BackColor = value; }
        }

        public Color HoverBackColor
        {
            get => _hoverBack;
            set { _hoverBack = value; if (_hovered) BackColor = value; }
        }

        public Color DisabledBackColor
        {
            get => _disabledBack;
            set { _disabledBack = value; if (!Enabled) BackColor = value; }
        }

        public RoundedButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            ForeColor = Theme.TextWhite;
            Font = Ui.MakeFont(Ui.FontButton, FontStyle.Bold);
            Cursor = Cursors.Hand;
            TabStop = false;
            BackColor = _baseBack;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            if (Enabled) BackColor = _hoverBack;
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            if (Enabled) BackColor = _baseBack;
            base.OnMouseLeave(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            BackColor = !Enabled ? _disabledBack : (_hovered ? _hoverBack : _baseBack);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _pressed = true;
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.BgMain);

            // 卡通「糖果」按钮：底部留一道深色厚度，按下时主体压下去贴合底座。
            // 比原来「整体缩小 2px」的手感更明确，也更符合黏土拟物风。
            int lip = Ui.ButtonLip;
            const int x = 0, y = 0;
            int w = Width - 1;
            int bodyH = Math.Max(4, Height - 1 - lip);
            int bodyTop = _pressed ? lip : 0;

            using (var basePath = Theme.RoundRect(x, y + lip, w, bodyH, Radius))
            using (var baseBrush = new SolidBrush(ControlPaint.Dark(BackColor, 0.35f)))
                g.FillPath(baseBrush, basePath);

            using (var bodyPath = Theme.RoundRect(x, y + bodyTop, w, bodyH, Radius))
            using (var bodyBrush = new SolidBrush(BackColor))
                g.FillPath(bodyBrush, bodyPath);

            using (var bodyPath = Theme.RoundRect(x, y + bodyTop, w, bodyH, Radius))
            {
                // 顶部柔和渐变高光：黏土质感的关键一笔
                if (Enabled)
                {
                    var prev = g.Clip;
                    g.SetClip(bodyPath);
                    using var sheen = new LinearGradientBrush(
                        new Rectangle(x, y + bodyTop, w, bodyH),
                        Color.FromArgb(64, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f);
                    g.FillRectangle(sheen, x, y + bodyTop, w, bodyH);
                    g.Clip = prev;
                }

                // 描边：浅底按钮靠它撑出边界
                if (_borderColor.A > 0)
                {
                    using var borderPen = new Pen(_borderColor, 1.5f);
                    g.DrawPath(borderPen, bodyPath);
                }
            }

            float cx = Width / 2f;
            float cy = y + bodyTop + bodyH / 2f;

            if (_busy)
            {
                // 忙碌：旋转圆环，颜色跟文字走（浅底按钮上也看得见）
                float r = Math.Min(Width, bodyH) / 2f - 8f;
                if (r > 3)
                {
                    using var track = new Pen(Color.FromArgb(60, _textColor), 2.4f);
                    g.DrawEllipse(track, cx - r, cy - r, r * 2, r * 2);

                    using var arc = new Pen(_textColor, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawArc(arc, cx - r, cy - r, r * 2, r * 2, _spin * 360f, 110f);
                }
                return;
            }

            Color fg = Enabled
                ? _textColor
                : (_disabledText.IsEmpty
                    ? (IsSolidStyle ? Color.FromArgb(248, 249, 252) : Theme.Text3)
                    : _disabledText);

            var flags = TextFormatFlags.HorizontalCenter |
                        TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, Text, Font,
                new Rectangle(x, y + bodyTop, w, bodyH), fg, flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _spinTimer?.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 图标按钮（置顶 / 关闭 / 删除）。
    /// 自绘圆角 hover 背景 + 矢量图形，避免 Emoji 基线偏移和方角 hover 色块。
    /// </summary>
    internal class RoundIconButton : Button
    {
        private bool _hovered;
        private bool _pressed;

        public Color HoverBackColor { get; set; } = Theme.IconHoverBg;
        public Color PressedBackColor { get; set; } = Theme.Border;
        public Color GlyphColor { get; set; } = Theme.Text3;
        public Color GlyphHoverColor { get; set; } = Theme.Text1;
        public int CornerRadius { get; set; } = 9;

        public RoundIconButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);

            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            Padding = Padding.Empty;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        /// <summary>子类绘制图形；color 已根据 hover 状态选好</summary>
        protected virtual void PaintGlyph(Graphics g, Rectangle rect, Color color) { }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovered = false;
            _pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _pressed = true;
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.BgMain);

            bool active = _hovered || _pressed;
            if (active)
            {
                int inset = _pressed ? 2 : 0;
                using var path = Theme.RoundRect(inset, inset, Width - 1 - inset * 2, Height - 1 - inset * 2, CornerRadius);
                using var brush = new SolidBrush(_pressed ? PressedBackColor : HoverBackColor);
                g.FillPath(brush, path);
            }

            PaintGlyph(g, ClientRectangle, active ? GlyphHoverColor : GlyphColor);
        }
    }

    /// <summary>关闭按钮：hover 时红色圆角底 + 白色 ✕</summary>
    internal sealed class CloseButton : RoundIconButton
    {
        public CloseButton()
        {
            HoverBackColor = Theme.Danger;
            PressedBackColor = Theme.DangerPressed;
            GlyphHoverColor = Theme.TextWhite;
        }

        protected override void PaintGlyph(Graphics g, Rectangle rect, Color color)
        {
            using var pen = new Pen(color, 1.8f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            float cx = rect.Width / 2f;
            float cy = rect.Height / 2f;
            const float r = 4.5f;
            g.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
            g.DrawLine(pen, cx + r, cy - r, cx - r, cy + r);
        }
    }

    /// <summary>
    /// 设备图标：圆角浅色底衬 + 自绘矢量图形。
    /// 取代原来的 Emoji 标签 —— Emoji 在不同 Windows 上字体渲染差异很大。
    /// </summary>
    internal sealed class DeviceIconBox : Control
    {
        private Theme.DeviceIconKind _kind = Theme.DeviceIconKind.Generic;

        public Theme.DeviceIconKind Kind
        {
            get => _kind;
            set
            {
                if (_kind == value) return;
                _kind = value;

                // 每种设备一套糖果配色，靠颜色就能快速分辨类型
                var (backdrop, glyph) = Theme.DevicePalette(value);
                BackdropColor = backdrop;
                GlyphColor = glyph;
                Invalidate();
            }
        }

        public Color BackdropColor { get; set; } = Theme.BgSubtle;
        public Color GlyphColor { get; set; } = Theme.Accent;
        public int CornerRadius { get; set; } = 10;

        public DeviceIconBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.BgMain);

            using var bg = Theme.RoundRect(0, 0, Width - 1, Height - 1, CornerRadius);
            using var br = new SolidBrush(BackdropColor);
            g.FillPath(br, bg);

            int size = (int)(Math.Min(Width, Height) * 0.58);
            var rect = new Rectangle((Width - size) / 2, (Height - size) / 2, size, size);
            Theme.DrawDeviceIcon(g, _kind, rect, GlyphColor);
        }
    }

    /// <summary>删除按钮：自绘垃圾桶，比 Emoji 清晰且各系统一致</summary>
    internal sealed class DeleteButton : RoundIconButton
    {
        public DeleteButton()
        {
            HoverBackColor = Theme.IconDangerHoverBg;
            PressedBackColor = Color.FromArgb(250, 214, 219);
            GlyphColor = Theme.Text2;
            GlyphHoverColor = Theme.Danger;
        }

        protected override void PaintGlyph(Graphics g, Rectangle rect, Color color)
        {
            using var pen = new Pen(color, 1.7f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            float cx = rect.Width / 2f;
            float top = rect.Height / 2f - 7f;

            // 桶盖
            g.DrawLine(pen, cx - 5.5f, top, cx + 5.5f, top);
            // 把手
            g.DrawLine(pen, cx - 2.2f, top - 2.6f, cx + 2.2f, top - 2.6f);
            g.DrawLine(pen, cx - 2.2f, top - 2.6f, cx - 2.2f, top);
            g.DrawLine(pen, cx + 2.2f, top - 2.6f, cx + 2.2f, top);
            // 桶身（上宽下窄）
            g.DrawLine(pen, cx - 4.4f, top + 2.2f, cx - 3.4f, top + 11.5f);
            g.DrawLine(pen, cx + 4.4f, top + 2.2f, cx + 3.4f, top + 11.5f);
            g.DrawLine(pen, cx - 3.4f, top + 11.5f, cx + 3.4f, top + 11.5f);
            // 桶内竖纹
            g.DrawLine(pen, cx - 1.4f, top + 3.4f, cx - 1.1f, top + 9.6f);
            g.DrawLine(pen, cx + 1.4f, top + 3.4f, cx + 1.1f, top + 9.6f);
        }
    }

    /// <summary>置顶按钮：自绘图钉（不用 Emoji，避免基线偏移）</summary>
    internal sealed class PinButton : RoundIconButton
    {
        public PinButton()
        {
            CornerRadius = 10;
        }

        protected override void PaintGlyph(Graphics g, Rectangle rect, Color color)
        {
            using var pen = new Pen(color, 1.8f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            g.TranslateTransform(rect.Width / 2f, rect.Height / 2f);
            g.RotateTransform(-42f);
            g.DrawLine(pen, -5f, -5f, 5f, -5f);
            g.DrawLine(pen, -3f, -5f, -3f, 2f);
            g.DrawLine(pen, 3f, -5f, 3f, 2f);
            g.DrawLine(pen, -6f, 2f, 6f, 2f);
            g.DrawLine(pen, 0f, 2f, 0f, 9f);
            g.ResetTransform();
        }
    }

    /// <summary>鼠标穿透标签（不拦截标题栏拖动）</summary>
    public class TransparentLabel : Label
    {
        private const int WM_NCHITTEST = 0x84;
        private const int HTTRANSPARENT = -1;

        public TransparentLabel()
        {
            BackColor = Color.Transparent;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                m.Result = (IntPtr)HTTRANSPARENT;
                return;
            }
            base.WndProc(ref m);
        }
    }

    public class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    /// <summary>
    /// 状态胶囊：小药丸底 + 居中文字，宽度按文字自适应。
    /// 比原来「一个 ● 加一行灰字」更可爱，颜色也更能一眼分辨连接状态。
    /// </summary>
    internal sealed class StatusPill : Control
    {
        private const int PadX = 12;

        private string _text = "";
        private Color _pillBack = Theme.AccentSoft;
        private Color _pillFore = Theme.AccentText;

        public string PillText
        {
            get => _text;
            set
            {
                string next = value ?? "";
                if (_text == next) return;
                _text = next;
                Recalc();
                Invalidate();
            }
        }

        public Color PillBack
        {
            get => _pillBack;
            set { _pillBack = value; Invalidate(); }
        }

        public Color PillFore
        {
            get => _pillFore;
            set { _pillFore = value; Invalidate(); }
        }

        public StatusPill()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = Ui.PillH;
            Font = Ui.MakeFont(Ui.FontPill, FontStyle.Bold);
        }

        private Size Measure()
        {
            return TextRenderer.MeasureText(_text, Font,
                new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
        }

        private void Recalc()
        {
            // 高度按「行框」（Font.Height）算，不能用 MeasureText 的墨迹框：
            // 墨迹框比行框矮，拿它当基准算出来的胶囊会把字挤在边上。
            Height = Math.Max(Ui.PillH, Font.Height + 16);
            Width = Math.Max(Height, Measure().Width + PadX * 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.BgCard);

            using var path = Theme.RoundRect(0, 0, Width - 1, Height - 1, (Height - 1) / 2);
            using var br = new SolidBrush(_pillBack);
            g.FillPath(br, path);

            // 自己算居中位置，不依赖 DrawText 的垂直居中 —— 文字比控件高时它会对称切掉上下边。
            // 注意纵向要按「行框」（Font.Height）居中，不能用 MeasureText 的墨迹框：
            // 墨迹框更矮，而 GDI 画的是整行，按墨迹框居中会让整行往下探出几像素，
            // 表现就是字的下边缘贴着胶囊底边、看着发虚。
            var size = Measure();
            int tx = (Width - size.Width) / 2;
            int ty = Math.Max(0, (Height - Font.Height) / 2);
            TextRenderer.DrawText(g, _text, Font, new Point(tx, ty), _pillFore, TextFormatFlags.NoPadding);
        }
    }

    /// <summary>
    /// 单条设备卡片。
    /// 支持 <see cref="Bind"/> 原地更新状态，刷新时复用控件而不是销毁重建。
    /// </summary>
    internal sealed class DeviceCard : DoubleBufferedPanel
    {
        private readonly DeviceIconBox _iconBox;
        private readonly TransparentLabel _nameLbl;
        private readonly StatusPill _pill;
        private readonly TransparentLabel _typeLbl;
        private readonly RoundIconButton _delBtn;
        private readonly RoundedButton _actionBtn;
        private readonly Timer _resetTimer;
        private readonly Timer _busyTimer;

        private BluetoothDevice _dev;
        private int _statusY;
        private int _statusRowH;
        /// <summary>文字列（名称 / 胶囊 / 类型）的起点，由图标宽度推出来</summary>
        private int _textX;
        private static bool _uiMetricsLogged;
        private Color _actionBtnDisabledText = Theme.Text3;
        private bool _hovered;
        private bool _pillShown = true;
        private bool _showingError;
        private bool _showingBusy;
        private string _busyLabel = "处理中";
        private int _dotPhase;

        public event EventHandler<BluetoothDevice>? DeleteRequested;
        public event EventHandler<DeviceCard>? ActionRequested;

        public BluetoothDevice Device => _dev;
        public string Address => _dev.Address;

        public DeviceCard(BluetoothDevice dev, int width)
        {
            _dev = dev;
            Width = width;
            int h = Ui.CardH;
            Height = h;
            BackColor = Theme.BgCard;
            _actionBtnDisabledText = Theme.Text3;

            int iconSize = Ui.IconBoxSize;
            _iconBox = new DeviceIconBox
            {
                Size = new Size(iconSize, iconSize),
                Location = new Point(13, (h - iconSize) / 2),
                CornerRadius = Ui.IconRadius
            };

            // 文字列起点必须由图标宽度推出来。原来这里写死 57，
            // 图标一旦长到 45 以上（13 + 45 + 间距 > 57），右边缘就顶进文字列，
            // 看起来就是「字压在图标上」。
            _textX = 13 + iconSize + 12;

            // 两行内容在卡片里垂直居中。所有高度都取自 Ui 的动态尺寸
            // （按字体真实行高算出），所以显示缩放变化时不会挤掉文字。
            int nameH = Ui.NameRowH;
            int statusH = Math.Max(Ui.PillH, Ui.MakeFont(Ui.FontSmall).Height + 6);
            int blockH = nameH + 3 + statusH;
            int nameY = Math.Max(10, (h - blockH) / 2);
            _statusY = nameY + nameH + 3;
            _statusRowH = statusH;

            _nameLbl = new TransparentLabel
            {
                Font = Ui.MakeFont(Ui.FontBody, FontStyle.Bold),
                ForeColor = Theme.Text1,
                Location = new Point(_textX, nameY),
                Size = new Size(170, nameH),
                TextAlign = ContentAlignment.MiddleLeft,
                // 名字太长时显示省略号，而不是硬切一半
                AutoEllipsis = true
            };

            // 状态用糖果色胶囊表达：比一个小圆点更好认，也更可爱
            _pill = new StatusPill
            {
                Location = new Point(_textX, _statusY)
            };

            _typeLbl = new TransparentLabel
            {
                Font = Ui.MakeFont(Ui.FontSmall),
                Location = new Point(_textX, _statusY),
                Size = new Size(150, statusH),
                TextAlign = ContentAlignment.MiddleLeft,
                // 报错文案可能很长，超出就省略号，别把卡片撑破
                AutoEllipsis = true
            };

            // 右侧按钮组：删除 30px + 间距 10px + 操作 66px + 右边距 12px
            _delBtn = new DeleteButton
            {
                Size = new Size(30, 30),
                Location = new Point(width - 118, (h - 30) / 2),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            _delBtn.Click += (s, e) => DeleteRequested?.Invoke(this, _dev);

            _actionBtn = new RoundedButton
            {
                Size = new Size(66, 36),
                Location = new Point(width - 78, (h - 36) / 2),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                DisabledTextColor = _actionBtnDisabledText
            };
            _actionBtn.Click += (s, e) => ActionRequested?.Invoke(this, this);

            _resetTimer = new Timer { Interval = 3200 };
            _resetTimer.Tick += (s, e) => { _resetTimer.Stop(); ClearError(); };

            // 「连接中...」的点点动画
            _busyTimer = new Timer { Interval = 320 };
            _busyTimer.Tick += (s, e) =>
            {
                if (!_showingBusy) { _busyTimer.Stop(); return; }
                _dotPhase = (_dotPhase + 1) % 4;
                _typeLbl.Text = _busyLabel + new string('.', _dotPhase);
            };

            Controls.AddRange(new Control[] { _iconBox, _nameLbl, _pill, _typeLbl, _delBtn, _actionBtn });

            ApplyWidth(width);
            Bind(dev);

            // 只记一次：把真实的字体行高和控件尺寸写进日志，
            // 显示缩放（DPI）导致「字被切」时，一看数字就知道该给多大。
            if (!_uiMetricsLogged)
            {
                _uiMetricsLogged = true;
                var pillText = TextRenderer.MeasureText("未连接", _pill.Font,
                    new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding);
                Logger.Write($"[UI] 缩放={DeviceDpi / 96f:0.00}  卡片高={Height}  名称Font.Height={_nameLbl.Font.Height} " +
                             $"名称框高={_nameLbl.Height}  胶囊高={Ui.PillH}  胶囊框={_pill.Width}x{_pill.Height}  " +
                             $"胶囊Font.Height={_pill.Font.Height}  未连接文字={pillText.Width}x{pillText.Height}  " +
                             $"类型框={_typeLbl.Width}x{_typeLbl.Height}");
            }

            Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                // 先用父级底色铺满整个控件：卡片是圆角的，四个角必须露出窗口底色，
                // 否则会看到一圈方角（窗口底色一旦和卡片不同就会很明显）。
                g.Clear(Parent?.BackColor ?? Theme.BgMain);

                var fill = new Rectangle(3, 3, Width - 6, Height - 7);

                // 硬投影（不做模糊）：卡通风格靠实色错位投影做出「贴纸」的厚度
                using (var shadowPath = Theme.RoundRect(fill.X, fill.Y + 3, fill.Width, fill.Height, Ui.CardRadius))
                using (var shadowBrush = new SolidBrush(_hovered ? Theme.CardShadowHover : Theme.CardShadow))
                    g.FillPath(shadowBrush, shadowPath);

                using var path = Theme.RoundRect(fill.X, fill.Y, fill.Width, fill.Height, Ui.CardRadius);
                using var br = new SolidBrush(BackColor);
                g.FillPath(br, path);

                // 2px 描边：边界更厚实，圆润感更强
                using var pen = new Pen(_hovered ? Color.FromArgb(170, Theme.Accent) : Theme.BorderCard, 2);
                g.DrawPath(pen, path);
            };

            MouseEnter += (s, e) => { _hovered = true; BackColor = Theme.BgCardHover; Invalidate(); };
            MouseLeave += (s, e) => { _hovered = false; BackColor = Theme.BgCard; Invalidate(); };
        }

        /// <summary>用新数据原地刷新卡片（不重建子控件）</summary>
        public void Bind(BluetoothDevice dev)
        {
            _dev = dev;
            ApplyState();
        }

        private void ApplyState()
        {
            if (IsDisposed) return;

            var (kind, typeName) = Theme.GetDeviceKind(_dev.Name);
            _iconBox.Kind = kind;
            _nameLbl.Text = _dev.Name;

            if (!_showingError && !_showingBusy)
            {
                // 状态放进糖果色胶囊，类型名跟在后面作为补充信息。
                // 已连接用薄荷绿、未连接用淡紫灰 —— 一眼就能分辨。
                _pillShown = true;
                _pill.Visible = true;
                _pill.PillText = _dev.IsConnected ? "已连接" : "未连接";
                _pill.PillBack = _dev.IsConnected ? Theme.MintSoft : Theme.BgSubtle;
                _pill.PillFore = _dev.IsConnected ? Theme.MintText : Theme.Text2;

                _typeLbl.Text = typeName;
                _typeLbl.ForeColor = Theme.Text2;
            }
            else if (_showingError)
            {
                // 报错时整行让给错误文案，胶囊收起
                _pillShown = false;
                _pill.Visible = false;
                _typeLbl.ForeColor = Theme.Error;
            }

            LayoutStatusLine();

            _actionBtn.Text = _dev.IsConnected ? "断开" : "连接";
            if (_dev.IsConnected)
            {
                // 断开是破坏性且非首选的操作：浅粉底 + 深粉字，
                // 比整块实心红克制得多，不会把视觉焦点从「连接」上抢走。
                _actionBtn.TextColor = Theme.DangerText;
                _actionBtn.BorderColor = Color.Transparent;
                _actionBtn.BaseBackColor = Theme.DangerSoft;
                _actionBtn.HoverBackColor = Theme.DangerSoftHover;
                _actionBtnDisabledText = Theme.DangerText;
            }
            else
            {
                // 连接是主操作：实心糖果色
                _actionBtn.TextColor = Theme.TextWhite;
                _actionBtn.BorderColor = Color.Transparent;
                _actionBtn.BaseBackColor = Theme.Accent;
                _actionBtn.HoverBackColor = Theme.AccentHover;
                _actionBtnDisabledText = Theme.Text3;
            }
            _actionBtn.DisabledTextColor = _actionBtnDisabledText;
        }

        /// <summary>
        /// 状态行排版：胶囊可见时类型名紧跟其后；胶囊不可见（忙碌 / 报错）时整行留给文字。
        /// </summary>
        private void LayoutStatusLine()
        {
            // 胶囊高度由文字内容决定（可能比状态行矮），在行内垂直居中再排横向。
            // 不居中的话它会顶着行顶，和左边的设备名对不齐，看着像「飘在上面」。
            _pill.Top = _statusY + Math.Max(0, (_statusRowH - _pill.Height) / 2);

            // 横向位置在构造函数里按字体算好了，这里只调横向
            _typeLbl.Left = _pillShown ? _pill.Right + 7 : _textX;

            // 右边留出删除按钮的位置，宁可显示省略号也不要被按钮盖住
            _typeLbl.Width = Math.Max(24, RightLimit - _typeLbl.Left);
        }

        /// <summary>右侧安全界：删除按钮左边再留 10px，文字到这里为止</summary>
        private int RightLimit => Width - 118 - 10;

        /// <summary>
        /// 忙碌状态：按钮内转圈 + 状态行显示「连接中...」的点点动画。
        /// </summary>
        public void SetBusy(bool busy, string label = "处理中")
        {
            if (IsDisposed) return;

            _delBtn.Enabled = !busy;
            _actionBtn.Busy = busy;
            _showingBusy = busy;

            if (busy)
            {
                _resetTimer.Stop();
                _showingError = false;
                _busyLabel = label;
                _dotPhase = 0;

                _pillShown = false;
                _pill.Visible = false;
                _typeLbl.Text = label;
                _typeLbl.ForeColor = Theme.AccentText;
                LayoutStatusLine();

                _busyTimer.Start();
            }
            else
            {
                _busyTimer.Stop();
                ApplyState();
            }
        }

        /// <summary>
        /// 操作失败：把状态行换成错误提示，几秒后自动恢复。
        /// </summary>
        public void ShowError(string message)
        {
            if (IsDisposed) return;

            _showingError = true;
            _pillShown = false;
            _pill.Visible = false;
            _typeLbl.Text = message;
            _typeLbl.ForeColor = Theme.Error;
            LayoutStatusLine();
            _resetTimer.Stop();
            _resetTimer.Start();
        }

        /// <summary>按钮上短暂显示「失败」</summary>
        public void FlashError()
        {
            if (IsDisposed) return;
            _actionBtn.Enabled = false;
            _actionBtn.Text = "失败";
        }

        private void ClearError()
        {
            if (IsDisposed) return;
            _showingError = false;
            ApplyState();
            if (!_showingBusy) _actionBtn.Enabled = true;
        }

        public void ApplyWidth(int width)
        {
            Width = width;
            _nameLbl.Width = Math.Max(60, RightLimit - _textX);
            LayoutStatusLine();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _resetTimer.Dispose();
                _busyTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 自绘滚动条的内容面板（不依赖 AutoScroll，避免系统滚动条破坏悬浮窗视觉）
    /// </summary>
    public class VerticalScrollPanel : Panel
    {
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int ScrollBarW = 6;
        private const int ScrollBarMargin = 4;

        private readonly Dictionary<Control, int> _baseTop = new();
        private int _scrollY;
        private int _scrollTarget;
        private int _contentH;

        private bool _thumbDrag;
        private int _thumbDragStartY;
        private int _thumbDragStartScroll;
        private bool _thumbHover;

        private readonly Timer _smoothTimer;

        private int MaxScroll => Math.Max(0, _contentH - Height);

        public VerticalScrollPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            AutoScroll = false;

            _smoothTimer = new Timer { Interval = 16 };
            _smoothTimer.Tick += (s, e) =>
            {
                if (_scrollY == _scrollTarget) { _smoothTimer.Stop(); return; }
                int d = _scrollTarget - _scrollY;
                int step = Math.Abs(d) < 2 ? d : d / 4;
                if (step == 0) step = d > 0 ? 1 : -1;
                SetScroll(_scrollY + step);
            };
        }

        public void AddContent(Control c, int x, int y)
        {
            c.Location = new Point(x, y);
            _baseTop[c] = y;
            Controls.Add(c);
            UpdateContentHeight();
        }

        /// <summary>移除单个内容控件（不 Dispose，由调用方决定生命周期）</summary>
        public void RemoveContent(Control c)
        {
            if (!_baseTop.Remove(c)) return;
            Controls.Remove(c);
            UpdateContentHeight();
        }

        /// <summary>重排时更新某个控件的基准位置</summary>
        public void SetContentTop(Control c, int y)
        {
            if (!_baseTop.ContainsKey(c)) return;
            if (_baseTop[c] == y) return;
            _baseTop[c] = y;
            c.Top = y - _scrollY;
            UpdateContentHeight();
        }

        public void ClearContent(Control? keep = null)
        {
            List<Control>? rm = null;
            foreach (Control c in Controls)
            {
                if (c == keep) continue;
                (rm ??= new List<Control>()).Add(c);
            }

            if (rm != null)
            {
                foreach (var c in rm)
                {
                    Controls.Remove(c);
                    _baseTop.Remove(c);
                    c.Dispose();
                }
            }

            _scrollY = 0;
            _scrollTarget = 0;
            UpdateContentHeight();
        }

        private void UpdateContentHeight()
        {
            int h = 0;
            foreach (var kv in _baseTop)
                h = Math.Max(h, kv.Value + kv.Key.Height + 10);
            _contentH = h;

            _scrollY = Math.Min(_scrollY, MaxScroll);
            _scrollTarget = Math.Min(_scrollTarget, MaxScroll);
            ApplyScroll();
            Invalidate();
        }

        private void ApplyScroll()
        {
            foreach (var kv in _baseTop)
            {
                int newTop = kv.Value - _scrollY;
                if (kv.Key.Top != newTop) kv.Key.Top = newTop;
            }
        }

        private void SetScroll(int value)
        {
            int v = Math.Max(0, Math.Min(MaxScroll, value));
            if (v == _scrollY) return;
            _scrollY = v;
            ApplyScroll();
            Invalidate();
        }

        private void ScrollTo(int target)
        {
            _scrollTarget = Math.Max(0, Math.Min(MaxScroll, target));
            if (!_smoothTimer.Enabled) _smoothTimer.Start();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEWHEEL)
            {
                int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                ScrollTo(_scrollTarget - delta / 2);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateContentHeight();
        }

        private Rectangle GetThumbRect()
        {
            if (MaxScroll <= 0 || _contentH <= 0) return Rectangle.Empty;
            int trackH = Height - ScrollBarMargin * 2;
            int thumbH = Math.Max(28, (int)((float)Height / _contentH * trackH));
            int thumbY = ScrollBarMargin + (int)((float)_scrollY / MaxScroll * (trackH - thumbH));
            return new Rectangle(Width - ScrollBarW - ScrollBarMargin, thumbY, ScrollBarW, thumbH);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (MaxScroll <= 0 || !GetThumbRect().Contains(e.Location)) return;
            _thumbDrag = true;
            _thumbDragStartY = e.Y;
            _thumbDragStartScroll = _scrollY;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_thumbDrag)
            {
                int trackH = Height - ScrollBarMargin * 2;
                int thumbH = GetThumbRect().Height;
                int movable = trackH - thumbH;
                if (movable > 0)
                {
                    float ratio = (float)(e.Y - _thumbDragStartY) / movable;
                    int newScroll = _thumbDragStartScroll + (int)(ratio * MaxScroll);
                    _smoothTimer.Stop();
                    _scrollTarget = Math.Max(0, Math.Min(MaxScroll, newScroll));
                    SetScroll(_scrollTarget);
                }
                return;
            }

            bool hover = GetThumbRect().Contains(e.Location);
            if (hover != _thumbHover) { _thumbHover = hover; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _thumbDrag = false;
            Capture = false;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_thumbDrag && _thumbHover) { _thumbHover = false; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (MaxScroll <= 0) return;

            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var thumb = GetThumbRect();
            using var brush = new SolidBrush((_thumbHover || _thumbDrag) ? Theme.ScrollThumbHover : Theme.ScrollThumb);
            using var path = Theme.RoundRect(thumb.X, thumb.Y, thumb.Width, thumb.Height, ScrollBarW / 2);
            g.FillPath(brush, path);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _smoothTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
