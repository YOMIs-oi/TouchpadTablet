using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal class MainForm : Form
    {
        private const int DesignWidth = 420;
        private const int DesignHeight = 664;

        private readonly AppController _controller = new AppController();

        public AppController Controller { get { return _controller; } }
        private ToggleSwitch _toggle;
        private Segmented _mode;
        private Segmented _locate;
        private FlatSlider _smooth, _margin, _pressure;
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

            bool conflict = false;
            for (int i = 1; i <= 4; i++) if (!_controller.HotkeyOk[i]) conflict = true;
            if (conflict)
            {
                _toast = "有快捷键被其它程序占用，可在「更多设置」里改";
                _toastUntil = DateTime.Now.AddSeconds(6);
            }
            Sync();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ClientSize = new Size((int)Math.Round(DesignWidth * _s), (int)Math.Round(DesignHeight * _s));
            _controller.Start();
            if (_startHidden) { Hide(); return; }
            if (_controller.Settings.StartEnabled) _controller.SetEnabled(true);
            Sync();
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
                Sync();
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
                _controller.ApplyTarget();
                _controller.Settings.Save();
                Invalidate();
            };
            Controls.Add(_locate);

            _smooth = NewSlider(_controller.Settings.Smoothing);
            _smooth.ValueChanged += delegate
            {
                _controller.Settings.Smoothing = _smooth.Value;
                _controller.ApplySmoothing();
                _controller.Settings.Save();
                Invalidate();
            };
            Controls.Add(_smooth);

            _margin = NewSlider((_controller.Settings.Margin - 0.0) / 0.15);
            _margin.ValueChanged += delegate
            {
                _controller.Settings.Margin = _margin.Value * 0.15;
                _controller.ApplyTarget();
                _controller.Settings.Save();
                Invalidate();
            };
            Controls.Add(_margin);

            _pressure = NewSlider(_controller.Settings.FixedPressure / 1024.0);
            _pressure.ValueChanged += delegate
            {
                _controller.Settings.FixedPressure = (int)Math.Round(_pressure.Value * 1024);
                _controller.Settings.Save();
                Invalidate();
            };
            Controls.Add(_pressure);

            _settingsButton = new FlatButton();
            _settingsButton.Text = "更多设置";
            _settingsButton.BackColor = Theme.Background;
            _settingsButton.Click += delegate { OpenSettings(); };
            Controls.Add(_settingsButton);

            _testButton = new FlatButton();
            _testButton.Text = "自检";
            _testButton.BackColor = Theme.Background;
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
            _toggle.Bounds = new Rectangle(S(26), S(104), S(62), S(34));
            _mode.Bounds = new Rectangle(S(16), S(260), S(388), S(38));
            _locate.Bounds = new Rectangle(S(16), S(330), S(388), S(38));
            _smooth.Bounds = new Rectangle(S(16), S(404), S(388), S(26));
            _margin.Bounds = new Rectangle(S(16), S(460), S(388), S(26));
            _pressure.Bounds = new Rectangle(S(16), S(516), S(388), S(26));
            _settingsButton.Bounds = new Rectangle(S(210), S(590), S(94), S(34));
            _testButton.Bounds = new Rectangle(S(312), S(590), S(92), S(34));
        }

        private void RegisterHotkey()
        {
            _controller.HotkeyWindow = Handle;
            _controller.ReloadHotkeys();
        }

        private void CreateTray()
        {
            _tray = new NotifyIcon();
            _tray.Icon = TrayIcon.Build(false);
            _tray.Text = "触控板数位板";
            _tray.Visible = true;
            _tray.DoubleClick += delegate { RestoreWindow(); };

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("显示窗口", null, delegate { RestoreWindow(); });
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem toggle = new ToolStripMenuItem("开启 / 关闭");
            toggle.Click += delegate { ToggleEnabled(); };
            menu.Items.Add(toggle);
            ToolStripMenuItem pause = new ToolStripMenuItem("暂停画笔（临时用鼠标）");
            pause.Click += delegate { _controller.ToggleSuspended(); Sync(); };
            menu.Items.Add(pause);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { ExitApp(); });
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
                Sync();
            };
            _timer.Start();
        }

        private void OnControllerState()
        {
            if (InvokeRequired) { BeginInvoke(new Action(OnControllerState)); return; }
            Sync();
        }

        private void OnControllerMessage(string text)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(OnControllerMessage), text); return; }
            _toast = text;
            _toastUntil = DateTime.Now.AddSeconds(4);
            Invalidate();
        }

        private void Sync()
        {
            if (!_designerReady || _syncing) return;
            _syncing = true;
            try { SyncCore(); }
            finally { _syncing = false; }
        }

        private void SyncCore()
        {
            bool enabled = _controller.Enabled;
            if (_toggle.Checked != enabled) _toggle.Checked = enabled;

            if (_mode.SelectedIndex != _controller.Settings.Mode)
                _mode.SelectedIndex = _controller.Settings.Mode;
            if (_locate.SelectedIndex != _controller.Settings.MappingMode)
                _locate.SelectedIndex = _controller.Settings.MappingMode;

            if (_tray != null)
            {
                _tray.Icon = TrayIcon.Build(enabled && !_controller.Suspended);
                string state = !enabled ? "已关闭" : (_controller.Suspended ? "已暂停" : "已开启");
                string text = "触控板数位板 · " + state;
                if (text.Length > 63) text = text.Substring(0, 63);
                _tray.Text = text;
            }
            Invalidate();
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
            Sync();
        }

        private void OpenSettings()
        {
            using (SettingsDialog dialog = new SettingsDialog(_controller))
            {
                dialog.ShowDialog(this);
            }
            _toggle.Checked = _controller.Enabled;
            _mode.SelectedIndex = _controller.Settings.Mode;
            _smooth.Value = _controller.Settings.Smoothing;
            _margin.Value = _controller.Settings.Margin / 0.15;
            _pressure.Value = _controller.Settings.FixedPressure / 1024.0;
            Sync();
        }

        private void OpenSelfTest()
        {
            using (SelfTestDialog dialog = new SelfTestDialog(_controller))
            {
                dialog.ShowDialog(this);
            }
            Sync();
        }

        private void RestoreWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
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
            if (_timer != null) _timer.Stop();
            if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
            _controller.Dispose();
            base.OnFormClosed(e);
        }

        // ------------------------------------------------------------ interaction

        private Rectangle TitleMinimize { get { return new Rectangle(S(352), S(8), S(30), S(30)); } }
        private Rectangle TitleClose { get { return new Rectangle(S(384), S(8), S(30), S(30)); } }

        private int _titleHover = -1;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084) // WM_NCHITTEST
            {
                Point p = PointToClient(new Point(m.LParam.ToInt32() & 0xFFFF, (m.LParam.ToInt32() >> 16) & 0xFFFF));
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
                Sync();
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
            if (TitleClose.Contains(e.Location)) { Close(); return; }
            if (TitleMinimize.Contains(e.Location)) { WindowState = FormWindowState.Minimized; return; }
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
            DrawLogo(g, S: 16, y: 14);

            using (Font f = Theme.Font(10.5f, FontStyle.Bold))
                Theme.Label(g, "触控板数位板", f, Theme.Text, 60, 15);

            // minimise / close
            DrawGlyph(g, TitleMinimize, _titleHover == 1, false);
            DrawGlyph(g, TitleClose, _titleHover == 2, true);
        }

        private void DrawLogo(Graphics g, int S, int y)
        {
            RectangleF r = new RectangleF(16, 13, 30, 30);
            using (LinearGradientBrush b = new LinearGradientBrush(r, Color.FromArgb(86, 148, 255), Color.FromArgb(58, 106, 214), 45f))
                g.FillPath(b, Theme.Round(r, 9f));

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
            RectangleF card = new RectangleF(12, 54, 396, 172);
            using (GraphicsPath p = Theme.Round(card, 14f))
            {
                using (SolidBrush b = new SolidBrush(Theme.Card)) g.FillPath(b, p);
                using (Pen pen = new Pen(Theme.CardBorder, 1f)) g.DrawPath(pen, p);
            }

            using (Font f = Theme.Font(10f, FontStyle.Bold))
                Theme.Label(g, "触控板 → 数位板", f, Theme.Text, 26, 70);

            bool enabled = _controller.Enabled;
            bool suspended = enabled && _controller.Suspended;
            string state = !enabled ? "已关闭" : (suspended ? "已暂停 · 鼠标" : (_controller.Device == null ? "未就绪" : "已开启"));
            Color stateColor = !enabled ? Theme.Muted : (suspended ? Theme.Warn : (_controller.Device == null ? Theme.Warn : Theme.Good));

            using (Font f = Theme.Font(suspended ? 13.5f : 15f, FontStyle.Bold))
                Theme.Label(g, state, f, stateColor, 100, 106);

            string sub;
            if (_toast.Length > 0)
                sub = _toast;
            else if (!enabled)
                sub = "按 " + _controller.HotkeyText() + " 或点右侧开关";
            else if (suspended)
                sub = "触控板已交还鼠标 · 按 " + _controller.PauseHotkeyText() + " 继续画";
            else if (_controller.Device == null)
                sub = "没有检测到触控板";
            else if (!_controller.ReceivedAnyFrame && _controller.SecondsSinceEnable > 2.5)
                sub = "未收到触控板报文 —— 请用手指在触控板上滑动";
            else if (_controller.ReportsPerSecond == 0)
                sub = "就绪 · 等待手指";
            else
                sub = _controller.ReportsPerSecond + " 次/秒 · 触点 " + _controller.ContactCount +
                      (_controller.Settings.Mode == 0 ? " · 笔" : " · 鼠标");

            bool warnSub = _toast.Length > 0 ||
                           (enabled && !suspended && _controller.Device != null &&
                            !_controller.ReceivedAnyFrame && _controller.SecondsSinceEnable > 2.5);
            using (Font f = Theme.Font(8.8f, FontStyle.Regular))
                Theme.Label(g, sub, f, warnSub ? Theme.Warn : Theme.Muted, 100, 138);

            if (enabled && _controller.HasContact)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(80, Theme.Good)))
                    g.FillEllipse(b, 78, 112, 10, 10);
                using (SolidBrush b = new SolidBrush(Theme.Good))
                    g.FillEllipse(b, 80, 114, 6, 6);
            }

            using (Pen pen = new Pen(Theme.CardBorder, 1f))
                g.DrawLine(pen, 26, 172, 394, 172);

            using (Font f = Theme.Font(8.6f, FontStyle.Regular))
            {
                Theme.Label(g, "设备", f, Theme.Dim, 26, 186);
                Theme.Label(g, _controller.DeviceName, f, Color.FromArgb(196, 203, 216), 72, 186);
            }
        }

        private void DrawSections(Graphics g)
        {
            using (Font labelFont = Theme.Font(8.8f, FontStyle.Regular))
            {
                Theme.Label(g, "模式", labelFont, Theme.Muted, 16, 242);
                Theme.Label(g, "定位", labelFont, Theme.Muted, 16, 312);

                DrawSliderLabel(g, "平滑", _smooth.Value, 382, labelFont, 100);
                DrawSliderLabel(g, "边缘留白", _margin.Value, 438, labelFont, 15);
                DrawSliderLabel(g, "压感强度", _pressure.Value, 494, labelFont, 100);
            }
        }

        private void DrawSliderLabel(Graphics g, string name, double value, float y, Font labelFont, double displayScale)
        {
            Theme.Label(g, name, labelFont, Theme.Muted, 16, y);
            using (Font valueFont = Theme.Font(8.8f, FontStyle.Bold))
                Theme.TextRight(g, (int)Math.Round(value * displayScale) + "%", valueFont, Color.FromArgb(170, 178, 194), 404, y);
        }

        private void DrawFooter(Graphics g)
        {
            using (Font f = Theme.Font(8.1f, FontStyle.Regular))
            {
                Color ok = Theme.Dim;
                Color bad = Theme.Warn;
                bool allOk = true;
                for (int i = 1; i <= 4; i++) if (!_controller.HotkeyOk[i]) allOk = false;

                string line1 = _controller.HotkeyText() + " 开关　" + _controller.PauseHotkeyText() + " 暂停";
                string line2 = _controller.MappingHotkeyText() + " 换定位　" + _controller.ModeHotkeyText() + " 换模式";
                Theme.Label(g, line1, f, allOk ? ok : bad, 16, 552);
                Theme.Label(g, line2, f, allOk ? ok : bad, 16, 566);
            }

            using (Font f = Theme.Font(7.4f, FontStyle.Regular))
                Theme.TextCenter(g, "Made by LinJC with DeepSeek HARNESS", f,
                    Color.FromArgb(84, 92, 108), new RectangleF(0, 634, DesignWidth, 14));
        }
    }
}
