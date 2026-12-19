using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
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
            Checked = !Checked;
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Height / 28f;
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

            using (Font f = Theme.Font(9f, FontStyle.Regular))
                Theme.Label(g, Text, f, _hover ? Theme.Text : Color.FromArgb(200, 207, 220), 24, 5);
        }
    }

    /// <summary>Small canvas that shows pen pointers arriving as WM_POINTER messages.</summary>
    internal class PenCanvas : Control
    {
        private readonly List<PointF> _points = new List<PointF>();
        private IntPtr _device = IntPtr.Zero;
        public string LastError = "";
        public int Received;
        public bool DeviceReady { get { return _device != IntPtr.Zero; } }

        public PenCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.FromArgb(16, 18, 23);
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
            return true;
        }

        public void InjectDemo()
        {
            if (!CreateDevice()) return;
            Point origin = PointToScreen(new Point(0, 0));
            int x0 = origin.X + 24, y0 = origin.Y + 24;
            int x1 = origin.X + Width - 24, y1 = origin.Y + Height - 24;
            int steps = 40;
            for (int i = 0; i <= steps; i++)
            {
                Native.POINTER_TYPE_INFO info = new Native.POINTER_TYPE_INFO();
                info.type = Native.PT_PEN;
                Native.POINTER_PEN_INFO pen = new Native.POINTER_PEN_INFO();
                pen.pointerInfo.pointerType = Native.PT_PEN;
                pen.pointerInfo.pointerId = 7;
                pen.pointerInfo.ptPixelLocation = new Native.POINT { X = x0 + (x1 - x0) * i / steps, Y = y0 + (y1 - y0) * i / steps };
                pen.pointerInfo.ptPixelLocationRaw = pen.pointerInfo.ptPixelLocation;
                pen.pointerInfo.ptHimetricLocation = pen.pointerInfo.ptPixelLocation;
                pen.pointerInfo.ptHimetricLocationRaw = pen.pointerInfo.ptPixelLocation;
                if (i == 0) pen.pointerInfo.pointerFlags = Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_INCONTACT | Native.POINTER_FLAG_DOWN | Native.POINTER_FLAG_PRIMARY;
                else if (i == steps) pen.pointerInfo.pointerFlags = Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_UP;
                else pen.pointerInfo.pointerFlags = Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_INCONTACT | Native.POINTER_FLAG_UPDATE;
                pen.penMask = Native.PEN_MASK_PRESSURE;
                pen.pressure = (uint)(200 + 800 * i / steps);
                info.penInfo = pen;
                Native.InjectSyntheticPointerInput(_device, ref info, 1);
                System.Threading.Thread.Sleep(5);
                Application.DoEvents();
            }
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
                    int lx = info.pointerInfo.ptPixelLocation.X - origin.X;
                    int ly = info.pointerInfo.ptPixelLocation.Y - origin.Y;
                    if (msg == 0x0246) _points.Clear();
                    _points.Add(new PointF(lx, ly));
                    if (_points.Count > 600) _points.RemoveAt(0);
                    Received++;
                    Invalidate();
                }
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using (Pen grid = new Pen(Color.FromArgb(30, 34, 42), 1f))
            {
                for (int x = 20; x < Width; x += 20) g.DrawLine(grid, x, 0, x, Height);
                for (int y = 20; y < Height; y += 20) g.DrawLine(grid, 0, y, Width, y);
            }

            if (_points.Count > 1)
            {
                using (Pen pen = new Pen(Color.FromArgb(120, 200, 255), 2.4f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLines(pen, _points.ToArray());
                }
            }
            else if (Received == 0)
            {
                using (Font f = Theme.Font(9f, FontStyle.Regular))
                    Theme.TextCenter(g, "把一根手指放在触控板上划动", f, Theme.Dim,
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
        private const int W = 460, H = 516;
        private readonly AppController _controller;
        private float _s = 1f;
        private PenCanvas _canvas;
        private FlatButton _inject, _close;
        private string _penResult = "未测试";
        private bool _penOk;
        private Timer _timer;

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

            _canvas = new PenCanvas();
            _canvas.Bounds = new Rectangle(S(24), S(296), S(412), S(140));
            Controls.Add(_canvas);

            _inject = new FlatButton();
            _inject.Text = "注入测试笔迹";
            _inject.BackColor = Theme.Background;
            _inject.Bounds = new Rectangle(S(24), S(452), S(140), S(36));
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
            Controls.Add(_inject);

            _close = new FlatButton();
            _close.Text = "关闭";
            _close.Primary = true;
            _close.BackColor = Theme.Background;
            _close.Bounds = new Rectangle(S(340), S(452), S(96), S(36));
            _close.Click += delegate { Close(); };
            Controls.Add(_close);

            _penOk = _canvas.CreateDevice();
            _penResult = _penOk ? "可用" : "不可用";

            _timer = new Timer();
            _timer.Interval = 200;
            _timer.Tick += delegate { Invalidate(); };
            _timer.Start();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ClientSize = new Size(S(W), S(H));
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_timer != null) _timer.Stop();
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
                Theme.Label(g, "自检", f, Theme.Text, 24, 16);

            bool device = _controller.Device != null;
            int y = 74;
            Row(g, y, "触控板", device ? _controller.Device.Name : "未找到", device); y += 30;
            Row(g, y, "解析范围", device ? (_controller.Device.MaxX + " × " + _controller.Device.MaxY) : "-", device); y += 30;
            Row(g, y, "报文速率", device ? (_controller.ReportsPerSecond + " 次/秒") : "-", device); y += 30;
            Row(g, y, "触点", device ? _controller.ContactCount.ToString() : "-", device); y += 30;
            Row(g, y, "笔注入", _penResult, _penOk); y += 30;
            Row(g, y, "鼠标屏蔽", _controller.Guard.Installed ? "已启用" : "未启用", _controller.Guard.Installed); y += 30;
            Row(g, y, "快捷键", _controller.HotkeyText() + " / " + _controller.PauseHotkeyText(), true); y += 30;

            using (Font f = Theme.Font(8.6f, FontStyle.Regular))
                Theme.Label(g, "在下方黑色区域用手指划动：能画出线，说明整条链路正常。", f, Theme.Muted, 24, 274);
        }

        private void Row(Graphics g, int y, string name, string value, bool ok)
        {
            using (Font f = Theme.Font(8.8f, FontStyle.Regular))
            {
                Theme.Label(g, name, f, Theme.Muted, 24, y);
                Theme.Label(g, value, f, ok ? Color.FromArgb(200, 207, 220) : Theme.Warn, 118, y);
            }
        }
    }
}
