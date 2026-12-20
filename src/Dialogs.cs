using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal class CheckItem : Control
    {
        private bool _checked;
        private bool _hover;

        public event EventHandler CheckedChanged;

        public CheckItem()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Theme.Background;
            Height = 28;
            Cursor = Cursors.Hand;
        }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Checked = !Checked;
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float s = Height / 28f;
            if (s <= 0.01f) s = 1f;
            g.ScaleTransform(s, s);
            g.Clear(BackColor);

            RectangleF box = new RectangleF(0, 6, 16, 16);
            if (_checked)
            {
                Theme.FillRound(g, box, 4.5f, Theme.Accent);
                using (Pen pen = new Pen(Color.White, 1.9f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 3.6f, 14f, 6.6f, 17f);
                    g.DrawLine(pen, 6.6f, 17f, 12.6f, 9.6f);
                }
            }
            else
            {
                Theme.FillRound(g, box, 4.5f, _hover ? Color.FromArgb(44, 49, 61) : Color.FromArgb(32, 36, 45));
                Theme.DrawRound(g, box, 4.5f, Color.FromArgb(70, 78, 95), 1f);
            }

            using (Font f = Theme.Font(8.8f, FontStyle.Regular))
                Theme.Label(g, Text, f, _hover ? Theme.Text : Color.FromArgb(200, 207, 220), 23, 5.5f);
        }
    }

    /// <summary>Small test canvas that shows both Windows Ink pen strokes (with pressure) and mouse strokes.</summary>
    internal class PenCanvas : Control
    {
        private struct StrokePoint
        {
            public PointF Pt;
            public int Pressure;
        }

        private class Stroke
        {
            public bool IsPen;
            public readonly List<StrokePoint> Points = new List<StrokePoint>();
        }

        private readonly List<Stroke> _strokes = new List<Stroke>();
        private Stroke _activePen;
        private Stroke _activeMouse;
        private bool _penActiveNow;
        private IntPtr _device = IntPtr.Zero;
        public string LastError = "";
        public int Received;
        public int LastPressure;
        public bool DeviceReady { get { return _device != IntPtr.Zero; } }

        // Optional live raw touchpad dot normalized 0..1
        public bool HasRawDot;
        public float RawDotX, RawDotY;

        public PenCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.FromArgb(16, 18, 23);
        }

        public void Clear()
        {
            _strokes.Clear();
            _activePen = null;
            _activeMouse = null;
            Received = 0;
            LastPressure = 0;
            Invalidate();
        }

        public bool CreateDevice()
        {
            if (_device != IntPtr.Zero) return true;
            _device = Native.CreateSyntheticPointerDevice(Native.PT_PEN, 1, Native.POINTER_FEEDBACK_NONE);
            if (_device == IntPtr.Zero)
            {
                LastError = Native.FormatError(Marshal.GetLastWin32Error());
                return false;
            }
            LastError = "";
            return true;
        }

        public void InjectDemo()
        {
            if (!CreateDevice()) return;
            Point origin = PointToScreen(new Point(0, 0));
            int padX = Math.Max(20, Width / 14);
            int padY = Math.Max(18, Height / 5);
            int steps = 42;
            for (int i = 0; i <= steps; i++)
            {
                double t = i / (double)steps;
                int px = origin.X + padX + (int)Math.Round((Width - 2 * padX) * t);
                int py = origin.Y + Height / 2 + (int)Math.Round(Math.Sin(t * Math.PI * 2.0) * (Height / 2 - padY));

                Native.POINTER_TYPE_INFO info = new Native.POINTER_TYPE_INFO();
                info.type = Native.PT_PEN;
                Native.POINTER_PEN_INFO pen = new Native.POINTER_PEN_INFO();
                pen.pointerInfo.pointerType = Native.PT_PEN;
                pen.pointerInfo.pointerId = 7;
                pen.pointerInfo.ptPixelLocation = new Native.POINT { X = px, Y = py };
                pen.pointerInfo.ptPixelLocationRaw = pen.pointerInfo.ptPixelLocation;
                pen.pointerInfo.ptHimetricLocation = pen.pointerInfo.ptPixelLocation;
                pen.pointerInfo.ptHimetricLocationRaw = pen.pointerInfo.ptPixelLocation;
                if (i == 0) pen.pointerInfo.pointerFlags = Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_INCONTACT | Native.POINTER_FLAG_DOWN | Native.POINTER_FLAG_PRIMARY;
                else if (i == steps) pen.pointerInfo.pointerFlags = Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_UP;
                else pen.pointerInfo.pointerFlags = Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_INCONTACT | Native.POINTER_FLAG_UPDATE;
                pen.penMask = Native.PEN_MASK_PRESSURE;
                pen.pressure = (uint)(120 + (int)Math.Round(900 * Math.Sin(t * Math.PI)));
                info.penInfo = pen;
                Native.InjectSyntheticPointerInput(_device, ref info, 1);
                System.Threading.Thread.Sleep(5);
                Application.DoEvents();
            }
            // Exit range cleanly
            Native.POINTER_TYPE_INFO leave = new Native.POINTER_TYPE_INFO();
            leave.type = Native.PT_PEN;
            leave.penInfo.pointerInfo.pointerType = Native.PT_PEN;
            leave.penInfo.pointerInfo.pointerId = 7;
            leave.penInfo.pointerInfo.pointerFlags = Native.POINTER_FLAG_UPDATE;
            Native.InjectSyntheticPointerInput(_device, ref leave, 1);
        }

        private void TrimStrokes()
        {
            while (_strokes.Count > 24) _strokes.RemoveAt(0);
        }

        protected override void WndProc(ref Message m)
        {
            int msg = m.Msg;
            if (msg == 0x0246 || msg == 0x0245 || msg == 0x0247)
            {
                uint id = (uint)(m.WParam.ToInt64() & 0xFFFF);
                Native.POINTER_PEN_INFO info = new Native.POINTER_PEN_INFO();
                if (Native.GetPointerPenInfo(id, ref info))
                {
                    Point origin = PointToScreen(Point.Empty);
                    float lx = info.pointerInfo.ptPixelLocation.X - origin.X;
                    float ly = info.pointerInfo.ptPixelLocation.Y - origin.Y;
                    int p = (int)Math.Max(1, Math.Min(1024, info.pressure));

                    if (msg == 0x0246) // WM_POINTERDOWN
                    {
                        _penActiveNow = true;
                        _activePen = new Stroke { IsPen = true };
                        _strokes.Add(_activePen);
                        TrimStrokes();
                        _activePen.Points.Add(new StrokePoint { Pt = new PointF(lx, ly), Pressure = p });
                    }
                    else if (msg == 0x0245 && _activePen != null) // WM_POINTERUPDATE
                    {
                        if ((info.pointerInfo.pointerFlags & Native.POINTER_FLAG_INCONTACT) != 0)
                            _activePen.Points.Add(new StrokePoint { Pt = new PointF(lx, ly), Pressure = p });
                    }
                    else if (msg == 0x0247) // WM_POINTERUP
                    {
                        _activePen = null;
                        _penActiveNow = false;
                    }
                    LastPressure = p;
                    Received++;
                    Invalidate();
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && !_penActiveNow)
            {
                _activeMouse = new Stroke { IsPen = false };
                _strokes.Add(_activeMouse);
                TrimStrokes();
                _activeMouse.Points.Add(new StrokePoint { Pt = e.Location, Pressure = 512 });
                Received++;
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_activeMouse != null && !_penActiveNow && (e.Button & MouseButtons.Left) != 0)
            {
                _activeMouse.Points.Add(new StrokePoint { Pt = e.Location, Pressure = 512 });
                Received++;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) _activeMouse = null;
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float dpiScale = g.DpiX / 96f;
            int step = Math.Max(16, (int)Math.Round(20 * dpiScale));
            using (Pen grid = new Pen(Color.FromArgb(28, 32, 40), 1f))
            {
                for (int x = step; x < Width; x += step) g.DrawLine(grid, x, 0, x, Height);
                for (int y = step; y < Height; y += step) g.DrawLine(grid, 0, y, Width, y);
            }
            using (Pen border = new Pen(Theme.CardBorder, 1f))
                g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

            for (int s = 0; s < _strokes.Count; s++)
            {
                Stroke st = _strokes[s];
                Color col = st.IsPen ? Color.FromArgb(110, 195, 255) : Color.FromArgb(90, 218, 152);
                if (st.Points.Count == 1)
                {
                    float r = st.IsPen ? (1.2f + st.Points[0].Pressure / 340f) : 2.0f;
                    using (SolidBrush b = new SolidBrush(col))
                        g.FillEllipse(b, st.Points[0].Pt.X - r, st.Points[0].Pt.Y - r, r * 2, r * 2);
                }
                else
                {
                    for (int i = 1; i < st.Points.Count; i++)
                    {
                        float w = st.IsPen ? (1.2f + (st.Points[i].Pressure / 1024f) * 4.4f) : 2.2f;
                        using (Pen pen = new Pen(col, w))
                        {
                            pen.StartCap = LineCap.Round;
                            pen.EndCap = LineCap.Round;
                            g.DrawLine(pen, st.Points[i - 1].Pt, st.Points[i].Pt);
                        }
                    }
                }
            }

            if (HasRawDot)
            {
                float rx = Math.Max(4, Math.Min(Width - 4, RawDotX * Width));
                float ry = Math.Max(4, Math.Min(Height - 4, RawDotY * Height));
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(70, Theme.Good)))
                    g.FillEllipse(glow, rx - 8, ry - 8, 16, 16);
                using (SolidBrush dot = new SolidBrush(Theme.Good))
                    g.FillEllipse(dot, rx - 3, ry - 3, 6, 6);
            }

            if (_strokes.Count == 0 && !HasRawDot)
            {
                using (Font f = Theme.Font(8.6f * dpiScale, FontStyle.Regular))
                    Theme.TextCenter(g, "在此画画测试（蓝色=Windows Ink 压感笔，绿色=鼠标）", f, Theme.Dim,
                        new RectangleF(0, 0, Width, Height));
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _device != IntPtr.Zero) { Native.DestroySyntheticPointerDevice(_device); _device = IntPtr.Zero; }
            base.Dispose(disposing);
        }
    }

    internal class SelfTestDialog : Form
    {
        private const int W = 468, H = 548;
        private readonly AppController _controller;
        private float _s = 1f;
        private PenCanvas _canvas;
        private FlatButton _inject, _clear, _rescan, _close;
        private string _penResult = "未测试";
        private bool _penOk;
        private Timer _timer;
        private int _closeHover;

        public SelfTestDialog(AppController controller)
        {
            _controller = controller;
            Text = "自检";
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

            _canvas = new PenCanvas();
            _canvas.Bounds = new Rectangle(S(24), S(326), S(420), S(142));
            Controls.Add(_canvas);

            _inject = MakeBtn("注入测试笔迹", S(24), S(484), S(124), S(34));
            _inject.Click += delegate
            {
                if (!_canvas.CreateDevice())
                {
                    _penOk = false;
                    _penResult = "失败：" + _canvas.LastError;
                }
                else
                {
                    _penOk = true;
                    _penResult = "可注入";
                    _canvas.InjectDemo();
                }
                Invalidate();
            };

            _clear = MakeBtn("清空", S(156), S(484), S(68), S(34));
            _clear.Click += delegate { _canvas.Clear(); Invalidate(); };

            _rescan = MakeBtn("重扫触控板", S(232), S(484), S(102), S(34));
            _rescan.Click += delegate { _controller.Rescan(); Invalidate(); };

            _close = MakeBtn("关闭", S(348), S(484), S(96), S(34));
            _close.Primary = true;
            _close.Click += delegate { Close(); };

            _penOk = _canvas.CreateDevice();
            _penResult = _penOk ? "可用（Windows Ink）" : "不可用：" + _canvas.LastError;

            _timer = new Timer();
            _timer.Interval = 80;
            _timer.Tick += delegate
            {
                if (_controller.Device != null && _controller.HasContact)
                {
                    _canvas.HasRawDot = true;
                    _canvas.RawDotX = _controller.LastRawX / (float)Math.Max(1, _controller.Device.SpanX);
                    _canvas.RawDotY = _controller.LastRawY / (float)Math.Max(1, _controller.Device.SpanY);
                    _canvas.Invalidate();
                }
                else if (_canvas.HasRawDot)
                {
                    _canvas.HasRawDot = false;
                    _canvas.Invalidate();
                }
                Invalidate(new Rectangle(0, S(60), Width, S(240)));
            };
            _timer.Start();
        }

        private FlatButton MakeBtn(string text, int x, int y, int w, int h)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.BackColor = Theme.Background;
            b.DesignHeight = h / _s;
            b.Bounds = new Rectangle(x, y, w, h);
            Controls.Add(b);
            return b;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ClientSize = new Size(S(W), S(H));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Close(); return; }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_timer != null) { _timer.Stop(); _timer.Dispose(); _timer = null; }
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
            if (e.Button == MouseButtons.Left && CloseButton.Contains(e.Location)) { Close(); return; }
            base.OnMouseDown(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e) { e.Graphics.Clear(Theme.Background); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(_s, _s);

            using (Font f = Theme.Font(11f, FontStyle.Bold))
                Theme.Label(g, "自检", f, Theme.Text, 24, 14);

            RectangleF cr = new RectangleF(W - 40, 10, 28, 28);
            if (_closeHover == 1)
                Theme.FillRound(g, new RectangleF(cr.X + 2, cr.Y + 2, cr.Width - 4, cr.Height - 4), 7f, Color.FromArgb(196, 62, 62));
            float cx = cr.X + cr.Width / 2f, cy = cr.Y + cr.Height / 2f;
            using (Pen pen = new Pen(_closeHover == 1 ? Color.White : Theme.Muted, 1.3f))
            {
                g.DrawLine(pen, cx - 4, cy - 4, cx + 4, cy + 4);
                g.DrawLine(pen, cx + 4, cy - 4, cx - 4, cy + 4);
            }

            bool device = _controller.Device != null;
            int y = 62;
            Row(g, y, "触控板", device ? _controller.Device.Name : "未找到", device); y += 28;
            Row(g, y, "解析范围", device ? (_controller.Device.SpanX + " × " + _controller.Device.SpanY) : "-", device); y += 28;
            Row(g, y, "硬件能力", device ? _controller.Device.CapabilitySummary() : "-", device); y += 28;
            string rateText = device
                ? (_controller.ReportsPerSecond + " 次/秒  ·  触点 " + _controller.ContactCount +
                   (_controller.HasContact ? ("  (" + _controller.LastRawX + ", " + _controller.LastRawY + ")") : ""))
                : "-";
            Row(g, y, "实时报文", rateText, device); y += 28;
            Row(g, y, "笔注入", _penResult, _penOk); y += 28;
            Row(g, y, "鼠标屏蔽", _controller.Guard.Installed ? "已安装钩子" : "未安装", _controller.Guard.Installed); y += 28;
            Row(g, y, "映射区域", _controller.TargetSummary(), true); y += 28;
            Row(g, y, "快捷键", _controller.HotkeyText() + " / " + _controller.PauseHotkeyText(), !_controller.HasHotkeyConflict);

            string tip = _controller.Enabled
                ? "在下方黑色区域用手指划动：能画出线，说明整条链路正常。"
                : "提示：主开关当前关闭，可直接看绿点验证触控板报文，或点「注入测试笔迹」。";
            using (Font f = Theme.Font(8.4f, FontStyle.Regular))
                Theme.Label(g, tip, f, Theme.Muted, 24, 304);
        }

        private void Row(Graphics g, int y, string name, string value, bool ok)
        {
            using (Font f = Theme.Font(8.6f, FontStyle.Regular))
            {
                Theme.Label(g, name, f, Theme.Muted, 24, y);
                Theme.Label(g, value, f, ok ? Color.FromArgb(200, 207, 220) : Theme.Warn, 110, y);
            }
        }
    }
}
