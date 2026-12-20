using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal class MainForm : Form
    {
        private const int DesignWidth = 420;
        private const int DesignHeight = 678;

        private readonly AppController _controller = new AppController();

        public AppController Controller { get { return _controller; } }
        private ToggleSwitch _toggle;
        private Segmented _mode;
        private Segmented _locate;
        private FlatSlider _smooth, _secondSlider, _pressure;
        private FlatButton _settingsButton, _testButton;
        private System.Windows.Forms.Timer _timer;
        private NotifyIcon _tray;
        private float _s = 1f;
        private bool _reallyClose;
        private string _toast = "";
        private DateTime _toastUntil = DateTime.MinValue;
        private bool _designerReady;
        private bool _syncing;
        private readonly bool _startHidden;

        private TrayState _lastTrayState = (TrayState)(-1);
        private string _lastTrayText = "";
        private string _lastPaintKey = "";

        public MainForm() : this(false) { }

        public MainForm(bool startHidden)
        {
            _startHidden = startHidden;
            Text = "触控板数位板";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Background;
            DoubleBuffered = true;
            KeyPreview = true;
            ShowInTaskbar = true;
            AutoScaleMode = AutoScaleMode.None;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (Graphics g = CreateGraphics()) _s = g.DpiX / 96f;
            ClientSize = new Size((int)Math.Round(DesignWidth * _s), (int)Math.Round(DesignHeight * _s));
            ApplyCorners();
            BuildControls();
            LayoutControls();
            _designerReady = true;

            _controller.HotkeyWindow = Handle;
            _controller.ReloadHotkeys();
            CreateTray();
            BuildTimer();

            _controller.StateChanged += OnControllerState;
            _controller.Message += OnControllerMessage;
            _controller.Settings.MonitorIndex = Math.Max(0, _controller.Settings.MonitorIndex);

            if (_controller.HasHotkeyConflict)
            {
                _toast = "有快捷键被其它程序占用，可在「更多设置」里改";
                _toastUntil = DateTime.Now.AddSeconds(6);
            }
            Sync(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ClientSize = new Size((int)Math.Round(DesignWidth * _s), (int)Math.Round(DesignHeight * _s));
            _controller.Start();
            if (_controller.Settings.StartEnabled) _controller.SetEnabled(true);
            if (_startHidden) { Hide(); return; }
            Sync(true);
        }

        private void ApplyCorners()
        {
            try
            {
                int pref = 2; // DWMWCP_ROUND
                Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                int dark = 1;
                Native.DwmSetWindowAttribute(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            }
            catch { }
        }

        private double SecondSliderValueFromSettings()
        {
            if (_controller.Settings.MappingMode == 0)
                return _controller.Settings.Margin / 0.15;
            return (_controller.Settings.RelativeSensitivity - 0.3) / 2.7;
        }

        private void BuildControls()
        {
            _toggle = new ToggleSwitch();
            _toggle.BackColor = Theme.Card;
            _toggle.CheckedChanged += delegate { if (_syncing) return; ToggleEnabled(); };
            Controls.Add(_toggle);

            _mode = new Segmented();
            _mode.BackColor = Theme.Background;
            _mode.Items = new string[] { "笔（Windows Ink）", "鼠标（兼容）" };
            _mode.SelectedIndex = _controller.Settings.Mode;
            _mode.SelectedChanged += delegate
            {
                if (_syncing) return;
                _controller.SwitchMode(_mode.SelectedIndex);
                Sync(true);
            };
            Controls.Add(_mode);

            _locate = new Segmented();
            _locate.BackColor = Theme.Background;
            _locate.Items = new string[] { "绝对（整块映射）", "相对（可抬手换位）" };
            _locate.SelectedIndex = _controller.Settings.MappingMode;
            _locate.SelectedChanged += delegate
            {
                if (_syncing) return;
                _controller.Settings.MappingMode = _locate.SelectedIndex;
                _controller.ReleasePointer(false);
                _controller.ApplyTarget();
                _controller.Settings.Save();
                Sync(true);
            };
            Controls.Add(_locate);

            _smooth = NewSlider(_controller.Settings.Smoothing);
            _smooth.ValueChanged += delegate
            {
                if (_syncing) return;
                _controller.Settings.Smoothing = _smooth.Value;
                _controller.ApplySmoothing();
                Invalidate();
            };
            _smooth.ValueCommitted += delegate { if (!_syncing) _controller.Settings.Save(); };
            Controls.Add(_smooth);

            _secondSlider = NewSlider(SecondSliderValueFromSettings());
            _secondSlider.ValueChanged += delegate
            {
                if (_syncing) return;
                if (_controller.Settings.MappingMode == 0)
                {
                    _controller.Settings.Margin = _secondSlider.Value * 0.15;
                    _controller.ApplyTarget();
                }
                else
                {
                    _controller.Settings.RelativeSensitivity = 0.3 + _secondSlider.Value * 2.7;
                }
                Invalidate();
            };
            _secondSlider.ValueCommitted += delegate { if (!_syncing) _controller.Settings.Save(); };
            Controls.Add(_secondSlider);

            _pressure = NewSlider(_controller.Settings.FixedPressure / 1024.0);
            _pressure.ValueChanged += delegate
            {
                if (_syncing) return;
                _controller.Settings.FixedPressure = Math.Max(1, (int)Math.Round(_pressure.Value * 1024));
                Invalidate();
            };
            _pressure.ValueCommitted += delegate { if (!_syncing) _controller.Settings.Save(); };
            Controls.Add(_pressure);

            _settingsButton = new FlatButton();
            _settingsButton.Text = "更多设置";
            _settingsButton.BackColor = Theme.Background;
            _settingsButton.DesignHeight = 34f;
            _settingsButton.Click += delegate { OpenSettings(); };
            Controls.Add(_settingsButton);

            _testButton = new FlatButton();
            _testButton.Text = "自检";
            _testButton.BackColor = Theme.Background;
            _testButton.DesignHeight = 34f;
            _testButton.Click += delegate { OpenSelfTest(); };
            Controls.Add(_testButton);
        }

        private FlatSlider NewSlider(double value)
        {
            FlatSlider s = new FlatSlider();
            s.BackColor = Theme.Background;
            s.Value = Math.Max(0, Math.Min(1, value));
            return s;
        }

        private int S(int value) { return (int)Math.Round(value * _s); }

        private void LayoutControls()
        {
            _toggle.Bounds = new Rectangle(S(26), S(100), S(62), S(34));
            _mode.Bounds = new Rectangle(S(16), S(268), S(388), S(38));
            _locate.Bounds = new Rectangle(S(16), S(338), S(388), S(38));
            _smooth.Bounds = new Rectangle(S(16), S(412), S(388), S(26));
            _secondSlider.Bounds = new Rectangle(S(16), S(468), S(388), S(26));
            _pressure.Bounds = new Rectangle(S(16), S(524), S(388), S(26));
            _settingsButton.Bounds = new Rectangle(S(210), S(602), S(94), S(34));
            _testButton.Bounds = new Rectangle(S(312), S(602), S(92), S(34));
        }

        private void CreateTray()
        {
            _tray = new NotifyIcon();
            _tray.Icon = TrayIcon.Build(TrayState.Off);
            _tray.Text = "触控板数位板";
            _tray.Visible = true;
            _tray.DoubleClick += delegate { RestoreWindow(); };

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem miShow = new ToolStripMenuItem("显示窗口");
            miShow.Click += delegate { RestoreWindow(); };

            ToolStripMenuItem miToggle = new ToolStripMenuItem("开启数位板");
            miToggle.Click += delegate { ToggleEnabled(); };

            ToolStripMenuItem miPause = new ToolStripMenuItem("暂停画笔（临时用鼠标）");
            miPause.Click += delegate { _controller.ToggleSuspended(); Sync(true); };

            ToolStripMenuItem miAbs = new ToolStripMenuItem("绝对定位（整块映射）");
            miAbs.Click += delegate
            {
                _controller.Settings.MappingMode = 0;
                _controller.ReleasePointer(false);
                _controller.ApplyTarget();
                _controller.Settings.Save();
                Sync(true);
            };

            ToolStripMenuItem miRel = new ToolStripMenuItem("相对定位（可抬手换位）");
            miRel.Click += delegate
            {
                _controller.Settings.MappingMode = 1;
                _controller.ReleasePointer(false);
                _controller.ApplyTarget();
                _controller.Settings.Save();
                Sync(true);
            };

            ToolStripMenuItem miSettings = new ToolStripMenuItem("更多设置…");
            miSettings.Click += delegate { RestoreWindow(); OpenSettings(); };

            ToolStripMenuItem miTest = new ToolStripMenuItem("自检…");
            miTest.Click += delegate { RestoreWindow(); OpenSelfTest(); };

            ToolStripMenuItem miExit = new ToolStripMenuItem("退出");
            miExit.Click += delegate { ExitApp(); };

            menu.Items.Add(miShow);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miToggle);
            menu.Items.Add(miPause);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miAbs);
            menu.Items.Add(miRel);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miSettings);
            menu.Items.Add(miTest);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miExit);

            menu.Opening += delegate
            {
                miToggle.Checked = _controller.Enabled;
                miPause.Enabled = _controller.Enabled;
                miPause.Checked = _controller.Enabled && _controller.Suspended;
                miAbs.Checked = _controller.Settings.MappingMode == 0;
                miRel.Checked = _controller.Settings.MappingMode == 1;
            };

            _tray.ContextMenuStrip = menu;
        }

        private void BuildTimer()
        {
            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 100;
            _timer.Tick += delegate
            {
                _controller.Maintain();
                if (_toast.Length > 0 && DateTime.Now > _toastUntil) _toast = "";
                Sync(false);
            };
            _timer.Start();
        }

        private void OnControllerState()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(OnControllerState)); return; }
            Sync(true);
        }

        private void OnControllerMessage(string text)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action<string>(OnControllerMessage), text); return; }
            _toast = text;
            _toastUntil = DateTime.Now.AddSeconds(4);
            Sync(true);
        }

        private void Sync(bool forcePaint)
        {
            if (!_designerReady || _syncing || IsDisposed) return;
            _syncing = true;
            try { SyncCore(forcePaint); }
            finally { _syncing = false; }
        }

        private void SyncCore(bool forcePaint)
        {
            bool enabled = _controller.Enabled;
            bool suspended = enabled && _controller.Suspended;

            if (_toggle.Checked != enabled) _toggle.Checked = enabled;
            if (_mode.SelectedIndex != _controller.Settings.Mode)
                _mode.SelectedIndex = _controller.Settings.Mode;
            if (_locate.SelectedIndex != _controller.Settings.MappingMode)
                _locate.SelectedIndex = _controller.Settings.MappingMode;

            double expectedSmooth = _controller.Settings.Smoothing;
            if (Math.Abs(_smooth.Value - expectedSmooth) > 0.002)
                _smooth.Value = expectedSmooth;

            double expectedSecond = SecondSliderValueFromSettings();
            if (Math.Abs(_secondSlider.Value - expectedSecond) > 0.002)
                _secondSlider.Value = expectedSecond;

            double expectedPressure = _controller.Settings.FixedPressure / 1024.0;
            if (Math.Abs(_pressure.Value - expectedPressure) > 0.002)
                _pressure.Value = expectedPressure;

            _pressure.Dimmed = _controller.Settings.Mode != 0;

            if (_tray != null)
            {
                TrayState trayState = !enabled ? TrayState.Off : (suspended ? TrayState.Paused : TrayState.Active);
                if (trayState != _lastTrayState)
                {
                    _tray.Icon = TrayIcon.Build(trayState);
                    _lastTrayState = trayState;
                }
                string state = !enabled ? "已关闭" : (suspended ? "已暂停" : "已开启");
                string text = "触控板数位板 · " + state;
                if (text.Length > 63) text = text.Substring(0, 63);
                if (text != _lastTrayText)
                {
                    _tray.Text = text;
                    _lastTrayText = text;
                }
            }

            bool noFrameWarn = enabled && !suspended && _controller.Device != null &&
                               !_controller.ReceivedAnyFrame && _controller.SecondsSinceEnable > 2.5;
            string paintKey = (enabled ? "1" : "0") + (suspended ? "1" : "0") +
                              (_controller.HasContact ? "1" : "0") +
                              (_controller.HasHotkeyConflict ? "1" : "0") +
                              (noFrameWarn ? "1" : "0") + "|" +
                              _controller.ReportsPerSecond + "|" + _controller.ContactCount + "|" +
                              _controller.Settings.Mode + "|" + _controller.Settings.MappingMode + "|" +
                              _controller.Settings.PressureMode + "|" + (_controller.Settings.HoverMode ? "1" : "0") + "|" +
                              _controller.DeviceName + "|" + _controller.TargetSummary() + "|" + _toast;

            if (forcePaint || paintKey != _lastPaintKey)
            {
                _lastPaintKey = paintKey;
                Invalidate();
            }
        }

        private void ToggleEnabled()
        {
            bool target = !_controller.Enabled;
            _controller.SetEnabled(target);
            if (target && _controller.LastError.Length > 0 && !_controller.Enabled)
            {
                _toast = _controller.LastError;
                _toastUntil = DateTime.Now.AddSeconds(5);
            }
            Sync(true);
        }

        private void OpenSettings()
        {
            using (SettingsDialog dialog = new SettingsDialog(_controller))
            {
                dialog.ShowDialog(this);
            }
            Sync(true);
        }

        private void OpenSelfTest()
        {
            using (SelfTestDialog dialog = new SelfTestDialog(_controller))
            {
                dialog.ShowDialog(this);
            }
            Sync(true);
        }

        public void RestoreWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            Sync(true);
        }

        private void ExitApp()
        {
            _reallyClose = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // our own title bar closes the form programmatically, which reports
            // CloseReason.None, and a posted WM_CLOSE reports TaskManagerClosing -
            // only an explicit "exit" or a system shutdown may really quit
            bool mayHide = e.CloseReason != CloseReason.WindowsShutDown;
            AppPaths.Log("closing: reason=" + e.CloseReason + " mayHide=" + mayHide +
                         " really=" + _reallyClose + " tray=" + _controller.Settings.MinimizeToTray);
            if (!_reallyClose && _controller.Settings.MinimizeToTray && mayHide)
            {
                e.Cancel = true;
                Hide();
                if (_tray != null)
                    _tray.ShowBalloonTip(1500, "触控板数位板", "已最小化到托盘，按 " + _controller.HotkeyText() + " 随时开关。", ToolTipIcon.Info);
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; }
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            _controller.Dispose();
            base.OnFormClosed(e);
        }

        // ------------------------------------------------------------ interaction

        private Rectangle TitleMinimize { get { return new Rectangle(S(352), S(8), S(30), S(30)); } }
        private Rectangle TitleClose { get { return new Rectangle(S(384), S(8), S(30), S(30)); } }

        private int _titleHover = -1;

        protected override void WndProc(ref Message m)
        {
            if (Program.ShowWindowMessage != 0 && m.Msg == Program.ShowWindowMessage)
            {
                RestoreWindow();
                return;
            }
            if (m.Msg == 0x0084) // WM_NCHITTEST
            {
                int lp = m.LParam.ToInt32();
                int sx = (short)(lp & 0xFFFF);
                int sy = (short)((lp >> 16) & 0xFFFF);
                Point p = PointToClient(new Point(sx, sy));
                if (p.Y < S(48))
                {
                    if (TitleMinimize.Contains(p) || TitleClose.Contains(p)) { m.Result = (IntPtr)1; return; }
                    m.Result = (IntPtr)2; // HTCAPTION
                    return;
                }
            }
            else if (m.Msg == Native.WM_HOTKEY)
            {
                _controller.HandleHotkey(m.WParam.ToInt32() - 0x5100);
                Sync(true);
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int hover = TitleClose.Contains(e.Location) ? 2 : (TitleMinimize.Contains(e.Location) ? 1 : -1);
            if (hover != _titleHover) { _titleHover = hover; Invalidate(new Rectangle(S(340), 0, S(80), S(48))); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_titleHover != -1) { _titleHover = -1; Invalidate(new Rectangle(S(340), 0, S(80), S(48))); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                if (TitleClose.Contains(e.Location)) { Close(); return; }
                if (TitleMinimize.Contains(e.Location)) { WindowState = FormWindowState.Minimized; return; }
            }
            base.OnMouseDown(e);
        }

        // ------------------------------------------------------------ painting

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Background);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(_s, _s);

            DrawTitleBar(g);
            DrawCard(g);
            DrawSections(g);
            DrawFooter(g);
        }

        private void DrawTitleBar(Graphics g)
        {
            DrawLogo(g);

            using (Font f = Theme.Font(10.5f, FontStyle.Bold))
                Theme.Label(g, "触控板数位板", f, Theme.Text, 56, 16);

            DrawGlyph(g, TitleMinimize, _titleHover == 1, false);
            DrawGlyph(g, TitleClose, _titleHover == 2, true);
        }

        private void DrawLogo(Graphics g)
        {
            RectangleF r = new RectangleF(16, 13, 30, 30);
            using (GraphicsPath path = Theme.Round(r, 9f))
            using (LinearGradientBrush b = new LinearGradientBrush(r, Color.FromArgb(86, 148, 255), Color.FromArgb(58, 106, 214), 45f))
                g.FillPath(b, path);

            using (Pen pen = new Pen(Color.White, 2.4f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, 24f, 31f, 35f, 20f);
            }
            using (SolidBrush b = new SolidBrush(Color.White))
                g.FillEllipse(b, 33.2f, 18.2f, 3.4f, 3.4f);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(210, 255, 255, 255)))
                g.FillRectangle(b, 22.5f, 33.0f, 10f, 2.0f);
        }

        private void DrawGlyph(Graphics g, Rectangle logical, bool hover, bool close)
        {
            Rectangle r = new Rectangle((int)(logical.X / _s), (int)(logical.Y / _s), (int)(logical.Width / _s), (int)(logical.Height / _s));
            if (hover)
            {
                using (GraphicsPath p = Theme.Round(new RectangleF(r.X + 3, r.Y + 3, r.Width - 6, r.Height - 6), 7f))
                using (SolidBrush b = new SolidBrush(close ? Color.FromArgb(196, 62, 62) : Color.FromArgb(46, 52, 65)))
                    g.FillPath(b, p);
            }
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            using (Pen pen = new Pen(hover ? Color.White : Theme.Muted, 1.3f))
            {
                if (close)
                {
                    g.DrawLine(pen, cx - 4, cy - 4, cx + 4, cy + 4);
                    g.DrawLine(pen, cx + 4, cy - 4, cx - 4, cy + 4);
                }
                else
                {
                    g.DrawLine(pen, cx - 5, cy + 4, cx + 5, cy + 4);
                }
            }
        }

        private void DrawCard(Graphics g)
        {
            RectangleF card = new RectangleF(12, 54, 396, 182);
            using (GraphicsPath p = Theme.Round(card, 14f))
            {
                using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
                using (Pen pen = new Pen(Theme.CardBorder, 1f)) g.DrawPath(pen, p);
            }

            using (Font f = Theme.Font(10f, FontStyle.Bold))
                Theme.Label(g, "触控板 → 数位板", f, Theme.Text, 26, 68);

            bool enabled = _controller.Enabled;
            bool suspended = enabled && _controller.Suspended;

            // Live contact indicator dot (top-right of card header, always unobstructed)
            if (enabled && !suspended)
            {
                if (_controller.HasContact)
                {
                    using (SolidBrush glow = new SolidBrush(Color.FromArgb(75, Theme.Good)))
                        g.FillEllipse(glow, 381, 70, 14, 14);
                    using (SolidBrush dot = new SolidBrush(Theme.Good))
                        g.FillEllipse(dot, 384, 73, 8, 8);
                }
                else
                {
                    using (SolidBrush dot = new SolidBrush(Color.FromArgb(58, 66, 82)))
                        g.FillEllipse(dot, 385, 74, 6, 6);
                }
            }

            string state = !enabled ? "已关闭" : (suspended ? "已暂停 · 鼠标" : (_controller.Device == null ? "未就绪" : "已开启"));
            Color stateColor = !enabled ? Theme.Muted : (suspended ? Theme.Warn : (_controller.Device == null ? Theme.Warn : Theme.Good));

            using (Font f = Theme.Font(suspended ? 13.5f : 15f, FontStyle.Bold))
                Theme.Label(g, state, f, stateColor, 100, 100);

            string sub;
            if (_toast.Length > 0)
                sub = _toast;
            else if (!enabled)
                sub = "按 " + _controller.HotkeyText() + " 或点左侧开关";
            else if (suspended)
                sub = "触控板已交还鼠标 · 按 " + _controller.PauseHotkeyText() + " 继续画";
            else if (_controller.Device == null)
                sub = "没有检测到触控板";
            else if (!_controller.ReceivedAnyFrame && _controller.SecondsSinceEnable > 2.5)
                sub = "未收到触控板报文 —— 请用手指在触控板上滑动";
            else if (_controller.ReportsPerSecond == 0)
                sub = _controller.Settings.HoverMode ? "就绪 · 悬停移动，按压落笔" : "就绪 · 等待手指";
            else
                sub = _controller.ReportsPerSecond + " 次/秒 · 触点 " + _controller.ContactCount +
                      (_controller.Settings.Mode == 0 ? " · 笔" : " · 鼠标");

            bool warnSub = _toast.Length > 0 ||
                           (enabled && !suspended && _controller.Device != null &&
                            !_controller.ReceivedAnyFrame && _controller.SecondsSinceEnable > 2.5);
            using (Font f = Theme.Font(8.6f, FontStyle.Regular))
                Theme.Label(g, sub, f, warnSub ? Theme.Warn : Theme.Muted, 100, 132);

            using (Pen pen = new Pen(Theme.CardBorder, 1f))
                g.DrawLine(pen, 26, 166, 394, 166);

            using (Font f = Theme.Font(8.4f, FontStyle.Regular))
            {
                Theme.Label(g, "设备", f, Theme.Dim, 26, 178);
                Theme.Label(g, _controller.DeviceName, f, Color.FromArgb(196, 203, 216), 70, 178);

                Theme.Label(g, "区域", f, Theme.Dim, 26, 202);
                string area = _controller.TargetSummary();
                if (_controller.Settings.HoverMode) area += " · 悬停按压";
                Theme.Label(g, area, f, Color.FromArgb(164, 174, 192), 70, 202);
            }
        }

        private void DrawSections(Graphics g)
        {
            using (Font labelFont = Theme.Font(8.8f, FontStyle.Regular))
            {
                Theme.Label(g, "模式", labelFont, Theme.Muted, 16, 250);
                Theme.Label(g, "定位", labelFont, Theme.Muted, 16, 320);

                // Slider 1: Smoothing
                int smoothPct = (int)Math.Round(_smooth.Value * 100);
                DrawSliderHeader(g, "平滑", smoothPct == 0 ? "原始" : (smoothPct + "%"), 390, labelFont, false);

                // Slider 2: Margin (absolute) OR Sensitivity (relative)
                if (_controller.Settings.MappingMode == 0)
                {
                    int marginPct = (int)Math.Round(_controller.Settings.Margin * 100);
                    DrawSliderHeader(g, "边缘留白", marginPct + "%", 446, labelFont, false);
                }
                else
                {
                    string sensText = _controller.Settings.RelativeSensitivity.ToString("0.0") + "×";
                    DrawSliderHeader(g, "移动灵敏度", sensText, 446, labelFont, false);
                }

                // Slider 3: Pressure
                bool mouseMode = _controller.Settings.Mode != 0;
                string pLabel = mouseMode ? "压感强度（鼠标模式无压感）"
                              : (_controller.Settings.PressureMode == 2 ? "压感增益（硬件压感）"
                              : (_controller.Settings.PressureMode == 1 ? "压感强度（跟随笔速）" : "压感强度"));
                int pPct = (int)Math.Round(_pressure.Value * 100);
                DrawSliderHeader(g, pLabel, mouseMode ? "-" : (pPct + "%"), 502, labelFont, mouseMode);
            }
        }

        private void DrawSliderHeader(Graphics g, string name, string valueText, float y, Font labelFont, bool dimmed)
        {
            Theme.Label(g, name, labelFont, dimmed ? Theme.Dim : Theme.Muted, 16, y);
            using (Font valueFont = Theme.Font(8.8f, FontStyle.Bold))
                Theme.TextRight(g, valueText, valueFont, dimmed ? Theme.Dim : Color.FromArgb(170, 178, 194), 404, y);
        }

        private void DrawFooter(Graphics g)
        {
            using (Font f = Theme.Font(8.1f, FontStyle.Regular))
            {
                Color ok = Theme.Dim;
                Color bad = Theme.Warn;

                string s1 = _controller.HotkeyText() + " 开关";
                string s2 = _controller.PauseHotkeyText() + " 暂停";
                string s3 = _controller.MappingHotkeyText() + " 换定位";
                string s4 = _controller.ModeHotkeyText() + " 换模式";

                Theme.Label(g, s1, f, _controller.HotkeyOk[AppController.HkToggle] ? ok : bad, 16, 560);
                Theme.Label(g, s2, f, _controller.HotkeyOk[AppController.HkPause] ? ok : bad, 212, 560);
                Theme.Label(g, s3, f, _controller.HotkeyOk[AppController.HkMapping] ? ok : bad, 16, 576);
                Theme.Label(g, s4, f, _controller.HotkeyOk[AppController.HkMode] ? ok : bad, 212, 576);
            }

            using (Font f = Theme.Font(7.4f, FontStyle.Regular))
                Theme.TextCenter(g, "Made by LinJC with DeepSeek HARNESS · v1.1", f,
                    Color.FromArgb(84, 92, 108), new RectangleF(0, 648, DesignWidth, 14));
        }
    }
}
