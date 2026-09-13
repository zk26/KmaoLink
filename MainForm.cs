using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KmaoLink
{
    public class MainForm : Form
    {
        private readonly BluetoothManager _bt;
        private readonly Timer _refreshTimer;
        private readonly Timer _animTimer;
        private readonly NotifyIcon _trayIcon;

        // UI
        private Panel _headerPanel = null!;
        private PictureBox _iconBox = null!;
        private TransparentLabel _titleLbl = null!;
        private RoundedButton _toggleBtn = null!;
        private PinButton _pinBtn = null!;
        private CloseButton _closeBtn = null!;
        private VerticalScrollPanel _listPanel = null!;
        private Label _statusLbl = null!;
        private Panel _recentPanel = null!;
        private DeviceIconBox _recentIconBox = null!;
        private TransparentLabel _recentName = null!;
        private RoundedButton _quickBtn = null!;

        // 托盘图标缓存（Icon.FromHandle 必须手动释放，不能每次状态变化都新建）
        private Icon? _iconOn;
        private Icon? _iconOff;

        // 设备地址 -> 卡片，用于原地复用
        private readonly Dictionary<string, DeviceCard> _cards = new();

        // 动画
        private float _fade;
        private int _targetH;
        private int _animFromH;
        private int _animToH;
        private double _animH = 1;

        /// <summary>标题栏蓝牙图标的弹跳进度，&gt;=1 表示动画结束</summary>
        private double _iconPulse = 1;

        // 状态
        private bool _isOn;
        private bool _alwaysOnTop = true;
        private bool _dragging;
        private bool _busy;
        private bool _manualHeight;
        private bool _startToTray;
        private readonly Action _showRequestedHandler;
        private Point _dragStart;
        private List<BluetoothDevice> _devices = new();
        private string _lastDevice = "";
        private int _w = 380;

        private int CardWidth => _w - 32;

        public MainForm()
        {
            _bt = new BluetoothManager();
            _bt.RadioStateChanged += OnRadioStateChanged;
            _showRequestedHandler = () => ShowWin();

            _refreshTimer = new Timer { Interval = SettingsManager.Load().EffectiveRefreshInterval };
            _refreshTimer.Tick += async (s, e) => await RefreshStatus();

            _animTimer = new Timer { Interval = 16 };
            _animTimer.Tick += (s, e) => Animate();

            _trayIcon = new NotifyIcon
            {
                Icon = TrayIcon(false),
                ContextMenuStrip = BuildTrayMenu(),
                Text = "蓝牙管理",
                Visible = true
            };
            _trayIcon.DoubleClick += (s, e) => ShowWin();

            SingleInstance.ShowRequested += _showRequestedHandler;

            BuildUI();
            LoadCfg();

            _ = RefreshStatus();
            _refreshTimer.Start();
            StartAnim();
        }

        #region 构建 UI

        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add("显示窗口", null, (s, e) => ShowWin());
            menu.Items.Add("刷新设备", null, async (s, e) => await RefreshDevices());
            menu.Items.Add("-");
            menu.Items.Add("开机自启", null, (s, e) => ToggleAutoStart());
            menu.Items.Add("打开日志目录", null, (s, e) => Logger.OpenLogFolder());
            menu.Items.Add("写入诊断日志", null, async (s, e) => await WriteDiagnostics());
            menu.Items.Add("-");
            menu.Items.Add("退出", null, (s, e) => ExitApp());
            return menu;
        }

        private void BuildUI()
        {
            FormBorderStyle = FormBorderStyle.None;

            // 之前这里写死 false，所以任务栏里永远看不到这个窗口。
            // 开着窗口时给一个任务栏入口，方便切换/找到它；
            // 窗口 Hide() 到托盘后，任务栏按钮会自动消失。
            ShowInTaskbar = true;
            TopMost = _alwaysOnTop;
            StartPosition = FormStartPosition.Manual;
            MinimumSize = new Size(Ui.MinW, Ui.HeaderH);
            Size = new Size(_w, Ui.HeaderH);
            BackColor = Theme.BgMain;
            // 无边框窗体的标题栏不显示，但会作为任务栏条目的名称
            Text = "KmaoLink 蓝牙设备";
            // 必须用彩色原图：原来这里传的是 TrayIcon(false)，
            // 那是托盘里表示「蓝牙已关闭」的灰度半透明版本，所以任务栏图标是灰的。
            Icon = AppIcon();
            Opacity = 0;

            SetStyle(ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);

            Paint += PaintForm;
            SizeChanged += (s, e) => UpdateFormRegion();

            // ===== 标题栏 =====
            _headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = Ui.HeaderH,
                BackColor = Theme.HeaderTop,
                Cursor = Cursors.SizeAll
            };
            _headerPanel.MouseDown += DragStart;
            _headerPanel.MouseMove += DragMove;
            _headerPanel.MouseUp += DragEnd;
            _headerPanel.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                // 图标底座：白色圆角方块 + 错位投影 + 2px 描边，
                // 「积木块」的感觉是卡通风格里最容易出效果的一笔。
                const int box = 46;
                int bx = 9, by = (Ui.HeaderH - box) / 2;

                using (var shadowPath = Theme.RoundRect(bx, by + 2, box, box, 15))
                using (var sb = new SolidBrush(Theme.CardShadow))
                    g.FillPath(sb, shadowPath);

                using var tilePath = Theme.RoundRect(bx, by, box, box, 15);
                using (var gradient = new System.Drawing.Drawing2D.LinearGradientBrush(
                           new Rectangle(bx, by, box, box), Color.White, Theme.BgSubtle, 90f))
                    g.FillPath(gradient, tilePath);
                using (var pen = new Pen(Theme.Border, 2))
                    g.DrawPath(pen, tilePath);
            };

            _iconBox = new PictureBox
            {
                Size = new Size(32, 32),
                Location = new Point(16, (Ui.HeaderH - 32) / 2),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Transparent,
                Image = LogoBitmap()
            };

            _titleLbl = new TransparentLabel
            {
                Text = "蓝牙设备",
                ForeColor = Theme.Text1,
                Font = Ui.MakeFont(Ui.FontTitle, FontStyle.Bold),
                Location = new Point(60, 0),
                Size = new Size(126, Ui.HeaderH),
                TextAlign = ContentAlignment.MiddleLeft
            };

            // 置顶按钮：自绘图钉，hover 有圆角底色
            _pinBtn = new PinButton
            {
                Size = new Size(30, 30),
                GlyphColor = _alwaysOnTop ? Theme.Accent : Theme.Text3
            };
            _pinBtn.Click += (s, e) => TogglePin();

            _toggleBtn = new RoundedButton
            {
                Text = "开启",
                Size = new Size(66, 32),
                BaseBackColor = Theme.Accent,
                HoverBackColor = Theme.AccentHover,
                DisabledBackColor = Theme.Text3
            };
            _toggleBtn.Click += async (s, e) => await ToggleBT();

            _closeBtn = new CloseButton
            {
                Size = new Size(30, 30),
                Anchor = AnchorStyles.Right | AnchorStyles.Top
            };
            _closeBtn.Click += (s, e) => Hide();

            _headerPanel.Controls.AddRange(new Control[] { _iconBox, _titleLbl, _pinBtn, _toggleBtn, _closeBtn });

            // ===== 最近设备 =====
            _recentPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = Ui.RecentH,
                BackColor = Theme.BgRecent,
                Visible = false
            };

            // 底衬色由设备类型决定（Kind 赋值时会自动套用糖果配色）
            int recentIconSize = Ui.IconBoxSize;
            int recentTitleH = Ui.TinyRowH;
            int recentNameH = Ui.NameRowH;
            int recentBlock = recentTitleH + 2 + recentNameH;
            int recentTop = Math.Max(8, (Ui.RecentH - recentBlock) / 2);

            var recentIcon = new DeviceIconBox
            {
                Size = new Size(recentIconSize, recentIconSize),
                Location = new Point(14, (Ui.RecentH - recentIconSize) / 2),
                CornerRadius = Ui.IconRadius
            };
            _recentIconBox = recentIcon;

            var recentTitle = new TransparentLabel
            {
                Text = "最近连接",
                ForeColor = Theme.Text2,
                Font = Ui.MakeFont(Ui.FontTiny),
                Location = new Point(14 + recentIconSize + 12, recentTop),
                Size = new Size(150, recentTitleH),
                TextAlign = ContentAlignment.MiddleLeft
            };

            _recentName = new TransparentLabel
            {
                Text = "",
                ForeColor = Theme.Text1,
                Font = Ui.MakeFont(Ui.FontBody, FontStyle.Bold),
                Location = new Point(14 + recentIconSize + 12, recentTop + recentTitleH + 2),
                Size = new Size(Math.Max(60, _w - 152), recentNameH),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };

            _quickBtn = new RoundedButton
            {
                Text = "连接",
                Size = new Size(66, Math.Max(34, Ui.NameRowH + 8)),
                BaseBackColor = Theme.Accent,
                HoverBackColor = Theme.AccentHover
            };
            _quickBtn.Click += async (s, e) => await QuickConnect();

            _recentPanel.Controls.AddRange(new Control[] { recentIcon, recentTitle, _recentName, _quickBtn });

            // ===== 设备列表 =====
            _listPanel = new VerticalScrollPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.BgMain
            };

            _statusLbl = new Label
            {
                Text = "正在搜索设备…",
                ForeColor = Theme.Text2,
                BackColor = Color.Transparent,
                Font = Ui.MakeFont(Ui.FontSmall),
                Width = _w - 30,
                Height = 64,
                TextAlign = ContentAlignment.MiddleCenter
            };
            _listPanel.AddContent(_statusLbl, Ui.CardInset, 10);

            Controls.Add(_listPanel);
            Controls.Add(_recentPanel);
            Controls.Add(_headerPanel);
            SetupResizeStrip();
            LayoutHeaderButtons();
            LayoutRecentBand();

            Load += (s, e) =>
            {
                _targetH = Ui.HeaderH;
                _animFromH = Height;
                _animToH = Ui.HeaderH;
                _animH = 0;
                _fade = 0;
                StartAnim();
            };
        }

        private DeviceCard CreateCard(BluetoothDevice dev)
        {
            var card = new DeviceCard(dev, CardWidth);
            card.ActionRequested += async (s, c) => await ToggleConnectionAsync(c, c.Device);
            card.DeleteRequested += async (s, d) => await DeleteDevice(d);
            return card;
        }

        #endregion

        #region 置顶切换

        private void TogglePin()
        {
            _alwaysOnTop = !_alwaysOnTop;
            TopMost = _alwaysOnTop;
            SettingsManager.Update(s => s.AlwaysOnTop = _alwaysOnTop);
            UpdatePinButton();
        }

        private void UpdatePinButton()
        {
            _pinBtn.GlyphColor = _alwaysOnTop ? Theme.Accent : Theme.Text3;
            _pinBtn.Invalidate();
        }

        #endregion

        #region 拖动

        private void DragStart(object? s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _dragging = true; _dragStart = e.Location; }
        }

        private void DragMove(object? s, MouseEventArgs e)
        {
            if (_dragging) Location = new Point(Location.X + e.X - _dragStart.X, Location.Y + e.Y - _dragStart.Y);
        }

        private void DragEnd(object? s, MouseEventArgs e)
        {
            if (_dragging) { _dragging = false; SettingsManager.SaveWindowPosition(Location); }
        }

        #endregion

        #region 动画

        private void StartAnim()
        {
            if (!_animTimer.Enabled) _animTimer.Start();
        }

        /// <summary>
        /// easeOutBack：末尾轻微过冲再回弹，比线性/指数逼近更有「弹一下」的手感
        /// </summary>
        private static float EaseOutBack(float t)
        {
            const float c1 = 1.32f;
            const float c3 = c1 + 1f;
            float p = t - 1f;
            return 1f + c3 * p * p * p + c1 * p * p;
        }

        private void Animate()
        {
            bool active = false;

            if (_fade < 1f)
            {
                _fade = Math.Min(1f, _fade + 0.085f);
                Opacity = _fade;
                active = true;
            }

            if (!_manualHeight && _animH < 1.0)
            {
                _animH = Math.Min(1.0, _animH + 0.055);
                float e = EaseOutBack((float)_animH);
                int h = _animFromH + (int)Math.Round((_animToH - _animFromH) * e);
                Height = Math.Clamp(h, Ui.HeaderH, Ui.MaxH);
                if (_animH >= 1.0) Height = Math.Clamp(_animToH, Ui.HeaderH, Ui.MaxH);
                active = true;
            }

            if (_iconPulse < 1.0)
            {
                _iconPulse = Math.Min(1.0, _iconPulse + 0.06);
                float scale = 1f + 0.26f * (float)Math.Sin(_iconPulse * Math.PI);
                ApplyIconScale(scale);
                active = true;
            }

            // 动画结束后停止定时器，不再每 16ms 空转唤醒主线程
            if (!active) _animTimer.Stop();
        }

        /// <summary>蓝牙开关状态变化时让标题栏图标弹一下</summary>
        private void PulseIcon()
        {
            _iconPulse = 0;
            StartAnim();
        }

        private void ApplyIconScale(float scale)
        {
            int size = Math.Max(16, (int)Math.Round(32 * scale));
            _iconBox.Size = new Size(size, size);
            _iconBox.Location = new Point(16 + (32 - size) / 2, (Ui.HeaderH - size) / 2);
        }

        #endregion

        #region 窗口尺寸

        private Panel? _resizeRight;
        private Panel? _resizeBottom;
        private bool _resizing;
        private bool _resizeIsVertical;
        private int _resizeStartPos;
        private int _resizeStartVal;

        private void SetupResizeStrip()
        {
            _resizeRight = new Panel
            {
                Dock = DockStyle.Right,
                Width = Ui.ResizeMargin,
                Cursor = Cursors.SizeWE,
                BackColor = Color.Transparent
            };
            _resizeRight.MouseDown += ResizeStart;
            _resizeRight.MouseMove += ResizeMove;
            _resizeRight.MouseUp += OnResizeStripUp;
            Controls.Add(_resizeRight);

            _resizeBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = Ui.ResizeMargin,
                Cursor = Cursors.SizeNS,
                BackColor = Color.Transparent
            };
            _resizeBottom.MouseDown += ResizeStartV;
            _resizeBottom.MouseMove += ResizeMoveV;
            _resizeBottom.MouseUp += OnResizeStripUpV;
            Controls.Add(_resizeBottom);

            _resizeRight.BringToFront();
            _resizeBottom.BringToFront();
        }

        private void ResizeStart(object? s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _resizing = true;
            _resizeIsVertical = false;
            _resizeStartPos = Cursor.Position.X;
            _resizeStartVal = Width;
        }

        private void ResizeMove(object? s, MouseEventArgs e)
        {
            if (!_resizing || _resizeIsVertical) return;
            int dx = Cursor.Position.X - _resizeStartPos;
            Width = Math.Max(Ui.MinW, Math.Min(Ui.MaxW, _resizeStartVal + dx));
        }

        private void OnResizeStripUp(object? s, MouseEventArgs e)
        {
            if (!_resizing || _resizeIsVertical) return;
            _resizing = false;
            SettingsManager.Update(cfg => cfg.WindowWidth = Width);
        }

        private void ResizeStartV(object? s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _resizing = true;
            _resizeIsVertical = true;
            _manualHeight = true;
            _resizeStartPos = Cursor.Position.Y;
            _resizeStartVal = Height;
        }

        private void ResizeMoveV(object? s, MouseEventArgs e)
        {
            if (!_resizing || !_resizeIsVertical) return;
            int dy = Cursor.Position.Y - _resizeStartPos;
            Height = Math.Max(Ui.MinH, Math.Min(Ui.MaxH, _resizeStartVal + dy));
        }

        private void OnResizeStripUpV(object? s, MouseEventArgs e)
        {
            if (!_resizing || !_resizeIsVertical) return;
            _resizing = false;
            SettingsManager.Update(cfg => cfg.WindowHeight = Height);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);

            // 注意：不能因为 _w 没变就整体 return —— 下面两处按钮定位必须每次重算。
            // 单靠 Anchor 是不可靠的：控件创建时父容器还是默认宽度（200），
            // Anchor 会把这个错误基准一直保留下去，按钮会被推到可视区外。
            if (_w != Width)
            {
                _w = Width;
                if (_listPanel != null && _statusLbl != null)
                    foreach (var card in _cards.Values) card.ApplyWidth(CardWidth);
            }

            LayoutHeaderButtons();
            LayoutRecentBand();

            if (_listPanel == null || _statusLbl == null) return;

            _statusLbl.Width = _w - 30;
            // 右边留出「连接/断开」按钮的位置：按钮左边缘是 _w-78，再留 12px 间距
            if (_recentName != null)
                _recentName.Width = Math.Max(60, _w - 90 - _recentName.Left);
            Invalidate();
        }

        /// <summary>把窗口裁剪成圆角；替换前释放旧 Region，避免 GDI 对象泄漏</summary>
        private void UpdateFormRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            Region?.Dispose();
            Region = Theme.RoundedRegion(ClientSize, Ui.Radius);
        }

        /// <summary>
        /// 「最近连接」条右侧的快捷按钮定位。
        /// 必须按窗口宽度显式重算：它是 _recentPanel 的子控件，
        /// 而面板在创建阶段还是默认宽度，靠 Anchor 会把位置算到可视区外，
        /// 表现就是「这个按钮从来没出现过」。
        /// </summary>
        private void LayoutRecentBand()
        {
            if (_quickBtn == null || _recentPanel == null) return;

            int quickH = Math.Max(34, Ui.NameRowH + 8);
            _quickBtn.SetBounds(_w - 78, Math.Max(0, (Ui.RecentH - quickH) / 2), 66, quickH);
        }

        /// <summary>头部按钮靠右排列：[开关] [置顶] [关闭]</summary>
        private void LayoutHeaderButtons()
        {
            if (_closeBtn == null || _pinBtn == null || _toggleBtn == null) return;

            // 从右往左依次排：关闭(右边距 12) → 置顶 → 开关。
            // 原来三者之间只留 2~10px，挤在一起很局促，这里拉开节奏。
            int y = Ui.HeaderH;
            _closeBtn.Location = new Point(_w - 42, (y - _closeBtn.Height) / 2);
            _pinBtn.Location = new Point(_w - 76, (y - _pinBtn.Height) / 2);
            _toggleBtn.Location = new Point(_w - 152, (y - _toggleBtn.Height) / 2);

            // 窄窗口时收缩标题宽度，避免与开关按钮重叠
            if (_titleLbl != null)
                _titleLbl.Width = Math.Max(40, _toggleBtn.Left - _titleLbl.Left - 8);
        }

        #endregion

        #region 蓝牙操作

        private async Task ToggleBT()
        {
            if (_busy) return;
            _busy = true;
            SetToggleBusy(true);
            try
            {
                if (await _bt.SetBluetoothStateAsync(!_isOn))
                {
                    _isOn = !_isOn;
                    PulseIcon();
                    UpdateHeader();
                    if (_isOn) await RefreshDevices();
                    else { SetStatus("蓝牙已关闭"); ClearCards(); CalcH(0); }
                }
                else
                {
                    _toggleBtn.Text = "失败";
                    await Task.Delay(800);
                    UpdateHeader();
                }
            }
            finally
            {
                SetToggleBusy(false);
                _busy = false;
            }
        }

        private void SetToggleBusy(bool busy)
        {
            _toggleBtn.Busy = busy;
            if (!busy) UpdateHeader();
        }

        private async Task RefreshStatus()
        {
            if (_busy) return;
            try
            {
                bool was = _isOn;
                _isOn = await _bt.IsBluetoothEnabledAsync();
                if (was == _isOn) return;

                PulseIcon();
                UpdateHeader();
                if (_isOn) await RefreshDevices();
                else { SetStatus("蓝牙已关闭"); ClearCards(); CalcH(0); }
            }
            catch (Exception ex)
            {
                Logger.Write($"刷新蓝牙状态失败: {ex.Message}");
            }
        }

        /// <summary>系统蓝牙开关变化（来自 Radio 事件，可能在非 UI 线程）</summary>
        private void OnRadioStateChanged(bool on)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action<bool>(OnRadioStateChanged), on); return; }
            if (on == _isOn) return;

            _isOn = on;
            PulseIcon();
            UpdateHeader();
            _ = RefreshDevices();
        }

        private async Task RefreshDevices()
        {
            if (!_isOn)
            {
                SetStatus("蓝牙已关闭");
                ClearCards();
                CalcH(0);
                return;
            }

            SetStatus("正在刷新...");

            _devices = await _bt.GetPairedDevicesAsync();

            if (_devices.Count == 0)
            {
                SetStatus("未找到已配对设备\r\n请先在 Windows「设置 → 蓝牙」中配对");
                ClearCards();
                CalcH(0);
                return;
            }

            _statusLbl.Visible = false;
            ApplyDevices();
            UpdateRecent();
            CalcH(_devices.Count);
        }

        /// <summary>
        /// 把 _devices 同步到界面：已存在的卡片原地更新，只增删差异部分。
        /// 不再每次刷新都销毁重建全部控件。
        /// </summary>
        private void ApplyDevices()
        {
            var alive = new HashSet<string>(_devices.Select(d => d.Address));

            string[] stale = _cards.Keys.Where(addr => !alive.Contains(addr)).ToArray();
            foreach (var addr in stale)
            {
                var removed = _cards[addr];
                _cards.Remove(addr);
                _listPanel.RemoveContent(removed);
                removed.Dispose();
            }

            int top = 10;
            foreach (var dev in _devices)
            {
                if (_cards.TryGetValue(dev.Address, out var card))
                {
                    card.Bind(dev);
                    card.ApplyWidth(CardWidth);
                    _listPanel.SetContentTop(card, top);
                }
                else
                {
                    card = CreateCard(dev);
                    _cards[dev.Address] = card;
                    _listPanel.AddContent(card, Ui.CardInset, top);
                }
                top += Ui.ItemH;
            }
        }

        private void ClearCards()
        {
            foreach (var card in _cards.Values)
            {
                _listPanel.RemoveContent(card);
                card.Dispose();
            }
            _cards.Clear();
        }

        private void SetStatus(string text)
        {
            _statusLbl.Text = text;
            _statusLbl.Visible = true;
        }

        private async Task QuickConnect()
        {
            if (_busy || string.IsNullOrEmpty(_lastDevice)) return;

            var dev = _devices.Find(d => d.Name == _lastDevice);
            if (dev == null) return;

            _cards.TryGetValue(dev.Address, out var card);
            await ToggleConnectionAsync(card, dev);
        }

        /// <summary>
        /// 连接/断开设备。
        /// 注意：操作完成后列表可能已重排，因此始终通过 _cards 重新取卡片，
        /// 不持有并操作可能已被销毁的控件引用。
        /// </summary>
        private async Task ToggleConnectionAsync(DeviceCard? card, BluetoothDevice dev)
        {
            if (_busy) return;

            bool wantConnected = !dev.IsConnected;

            _busy = true;
            card?.SetBusy(true, wantConnected ? "连接中" : "断开中");
            _quickBtn.Busy = true;
            try
            {
                var op = wantConnected
                    ? await _bt.ConnectDeviceAsync(dev.Address, dev.Name)
                    : await _bt.DisconnectDeviceAsync(dev.Address, dev.Name);

                // 免管理员的方案（WinRT SDP 查询）已经在内部先试过了，
                // 走到这里说明只剩需要提权的 PnP 方案。
                if (!op.Success && op.NeedAdmin)
                {
                    ShowFailure(card, dev, op.Message, op.Detail);
                    PromptRelaunchAsAdmin();
                    return;
                }

                _lastDevice = dev.Name;
                SettingsManager.Update(s => s.LastDevice = dev.Name);

                // ConnectDeviceAsync / DisconnectDeviceAsync 内部已经等过连接状态了，
                // 这里只做一次短兜底确认，不必再等满 5 秒。
                bool changed = await _bt.WaitForConnectionStateAsync(dev.Address, wantConnected, 2500);

                _devices = await _bt.GetPairedDevicesAsync();
                _statusLbl.Visible = _devices.Count == 0;
                ApplyDevices();
                UpdateRecent();
                CalcH(_devices.Count);

                if (!op.Success)
                {
                    ShowFailure(card, dev, op.Message, op.Detail);
                }
                else if (!changed)
                {
                    ShowFailure(card, dev,
                        wantConnected ? "设备未响应" : "仍未断开",
                        $"{dev.Name}: 命令已执行但连接状态未变化，期望连接={wantConnected}；" +
                        "连接失败通常是设备没开机、不在范围内或正被其它主机占用。");
                }
            }
            catch (Exception ex)
            {
                Logger.Error("连接/断开设备异常", ex);
            }
            finally
            {
                if (_cards.TryGetValue(dev.Address, out var done)) done.SetBusy(false);
                _quickBtn.Busy = false;
                _busy = false;
            }
        }

        private async Task DeleteDevice(BluetoothDevice dev)
        {
            var result = MessageBox.Show(this,
                $"确定要删除设备「{dev.Name}」吗？\n删除后需要重新配对才能使用。",
                "删除设备",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (result != DialogResult.Yes) return;

            if (_busy) return;
            _busy = true;
            try
            {
                if (await _bt.UnpairDeviceAsync(dev.Address)) await RefreshDevices();
                else
                    MessageBox.Show(this, "删除失败，请重试。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>把失败原因同时显示在卡片上和日志里</summary>
        private void ShowFailure(DeviceCard? card, BluetoothDevice dev, string message, string detail)
        {
            Logger.Write($"操作失败: {dev.Name} -> {message} | {detail}");

            if (card == null) _cards.TryGetValue(dev.Address, out card);

            if (card != null && !card.IsDisposed)
            {
                card.ShowError(message);
                card.FlashError();
            }
            else
            {
                SetStatus(message);
            }
        }

        /// <summary>提示用户以管理员身份重启 —— 只有 PnP 方案才需要提权</summary>
        private void PromptRelaunchAsAdmin()
        {
            if (MessageBox.Show(this,
                    "免管理员的连接方式没有成功，接下来需要操作蓝牙设备节点，\n" +
                    "这一步必须管理员权限。是否以管理员身份重新启动 KmaoLink？",
                    "需要管理员权限",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question) == DialogResult.Yes)
            {
                RelaunchAsAdmin();
            }
        }

        private static void RelaunchAsAdmin()
        {
            try
            {
                string? exe = Environment.ProcessPath ?? Application.ExecutablePath;
                if (string.IsNullOrEmpty(exe)) return;

                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
                {
                    Verb = "runas",
                    UseShellExecute = true
                });
                Application.Exit();
            }
            catch (Exception ex)
            {
                Logger.Write($"以管理员重启失败: {ex.Message}");
            }
        }

        #endregion

        #region 列表 UI

        private void UpdateHeader()
        {
            _toggleBtn.Text = _isOn ? "关闭" : "开启";

            if (_isOn)
            {
                // 蓝牙已开启时，「关闭蓝牙」是次要操作。
                // 用白色药丸按钮压在奶紫标题栏上，蓝色就只表示「建议你点的那个动作」。
                _toggleBtn.TextColor = Theme.Text1;
                _toggleBtn.BorderColor = Theme.Border;
                _toggleBtn.BaseBackColor = Color.White;
                _toggleBtn.HoverBackColor = Theme.BgSubtle;
                _toggleBtn.DisabledBackColor = Color.White;
                _toggleBtn.DisabledTextColor = Theme.Text3;
            }
            else
            {
                _toggleBtn.TextColor = Theme.TextWhite;
                _toggleBtn.BorderColor = Color.Transparent;
                _toggleBtn.BaseBackColor = Theme.Accent;
                _toggleBtn.HoverBackColor = Theme.AccentHover;
                _toggleBtn.DisabledBackColor = Theme.Text3;
                _toggleBtn.DisabledTextColor = Color.Empty;
            }

            _trayIcon.Icon = TrayIcon(_isOn);
            _trayIcon.Text = _isOn ? "蓝牙已开启" : "蓝牙已关闭";
        }

        private void UpdateRecent()
        {
            var connected = _devices.Find(d => d.IsConnected);
            if (connected != null)
            {
                _lastDevice = connected.Name;
                var (kind, _) = Theme.GetDeviceKind(connected.Name);
                _recentIconBox.Kind = kind;
                _recentName.Text = connected.Name;
                _quickBtn.Text = "断开";
                _quickBtn.TextColor = Theme.DangerText;
                _quickBtn.BorderColor = Color.Transparent;
                _quickBtn.BaseBackColor = Theme.DangerSoft;
                _quickBtn.HoverBackColor = Theme.DangerSoftHover;
            }
            else if (!string.IsNullOrEmpty(_lastDevice))
            {
                var (kind, _) = Theme.GetDeviceKind(_lastDevice);
                _recentIconBox.Kind = kind;
                _recentName.Text = _lastDevice;
                _quickBtn.Text = "连接";
                _quickBtn.TextColor = Theme.TextWhite;
                _quickBtn.BorderColor = Color.Transparent;
                _quickBtn.BaseBackColor = Theme.Accent;
                _quickBtn.HoverBackColor = Theme.AccentHover;
            }

            _recentPanel.Visible = !string.IsNullOrEmpty(_lastDevice);
        }

        private void CalcH(int count)
        {
            int recent = _recentPanel.Visible ? Ui.RecentH : 0;
            // 空列表时按状态文案（64px 高 + 上下各 10px）留高度，避免出现多余的滚动条
            int content = count > 0 ? count * Ui.ItemH + 20 : 84;
            int target = Ui.HeaderH + recent + Math.Min(content, Ui.MaxH - Ui.HeaderH - recent);
            if (target == _targetH) return;

            _targetH = target;
            _animFromH = Height;
            _animToH = target;
            _animH = 0;
            StartAnim();
        }

        #endregion

        #region 绘制

        private void PaintForm(object? s, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            using var bg = Theme.RoundRect(0, 0, Width - 1, Height - 1, Ui.Radius);
            using var bgBrush = new SolidBrush(Theme.BgMain);
            g.FillPath(bgBrush, bg);

            // 标题栏（只圆顶部两角）
            using var topPath = new System.Drawing.Drawing2D.GraphicsPath();
            topPath.AddArc(0, 0, Ui.Radius * 2, Ui.Radius * 2, 180, 90);
            topPath.AddArc(Width - 1 - Ui.Radius * 2, 0, Ui.Radius * 2, Ui.Radius * 2, 270, 90);
            topPath.AddLine(Width - 1, Ui.Radius, Width - 1, Ui.HeaderH);
            topPath.AddLine(0, Ui.HeaderH, 0, Ui.Radius);
            topPath.CloseFigure();
            using var hdrBrush = new SolidBrush(Theme.HeaderTop);
            g.FillPath(hdrBrush, topPath);

            using var linePen = new Pen(Theme.Border, 1);
            g.DrawLine(linePen, 0, Ui.HeaderH, Width, Ui.HeaderH);

            using var borderPen = new Pen(Theme.Border, 1);
            g.DrawPath(borderPen, bg);
        }

        #endregion

        #region 图标

        private static Bitmap? _logoBmp;

        /// <summary>托盘/标题栏用的 32x32 位图（只加载一次）</summary>
        private static Bitmap LogoBitmap()
        {
            if (_logoBmp != null) return _logoBmp;

            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using var s = asm.GetManifestResourceStream("KmaoLink.logo.ico");
                if (s != null)
                {
                    using var ico = new Icon(s);
                    using var src = ico.ToBitmap();
                    var bmp = new Bitmap(32, 32);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.Clear(Color.Transparent);
                        g.DrawImage(src, new Rectangle(0, 0, 32, 32));
                    }
                    return _logoBmp = bmp;
                }
            }
            catch (Exception ex)
            {
                Logger.Write($"加载内嵌图标失败，使用矢量回退: {ex.Message}");
            }

            return _logoBmp = DrawBluetoothGlyph(32);
        }

        /// <summary>矢量绘制的蓝牙标志，保证没有内嵌资源时也不会出现空白图标</summary>
        private static Bitmap DrawBluetoothGlyph(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var pen = new Pen(Theme.Accent, 2.5f);
                int c = size / 2;
                g.DrawLine(pen, c, 4, c, size - 4);
                g.DrawLine(pen, c - 5, c - 3, c + 5, c + 3);
                g.DrawLine(pen, c - 5, c + 1, c + 5, c - 5);
                g.DrawLine(pen, c, 4, c + 5, c - 5);
                g.DrawLine(pen, c, size - 4, c + 5, c + 3);
            }
            return bmp;
        }

        private Icon TrayIcon(bool on)
        {
            if (on) return _iconOn ??= BuildTrayIcon(true);
            return _iconOff ??= BuildTrayIcon(false);
        }

        /// <summary>
        /// 窗口 / 任务栏图标：始终是原始彩色图标，不跟着蓝牙开关状态变。
        /// 应用图标是「身份」，不该像托盘那样区分开/关。
        /// </summary>
        private Icon AppIcon() => _iconOn ??= BuildTrayIcon(true);

        private Icon BuildTrayIcon(bool on)
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);

                var logo = LogoBitmap();
                if (on)
                {
                    g.DrawImage(logo, 0, 0, 32, 32);
                }
                else
                {
                    // 蓝牙关闭：灰度 + 半透明
                    using var ia = new ImageAttributes();
                    ia.SetColorMatrix(new ColorMatrix(new[]
                    {
                        new float[] { .3f,  .3f,  .3f,  0, 0 },
                        new float[] { .59f, .59f, .59f, 0, 0 },
                        new float[] { .11f, .11f, .11f, 0, 0 },
                        new float[] { 0,    0,    0,    .45f, 0 },
                        new float[] { 0,    0,    0,    0, 1 }
                    }));
                    g.DrawImage(logo, new Rectangle(0, 0, 32, 32), 0, 0, 32, 32, GraphicsUnit.Pixel, ia);
                }
            }

            // Icon.FromHandle 持有非托管句柄，必须由返回的 Icon 在 Dispose 时释放
            return Icon.FromHandle(bmp.GetHicon());
        }

        #endregion

        #region 窗口管理

        private void ShowWin()
        {
            Show();
            WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            _fade = 0;
            StartAnim();
        }

        /// <summary>一键把设备清单写进日志并打开目录，方便排查连接失败</summary>
        private async Task WriteDiagnostics()
        {
            try
            {
                await _bt.DumpDiagnosticsAsync();
                _trayIcon.ShowBalloonTip(2500, "KmaoLink",
                    "诊断信息已写入 debug.log", ToolTipIcon.Info);
                Logger.OpenLogFolder();
            }
            catch (Exception ex)
            {
                Logger.Error("写入诊断日志失败", ex);
            }
        }

        private void ToggleAutoStart()
        {
            bool on = AutoStartManager.ToggleAutoStart();
            SettingsManager.Update(s => s.AutoStart = on);
            _trayIcon.ShowBalloonTip(1500, "蓝牙管理",
                on ? "已设置开机自启" : "已取消开机自启", ToolTipIcon.Info);
        }

        private void ExitApp()
        {
            _refreshTimer.Stop();
            _animTimer.Stop();
            _trayIcon.Visible = false;
            Application.Exit();
        }

        private void LoadCfg()
        {
            var cfg = SettingsManager.Load();
            _lastDevice = cfg.LastDevice ?? "";
            _alwaysOnTop = cfg.AlwaysOnTop;
            _startToTray = cfg.StartToTray;
            TopMost = _alwaysOnTop;

            if (cfg.WindowWidth >= Ui.MinW && cfg.WindowWidth <= Ui.MaxW)
            {
                _w = cfg.WindowWidth;
                Width = _w;
            }

            // 只有用户手动调整过高度才恢复
            if (cfg.WindowHeight >= Ui.MinH)
            {
                _manualHeight = true;
                Height = Math.Min(cfg.WindowHeight, Ui.MaxH);
                _targetH = Height;
            }

            var pos = SettingsManager.GetSavedPosition();
            if (pos.HasValue)
            {
                Location = pos.Value;
            }
            else
            {
                var s = Screen.PrimaryScreen;
                if (s != null)
                    Location = new Point(s.WorkingArea.Width - _w - 20, s.WorkingArea.Height - Ui.HeaderH - 20);
            }

            if (cfg.AutoStart) AutoStartManager.SetAutoStart(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            UpdateFormRegion();
            if (_startToTray) Hide();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            else base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _bt.RadioStateChanged -= OnRadioStateChanged;
                _bt.Dispose();
                SingleInstance.ShowRequested -= _showRequestedHandler;

                _refreshTimer.Dispose();
                _animTimer.Dispose();
                _trayIcon.Dispose();

                // 托盘/窗体图标用的是 FromHandle 创建的非托管句柄，必须显式释放
                _iconOn?.Dispose();
                _iconOff?.Dispose();

                _logoBmp?.Dispose();
                _logoBmp = null;

                Region?.Dispose();
            }
            base.Dispose(disposing);
        }

        #endregion
    }
}
