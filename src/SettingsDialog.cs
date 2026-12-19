using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal class SettingsDialog : Form
    {
        private const int W = 440, H = 684;
        private readonly AppController _controller;
        private float _s = 1f;
        private bool _syncing;

        private Segmented _targets;
        private FlatButton _grab, _pick;
        private CheckItem _aspect, _block, _startup, _tray;
        private Segmented _pressureMode;
        private FlatButton _reset, _done;
        private HotkeyBox _hkToggle, _hkPause, _hkMapping, _hkMode;
        private List<MonitorInfo> _monitorList;

        private string _status = "";
        private Timer _countdown;
        private int _countLeft;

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
        }

        private int S(int v) { return (int)Math.Round(v * _s); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (Graphics g = CreateGraphics()) _s = g.DpiX / 96f;
            ClientSize = new Size(S(W), S(H));
            try
            {
                int pref = 2;
                Native.DwmSetWindowAttribute(Handle, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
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
                Invalidate();
            };
            _targets.Bounds = new Rectangle(S(24), S(92), S(392), S(38));
            Controls.Add(_targets);

            _grab = NewButton("自动识别画布", S(24), S(138), S(190), S(30));
            _grab.Click += delegate { StartWindowCapture(); };

            _pick = NewButton("手动框选", S(220), S(138), S(196), S(30));
            _pick.Click += delegate { PickRegion(); };

            _aspect = NewCheck("保持宽高比（否则线条会被拉歪）", st.KeepAspect, S(222));
            _aspect.CheckedChanged += delegate { st.KeepAspect = _aspect.Checked; _controller.ApplyTarget(); };
            _block = NewCheck("屏蔽触控板原生鼠标（推荐）", st.BlockNativeMouse, S(250));
            _block.CheckedChanged += delegate { st.BlockNativeMouse = _block.Checked; };

            _pressureMode = new Segmented();
            _pressureMode.BackColor = Theme.Background;
            _pressureMode.Items = new string[] { "固定压感", "跟随笔速" };
            _pressureMode.SelectedIndex = st.PressureMode;
            _pressureMode.SelectedChanged += delegate { st.PressureMode = _pressureMode.SelectedIndex; Invalidate(); };
            _pressureMode.Bounds = new Rectangle(S(24), S(306), S(392), S(38));
            Controls.Add(_pressureMode);

            _startup = NewCheck("开机自动启动", st.StartWithWindows, S(380));
            _startup.CheckedChanged += delegate { st.StartWithWindows = _startup.Checked; Settings.ApplyStartup(_startup.Checked); };
            _tray = NewCheck("关闭窗口时最小化到托盘", st.MinimizeToTray, S(408));
            _tray.CheckedChanged += delegate { st.MinimizeToTray = _tray.Checked; };

            _hkToggle = NewHotkey(480, st.HotkeyModifiers, st.HotkeyKey, delegate(int m, int k)
            { st.HotkeyModifiers = m; st.HotkeyKey = k; });
            _hkPause = NewHotkey(512, st.PauseHotkeyModifiers, st.PauseHotkeyKey, delegate(int m, int k)
            { st.PauseHotkeyModifiers = m; st.PauseHotkeyKey = k; });
            _hkMapping = NewHotkey(544, st.MappingHotkeyModifiers, st.MappingHotkeyKey, delegate(int m, int k)
            { st.MappingHotkeyModifiers = m; st.MappingHotkeyKey = k; });
            _hkMode = NewHotkey(576, st.ModeHotkeyModifiers, st.ModeHotkeyKey, delegate(int m, int k)
            { st.ModeHotkeyModifiers = m; st.ModeHotkeyKey = k; });

            _reset = NewButton("恢复默认", S(24), S(620), S(110), S(36));
            _reset.Click += delegate { RestoreDefaults(); };

            _done = NewButton("完成", S(300), S(620), S(116), S(36));
            _done.Primary = true;
            _done.Click += delegate
            {
                _controller.Settings.Save();
                _controller.ApplyTarget();
                _controller.ApplySmoothing();
                Close();
            };
        }

        private int TargetIndexOf(Settings st)
        {
            if (st.TargetMode == 0) return Math.Min(st.MonitorIndex, _monitorList.Count - 1);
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

        private CheckItem NewCheck(string text, bool value, int y)
        {
            CheckItem c = new CheckItem();
            c.Text = text;
            c.Checked = value;
            c.BackColor = Theme.Background;
            c.Bounds = new Rectangle(S(24), y, S(392), S(28));
            Controls.Add(c);
            return c;
        }

        private HotkeyBox NewHotkey(int y, int modifiers, int key, Action<int, int> apply)
        {
            HotkeyBox box = new HotkeyBox();
            box.BackColor = Theme.Background;
            box.Modifiers = modifiers;
            box.Key = key;
            box.Bounds = new Rectangle(S(150), S(y), S(266), S(28));
            box.Changed += delegate
            {
                apply(box.Modifiers, box.Key);
                _controller.Settings.Save();
                _controller.ReloadHotkeys();
                Invalidate();
            };
            Controls.Add(box);
            return box;
        }

        // ---------------------------------------------------------------- canvas target

        private void StartWindowCapture()
        {
            if (_countdown != null) return;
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

            _controller.SetCustomTarget(canvas);
            if (how == CanvasResult.Found)
                _status = "已自动识别画布 " + canvas.Width + " × " + canvas.Height;
            else if (how == CanvasResult.CaptureFailed)
                _status = "截图失败（窗口有保护），请点「手动框选」";
            else
                _status = "没找到纯色画布，先用整个窗口，可点「手动框选」";

            SyncTargetIndex();
            Activate();
            Invalidate();
        }

        private void PickRegion()
        {
            using (RegionSelector selector = new RegionSelector())
            {                selector.ShowDialog(this);
                Rectangle picked = selector.Selected;
                if (selector.Confirmed && picked.Width >= 80 && picked.Height >= 80)
                {
                    _controller.SetCustomTarget(picked);
                    _status = "已框选区域  " + picked.Width + " × " + picked.Height;
                    SyncTargetIndex();
                }
            }
            Activate();
            Invalidate();
        }

        private void RestoreDefaults()
        {
            Settings d = new Settings();
            _controller.Settings.Smoothing = d.Smoothing;
            _controller.Settings.Margin = d.Margin;
            _controller.Settings.KeepAspect = d.KeepAspect;
            _controller.Settings.BlockNativeMouse = d.BlockNativeMouse;
            _controller.Settings.PressureMode = d.PressureMode;
            _controller.Settings.FixedPressure = d.FixedPressure;
            _controller.Settings.MonitorIndex = 0;
            _controller.Settings.TargetMode = 0;
            _controller.Settings.MinimizeToTray = d.MinimizeToTray;
            _aspect.Checked = d.KeepAspect;
            _block.Checked = d.BlockNativeMouse;
            _tray.Checked = d.MinimizeToTray;
            _pressureMode.SelectedIndex = d.PressureMode;
            _hkToggle.Modifiers = d.HotkeyModifiers; _hkToggle.Key = d.HotkeyKey;
            _hkPause.Modifiers = d.PauseHotkeyModifiers; _hkPause.Key = d.PauseHotkeyKey;
            _hkMapping.Modifiers = d.MappingHotkeyModifiers; _hkMapping.Key = d.MappingHotkeyKey;
            _hkMode.Modifiers = d.ModeHotkeyModifiers; _hkMode.Key = d.ModeHotkeyKey;
            SyncTargetIndex();
            _controller.ReloadHotkeys();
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
            _controller.UnregisterHotkeys();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_countdown != null) { _countdown.Stop(); _countdown.Dispose(); _countdown = null; }
            _controller.ReloadHotkeys();
            base.OnFormClosed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084)
            {
                Point p = PointToClient(new Point(m.LParam.ToInt32() & 0xFFFF, (m.LParam.ToInt32() >> 16) & 0xFFFF));
                if (p.Y < S(52)) { m.Result = (IntPtr)2; return; }
            }
            base.WndProc(ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Theme.Background); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(_s, _s);

            using (Font f = Theme.Font(11f, FontStyle.Bold))
                Theme.Label(g, "更多设置", f, Theme.Text, 24, 16);

            using (Font f = Theme.Font(8.6f, FontStyle.Regular))
            {
                Theme.Label(g, "绘制区域", f, Theme.Muted, 24, 74);
                Theme.Label(g, "行为", f, Theme.Muted, 24, 202);
                Theme.Label(g, "压感来源", f, Theme.Muted, 24, 286);
                Theme.Label(g, "启动与托盘", f, Theme.Muted, 24, 360);
                Theme.Label(g, "快捷键", f, Theme.Muted, 24, 456);
            }

            // current target
            Rectangle rect = _controller.CurrentTarget;
            string kind = _controller.Settings.TargetMode == 0 ? "整个显示器"
                        : (_controller.Settings.TargetMode == 1 ? "窗口区域" : "自定义区域");
            using (Font f = Theme.Font(8.2f, FontStyle.Regular))
            {
                Color c = _status.Length > 0 && _status.IndexOf("请") >= 0 ? Theme.Warn : Theme.Dim;
                string text = _status.Length > 0 ? _status : ("当前：" + kind + "  " + rect.Width + " × " + rect.Height);
                Theme.Label(g, text, f, c, 24, 176);
            }

            using (Font f = Theme.Font(8.6f, FontStyle.Regular))
            {
                Theme.Label(g, "开关数位板", f, Theme.Muted, 24, 486);
                Theme.Label(g, "暂停画笔", f, Theme.Muted, 24, 518);
                Theme.Label(g, "切换定位", f, Theme.Muted, 24, 550);
                Theme.Label(g, "切换模式", f, Theme.Muted, 24, 582);
            }

            if (_controller.Settings.PressureMode == 1)
            {
                using (Font f = Theme.Font(8.2f, FontStyle.Regular))
                    Theme.Label(g, "笔速越慢，压感越大", f, Theme.Dim, 240, 286);
            }

            using (Pen p = new Pen(Theme.CardBorder, 1f))
            {
                g.DrawLine(p, 24, 442, 416, 442);
                g.DrawLine(p, 24, 610, 416, 610);
            }

            bool conflict = false;
            for (int i = 1; i <= 4; i++) if (!_controller.HotkeyOk[i]) conflict = true;

            using (Font f = Theme.Font(8.2f, FontStyle.Regular))
            {
                if (conflict)
                    Theme.Label(g, "有快捷键注册失败（可能被其他程序占用或重复），换一个组合", f, Theme.Warn, 24, 660);
                else
                    Theme.Label(g, "点方框，再按下新的组合键即可修改；Esc 取消", f, Theme.Dim, 24, 660);
            }
        }
    }
}
