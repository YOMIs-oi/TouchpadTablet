using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal class SettingsDialog : Form
    {
        private const int W = 460, H = 666;
        private readonly AppController _controller;
        private float _s = 1f;
        private bool _syncing;
        private bool _wasAutoSuspended;

        private Segmented _targets;
        private FlatButton _grab, _pick;
        private CheckItem _aspect, _block, _palm, _hover, _startup, _startEnabled, _tray;
        private Segmented _pressureMode;
        private FlatButton _reset, _done;
        private HotkeyBox _hkToggle, _hkPause, _hkMapping, _hkMode;
        private List<MonitorInfo> _monitorList;

        private string _status = "";
        private Timer _countdown;
        private int _countLeft;
        private int _closeHover;

        public SettingsDialog(AppController controller)
        {
            _controller = controller;
            Text = "更多设置";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Background;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            KeyPreview = true;
        }

        private int S(int v) { return (int)Math.Round(v * _s); }

        private Rectangle CloseButton { get { return new Rectangle(S(W - 40), S(10), S(28), S(28)); } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (Graphics g = CreateGraphics()) _s = g.DpiX / 96f;
            ClientSize = new Size(S(W), S(H));
            try
            {
                int pref = 2;
                Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
                int dark = 1;
                Native.DwmSetWindowAttribute(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            }
            catch { }

            Settings st = _controller.Settings;
            _monitorList = MonitorInfo.Enumerate();

            _targets = new Segmented();
            _targets.BackColor = Theme.Background;
            List<string> names = new List<string>();
            for (int i = 0; i < _monitorList.Count; i++) names.Add("显示器" + (i + 1));
            names.Add("窗口");
            names.Add("自定义");
            _targets.Items = names.ToArray();
            _targets.SelectedIndex = TargetIndexOf(st);
            _targets.SelectedChanged += delegate
            {
                if (_syncing) return;
                int i = _targets.SelectedIndex;
                if (i < _monitorList.Count) { st.TargetMode = 0; st.MonitorIndex = i; }
                else if (i == _monitorList.Count) { st.TargetMode = 1; }
                else { st.TargetMode = 2; }
                st.Save();
                _controller.ApplyTarget();
                _status = "";
                Invalidate();
            };
            _targets.Bounds = new Rectangle(S(24), S(74), S(412), S(34));
            Controls.Add(_targets);

            _grab = NewButton("自动识别画布", S(24), S(114), S(200), S(28));
            _grab.Click += delegate { StartWindowCapture(); };

            _pick = NewButton("手动框选", S(232), S(114), S(204), S(28));
            _pick.Click += delegate { PickRegion(); };

            _aspect = NewCheck("保持宽高比", st.KeepAspect, S(24), S(194), S(196));
            _aspect.CheckedChanged += delegate { if (_syncing) return; st.KeepAspect = _aspect.Checked; _controller.ApplyTarget(); };

            _block = NewCheck("屏蔽触控板原生鼠标", st.BlockNativeMouse, S(226), S(194), S(210));
            _block.CheckedChanged += delegate { if (_syncing) return; st.BlockNativeMouse = _block.Checked; if (!st.BlockNativeMouse) _controller.Guard.Suppress = false; };

            _palm = NewCheck("防误触（过滤手掌）", st.PalmRejection, S(24), S(222), S(196));
            _palm.CheckedChanged += delegate { if (_syncing) return; st.PalmRejection = _palm.Checked; };

            _hover = NewCheck("悬停定位（按压落笔）", st.HoverMode, S(226), S(222), S(210));
            _hover.CheckedChanged += delegate { if (_syncing) return; st.HoverMode = _hover.Checked; _controller.ReleasePointer(true); };

            _pressureMode = new Segmented();
            _pressureMode.BackColor = Theme.Background;
            if (_controller.HardwarePressureAvailable)
                _pressureMode.Items = new string[] { "固定压感", "跟随笔速", "硬件压感" };
            else
                _pressureMode.Items = new string[] { "固定压感", "跟随笔速" };
            _pressureMode.SelectedIndex = Math.Min(st.PressureMode, _pressureMode.Items.Length - 1);
            _pressureMode.SelectedChanged += delegate
            {
                if (_syncing) return;
                st.PressureMode = _pressureMode.SelectedIndex;
                Invalidate();
            };
            _pressureMode.Bounds = new Rectangle(S(24), S(278), S(412), S(34));
            Controls.Add(_pressureMode);

            _startup = NewCheck("开机自动启动", st.StartWithWindows, S(24), S(344), S(196));
            _startup.CheckedChanged += delegate { if (_syncing) return; st.StartWithWindows = _startup.Checked; Settings.ApplyStartup(_startup.Checked); };

            _startEnabled = NewCheck("启动后自动开启数位板", st.StartEnabled, S(226), S(344), S(210));
            _startEnabled.CheckedChanged += delegate { if (_syncing) return; st.StartEnabled = _startEnabled.Checked; };

            _tray = NewCheck("关闭窗口时最小化到托盘", st.MinimizeToTray, S(24), S(372), S(412));
            _tray.CheckedChanged += delegate { if (_syncing) return; st.MinimizeToTray = _tray.Checked; };

            _hkToggle = NewHotkey(438, st.HotkeyModifiers, st.HotkeyKey, delegate(int m, int k)
            { st.HotkeyModifiers = m; st.HotkeyKey = k; });
            _hkPause = NewHotkey(470, st.PauseHotkeyModifiers, st.PauseHotkeyKey, delegate(int m, int k)
            { st.PauseHotkeyModifiers = m; st.PauseHotkeyKey = k; });
            _hkMapping = NewHotkey(502, st.MappingHotkeyModifiers, st.MappingHotkeyKey, delegate(int m, int k)
            { st.MappingHotkeyModifiers = m; st.MappingHotkeyKey = k; });
            _hkMode = NewHotkey(534, st.ModeHotkeyModifiers, st.ModeHotkeyKey, delegate(int m, int k)
            { st.ModeHotkeyModifiers = m; st.ModeHotkeyKey = k; });

            _reset = NewButton("恢复默认", S(24), S(588), S(110), S(34));
            _reset.Click += delegate { RestoreDefaults(); };

            _done = NewButton("完成", S(320), S(588), S(116), S(34));
            _done.Primary = true;
            _done.Click += delegate
            {
                _controller.Settings.Save();
                _controller.ApplyTarget();
                _controller.ApplySmoothing();
                Close();
            };

            RefreshHotkeyErrors();
        }

        private void RefreshHotkeyErrors()
        {
            if (_hkToggle == null) return;
            _hkToggle.HasError = !_controller.HotkeyOk[AppController.HkToggle];
            _hkPause.HasError = !_controller.HotkeyOk[AppController.HkPause];
            _hkMapping.HasError = !_controller.HotkeyOk[AppController.HkMapping];
            _hkMode.HasError = !_controller.HotkeyOk[AppController.HkMode];
        }

        private int TargetIndexOf(Settings st)
        {
            if (st.TargetMode == 0) return Math.Max(0, Math.Min(st.MonitorIndex, _monitorList.Count - 1));
            if (st.TargetMode == 1) return _monitorList.Count;
            return _monitorList.Count + 1;
        }

        private void SyncTargetIndex()
        {
            _syncing = true;
            try { _targets.SelectedIndex = TargetIndexOf(_controller.Settings); }
            finally { _syncing = false; }
        }

        private FlatButton NewButton(string text, int x, int y, int w, int h)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.BackColor = Theme.Background;
            b.DesignHeight = h / _s;
            b.Bounds = new Rectangle(x, y, w, h);
            Controls.Add(b);
            return b;
        }

        private CheckItem NewCheck(string text, bool value, int x, int y, int w)
        {
            CheckItem c = new CheckItem();
            c.Text = text;
            c.Checked = value;
            c.BackColor = Theme.Background;
            c.Bounds = new Rectangle(x, y, w, S(26));
            Controls.Add(c);
            return c;
        }

        private HotkeyBox NewHotkey(int y, int modifiers, int key, Action<int, int> apply)
        {
            HotkeyBox box = new HotkeyBox();
            box.BackColor = Theme.Background;
            box.Modifiers = modifiers;
            box.Key = key;
            box.Bounds = new Rectangle(S(156), S(y), S(280), S(26));
            box.CaptureStarted += delegate
            {
                _controller.BeginHotkeyCapture();
            };
            box.Changed += delegate
            {
                apply(box.Modifiers, box.Key);
                _controller.Settings.Save();
            };
            box.CaptureEnded += delegate
            {
                _controller.EndHotkeyCapture();
                RefreshHotkeyErrors();
                Invalidate();
            };
            Controls.Add(box);
            return box;
        }

        // ---------------------------------------------------------------- canvas target

        private void SuspendIfNeeded()
        {
            if (_controller.Enabled && !_controller.Suspended)
            {
                _wasAutoSuspended = true;
                _controller.SetSuspended(true);
            }
        }

        private void ResumeIfAutoSuspended()
        {
            if (_wasAutoSuspended)
            {
                _wasAutoSuspended = false;
                _controller.SetSuspended(false);
            }
        }

        private void StartWindowCapture()
        {
            if (_countdown != null) return;
            SuspendIfNeeded();
            _countLeft = 3;
            _status = "3 秒后抓取前台窗口，请切到绘画软件…";
            Invalidate();

            _countdown = new Timer();
            _countdown.Interval = 1000;
            _countdown.Tick += delegate
            {
                _countLeft--;
                if (_countLeft > 0)
                {
                    _status = _countLeft + " 秒后抓取前台窗口，请切到绘画软件…";
                    Invalidate();
                    return;
                }
                _countdown.Stop();
                _countdown.Dispose();
                _countdown = null;
                DoCapture();
            };
            _countdown.Start();
        }

        private void DoCapture()
        {
            try
            {
                string error;
                if (!_controller.CaptureForegroundWindow(out error))
                {
                    _status = error;
                    Activate();
                    Invalidate();
                    return;
                }

                Rectangle window = _controller.CurrentTarget;
                IntPtr hwnd = new IntPtr(_controller.Settings.TargetWindow);
                CanvasResult how;
                Rectangle canvas = CanvasDetector.Detect(window, hwnd, out how);

                if (how == CanvasResult.Found)
                {
                    _controller.SetCustomTarget(canvas);
                    _status = "已自动识别画布 " + canvas.Width + " × " + canvas.Height;
                }
                else if (how == CanvasResult.CaptureFailed)
                {
                    _status = "截图失败（窗口有保护），先用整个窗口，可点「手动框选」";
                }
                else
                {
                    _status = "没找到纯色画布，先用整个窗口，可点「手动框选」";
                }

                SyncTargetIndex();
                Activate();
                Invalidate();
            }
            finally
            {
                ResumeIfAutoSuspended();
            }
        }

        private void PickRegion()
        {
            SuspendIfNeeded();
            try
            {
                Rectangle preset = _controller.Settings.TargetMode == 2 ? _controller.CurrentTarget : Rectangle.Empty;
                using (RegionSelector selector = new RegionSelector(preset))
                {
                    selector.ShowDialog(this);
                    Rectangle picked = selector.Selected;
                    if (selector.Confirmed && picked.Width >= 80 && picked.Height >= 80)
                    {
                        _controller.SetCustomTarget(picked);
                        _status = "已框选区域  " + picked.Width + " × " + picked.Height;
                        SyncTargetIndex();
                    }
                }
            }
            finally
            {
                ResumeIfAutoSuspended();
            }
            Activate();
            Invalidate();
        }

        private void RestoreDefaults()
        {
            Settings d = new Settings();
            Settings st = _controller.Settings;

            st.Smoothing = d.Smoothing;
            st.Margin = d.Margin;
            st.RelativeSensitivity = d.RelativeSensitivity;
            st.KeepAspect = d.KeepAspect;
            st.BlockNativeMouse = d.BlockNativeMouse;
            st.PalmRejection = d.PalmRejection;
            st.HoverMode = d.HoverMode;
            st.PressureMode = d.PressureMode;
            st.FixedPressure = d.FixedPressure;
            st.MonitorIndex = d.MonitorIndex;
            st.MappingMode = d.MappingMode;
            st.TargetMode = d.TargetMode;
            st.TargetWindow = 0;
            st.TargetX = 0; st.TargetY = 0; st.TargetW = 0; st.TargetH = 0;
            st.StartWithWindows = d.StartWithWindows;
            st.StartEnabled = d.StartEnabled;
            st.MinimizeToTray = d.MinimizeToTray;
            st.HotkeyModifiers = d.HotkeyModifiers;
            st.HotkeyKey = d.HotkeyKey;
            st.PauseHotkeyModifiers = d.PauseHotkeyModifiers;
            st.PauseHotkeyKey = d.PauseHotkeyKey;
            st.MappingHotkeyModifiers = d.MappingHotkeyModifiers;
            st.MappingHotkeyKey = d.MappingHotkeyKey;
            st.ModeHotkeyModifiers = d.ModeHotkeyModifiers;
            st.ModeHotkeyKey = d.ModeHotkeyKey;

            Settings.ApplyStartup(st.StartWithWindows);

            _syncing = true;
            try
            {
                _aspect.Checked = st.KeepAspect;
                _block.Checked = st.BlockNativeMouse;
                _palm.Checked = st.PalmRejection;
                _hover.Checked = st.HoverMode;
                _startup.Checked = st.StartWithWindows;
                _startEnabled.Checked = st.StartEnabled;
                _tray.Checked = st.MinimizeToTray;
                _pressureMode.SelectedIndex = Math.Min(st.PressureMode, _pressureMode.Items.Length - 1);
                _hkToggle.Modifiers = st.HotkeyModifiers; _hkToggle.Key = st.HotkeyKey;
                _hkPause.Modifiers = st.PauseHotkeyModifiers; _hkPause.Key = st.PauseHotkeyKey;
                _hkMapping.Modifiers = st.MappingHotkeyModifiers; _hkMapping.Key = st.MappingHotkeyKey;
                _hkMode.Modifiers = st.ModeHotkeyModifiers; _hkMode.Key = st.ModeHotkeyKey;
                _targets.SelectedIndex = TargetIndexOf(st);
            }
            finally
            {
                _syncing = false;
            }

            _controller.ReloadHotkeys();
            RefreshHotkeyErrors();
            _controller.ApplyTarget();
            _controller.ApplySmoothing();
            _controller.Settings.Save();
            _status = "已恢复默认";
            Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ClientSize = new Size(S(W), S(H));
            RefreshHotkeyErrors();
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            bool anyCapturing = (_hkToggle != null && _hkToggle.Capturing) ||
                                (_hkPause != null && _hkPause.Capturing) ||
                                (_hkMapping != null && _hkMapping.Capturing) ||
                                (_hkMode != null && _hkMode.Capturing);
            if (e.KeyCode == Keys.Escape && !anyCapturing)
            {
                _controller.Settings.Save();
                Close();
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_countdown != null) { _countdown.Stop(); _countdown.Dispose(); _countdown = null; }
            ResumeIfAutoSuspended();
            _controller.EndHotkeyCapture();
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084)
            {
                int lp = m.LParam.ToInt32();
                Point p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                if (p.Y < S(48))
                {
                    if (CloseButton.Contains(p)) { m.Result = (IntPtr)1; return; }
                    m.Result = (IntPtr)2;
                    return;
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = CloseButton.Contains(e.Location) ? 1 : 0;
            if (h != _closeHover) { _closeHover = h; Invalidate(new Rectangle(S(W - 48), 0, S(48), S(48))); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_closeHover != 0) { _closeHover = 0; Invalidate(new Rectangle(S(W - 48), 0, S(48), S(48))); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && CloseButton.Contains(e.Location))
            {
                _controller.Settings.Save();
                Close();
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Theme.Background); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(_s, _s);

            using (Font f = Theme.Font(11f, FontStyle.Bold))
                Theme.Label(g, "更多设置", f, Theme.Text, 24, 14);

            // Top-right close glyph
            RectangleF cr = new RectangleF(W - 40, 10, 28, 28);
            if (_closeHover == 1)
                Theme.FillRound(g, new RectangleF(cr.X + 2, cr.Y + 2, cr.Width - 4, cr.Height - 4), 7f, Color.FromArgb(196, 62, 62));
            float cx = cr.X + cr.Width / 2f, cy = cr.Y + cr.Height / 2f;
            using (Pen pen = new Pen(_closeHover == 1 ? Color.White : Theme.Muted, 1.3f))
            {
                g.DrawLine(pen, cx - 4, cy - 4, cx + 4, cy + 4);
                g.DrawLine(pen, cx + 4, cy - 4, cx - 4, cy + 4);
            }

            using (Font f = Theme.Font(8.5f, FontStyle.Regular))
            {
                Theme.Label(g, "绘制区域", f, Theme.Muted, 24, 54);
                Theme.Label(g, "行为", f, Theme.Muted, 24, 174);
                Theme.Label(g, "压感来源", f, Theme.Muted, 24, 258);
                Theme.Label(g, "启动与托盘", f, Theme.Muted, 24, 324);
                Theme.Label(g, "快捷键", f, Theme.Muted, 24, 416);
            }

            // current target status
            Rectangle rect = _controller.CurrentTarget;
            string kind = _controller.Settings.TargetMode == 0 ? "整个显示器"
                        : (_controller.Settings.TargetMode == 1 ? "窗口区域" : "自定义区域");
            using (Font f = Theme.Font(8.1f, FontStyle.Regular))
            {
                Color c = _status.Length > 0 && (_status.IndexOf("请") >= 0 || _status.IndexOf("失败") >= 0) ? Theme.Warn : Theme.Dim;
                string text = _status.Length > 0 ? _status : ("当前：" + kind + "  " + rect.Width + " × " + rect.Height);
                Theme.Label(g, text, f, c, 24, 149);
            }

            if (_controller.Settings.PressureMode == 1)
            {
                using (Font f = Theme.Font(8.1f, FontStyle.Regular))
                    Theme.TextRight(g, "笔速越慢，压感越大", f, Theme.Dim, W - 24, 258);
            }
            else if (_controller.Settings.PressureMode == 2)
            {
                using (Font f = Theme.Font(8.1f, FontStyle.Regular))
                    Theme.TextRight(g, "读取触控板压力 / 接触面积", f, Theme.Good, W - 24, 258);
            }

            using (Font f = Theme.Font(8.5f, FontStyle.Regular))
            {
                Theme.Label(g, "开关数位板", f, Theme.Muted, 24, 443);
                Theme.Label(g, "暂停画笔", f, Theme.Muted, 24, 475);
                Theme.Label(g, "切换定位", f, Theme.Muted, 24, 507);
                Theme.Label(g, "切换模式", f, Theme.Muted, 24, 539);
            }

            using (Pen p = new Pen(Theme.CardBorder, 1f))
            {
                g.DrawLine(p, 24, 405, W - 24, 405);
                g.DrawLine(p, 24, 574, W - 24, 574);
            }

            bool conflict = _controller.HasHotkeyConflict;
            using (Font f = Theme.Font(8.1f, FontStyle.Regular))
            {
                if (conflict)
                    Theme.Label(g, "橙色框快捷键注册失败（被占用或重复），点方框换一个组合", f, Theme.Warn, 24, 636);
                else
                    Theme.Label(g, "点方框后直接按组合键即可修改；Esc 取消", f, Theme.Dim, 24, 636);
            }
        }
    }
}
