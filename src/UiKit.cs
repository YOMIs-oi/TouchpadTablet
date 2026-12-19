using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal static class Theme
    {
        public static readonly Color Background = Color.FromArgb(18, 20, 25);
        public static readonly Color Card = Color.FromArgb(28, 31, 39);
        public static readonly Color CardBorder = Color.FromArgb(40, 45, 56);
        public static readonly Color Track = Color.FromArgb(45, 50, 62);
        public static readonly Color Text = Color.FromArgb(233, 236, 242);
        public static readonly Color Muted = Color.FromArgb(138, 147, 166);
        public static readonly Color Dim = Color.FromArgb(96, 104, 120);
        public static readonly Color Accent = Color.FromArgb(78, 141, 255);
        public static readonly Color AccentDark = Color.FromArgb(44, 76, 134);
        public static readonly Color Good = Color.FromArgb(61, 214, 140);
        public static readonly Color Warn = Color.FromArgb(255, 176, 66);
        public static readonly Color Bad = Color.FromArgb(255, 104, 104);

        private static string _family;

        public static string Family
        {
            get
            {
                if (_family != null) return _family;
                _family = "Microsoft YaHei UI";
                try
                {
                    using (InstalledFontCollection fonts = new InstalledFontCollection())
                    {
                        bool found = false;
                        foreach (FontFamily f in fonts.Families)
                            if (f.Name == "Microsoft YaHei UI") { found = true; break; }
                        if (!found)
                        {
                            foreach (FontFamily f in fonts.Families)
                                if (f.Name == "Microsoft YaHei") { _family = "Microsoft YaHei"; found = true; break; }
                        }
                        if (!found) _family = "Segoe UI";
                    }
                }
                catch { _family = "Segoe UI"; }
                return _family;
            }
        }

        public static Font Font(float size, FontStyle style)
        {
            // pixel units: the DPI scale is applied by the per-control transform,
            // so point sized fonts would be scaled twice
            return new Font(Family, size * 96f / 72f, style, GraphicsUnit.Pixel);
        }

        public static GraphicsPath Round(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2;
            if (radius <= 0.5f) { path.AddRectangle(rect); return path; }
            path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, RectangleF rect, float radius, Color color)
        {
            using (GraphicsPath p = Round(rect, radius))
            using (SolidBrush b = new SolidBrush(color))
                g.FillPath(b, p);
        }

        public static void DrawRound(Graphics g, RectangleF rect, float radius, Color color, float width)
        {
            using (GraphicsPath p = Round(rect, radius))
            using (Pen pen = new Pen(color, width))
                g.DrawPath(pen, p);
        }

        public static void Label(Graphics g, string text, Font font, Color color, float x, float y)
        {
            using (SolidBrush b = new SolidBrush(color))
                g.DrawString(text, font, b, x, y);
        }

        public static void TextRight(Graphics g, string text, Font font, Color color, float right, float y)
        {
            SizeF size = g.MeasureString(text, font);
            using (SolidBrush b = new SolidBrush(color))
                g.DrawString(text, font, b, right - size.Width, y);
        }

        public static void TextCenter(Graphics g, string text, Font font, Color color, RectangleF rect)
        {
            StringFormat sf = new StringFormat();
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            using (SolidBrush b = new SolidBrush(color))
                g.DrawString(text, font, b, rect, sf);
            sf.Dispose();
        }
    }

    /// <summary>Rounded pill switch with a small animation.</summary>
    internal class ToggleSwitch : Control
    {
        private const float DesignWidth = 62f;
        private const float DesignHeight = 34f;

        private bool _checked;
        private float _anim;
        private readonly Timer _timer;
        private bool _hover;

        public event EventHandler CheckedChanged;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(62, 34);
            Cursor = Cursors.Hand;
            _timer = new Timer();
            _timer.Interval = 15;
            _timer.Tick += delegate
            {
                float target = _checked ? 1f : 0f;
                float delta = target - _anim;
                if (Math.Abs(delta) < 0.02f) { _anim = target; _timer.Stop(); }
                else _anim += delta * 0.35f;
                Invalidate();
            };
        }

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                _timer.Start();
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Height / DesignHeight;
            g.ScaleTransform(s, s);

            RectangleF pill = new RectangleF(0, 0, DesignWidth, DesignHeight);
            float radius = DesignHeight / 2f;

            Color off = _hover ? Color.FromArgb(58, 64, 78) : Color.FromArgb(48, 53, 65);
            Color on = Color.FromArgb(
                (int)(Color.FromArgb(58, 64, 78).R + (Theme.Accent.R - 58) * _anim),
                (int)(Color.FromArgb(58, 64, 78).G + (Theme.Accent.G - 64) * _anim),
                (int)(Color.FromArgb(58, 64, 78).B + (Theme.Accent.B - 78) * _anim));
            if (_anim <= 0.001f) on = off;

            Theme.FillRound(g, pill, radius, on);

            float knob = DesignHeight - 8;
            float x = 4 + _anim * (DesignWidth - knob - 8);
            RectangleF knobRect = new RectangleF(x, 4, knob, knob);
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
                g.FillEllipse(shadow, new RectangleF(x + 0.5f, 4.5f, knob, knob));
            using (SolidBrush b = new SolidBrush(_anim > 0.5f ? Color.White : Color.FromArgb(196, 203, 216)))
                g.FillEllipse(b, knobRect);
        }
    }

    internal class FlatSlider : Control
    {
        private const float DesignWidth = 368f;
        private const float DesignHeight = 26f;

        private double _value;
        private bool _dragging;
        private bool _hover;

        public event EventHandler ValueChanged;

        public FlatSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(368, 26);
            Cursor = Cursors.Hand;
        }

        public double Value
        {
            get { return _value; }
            set
            {
                double v = Math.Max(0, Math.Min(1, value));
                if (Math.Abs(v - _value) < 0.0001) return;
                _value = v;
                Invalidate();
                EventHandler h = ValueChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        private void SetFromMouse(int x)
        {
            float s = Width / DesignWidth;
            float pad = 9f * s;
            double t = (x - pad) / Math.Max(1.0, Width - 2 * pad);
            Value = t;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _dragging = true;
            SetFromMouse(e.X);
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            _hover = true;
            if (_dragging) SetFromMouse(e.X);
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            _dragging = false;
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Width / DesignWidth;
            g.ScaleTransform(s, 1f);

            float pad = 9f;
            float cy = DesignHeight / 2f;
            RectangleF track = new RectangleF(pad, cy - 2f, DesignWidth - pad * 2, 4f);
            Theme.FillRound(g, track, 2f, Theme.Track);

            float knobX = pad + (float)(_value * (DesignWidth - pad * 2));
            RectangleF fill = new RectangleF(pad, cy - 2f, Math.Max(0.1f, knobX - pad), 4f);
            Theme.FillRound(g, fill, 2f, Theme.Accent);

            float r = _hover || _dragging ? 9f : 8f;
            using (SolidBrush b = new SolidBrush(Color.White))
                g.FillEllipse(b, new RectangleF(knobX - r, cy - r, r * 2, r * 2));
            using (Pen p = new Pen(Theme.AccentDark, 0.8f))
                g.DrawEllipse(p, new RectangleF(knobX - r, cy - r, r * 2, r * 2));
        }
    }

    internal class Segmented : Control
    {
        private const float DesignWidth = 368f;
        private const float DesignHeight = 38f;

        private string[] _items = new string[0];
        private int _selected;
        private int _hover = -1;

        public event EventHandler SelectedChanged;

        public Segmented()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(368, 38);
            Cursor = Cursors.Hand;
        }

        public string[] Items
        {
            get { return _items; }
            set { _items = value ?? new string[0]; Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return _selected; }
            set
            {
                int v = Math.Max(0, Math.Min(_items.Length - 1, value));
                if (v == _selected) return;
                _selected = v;
                Invalidate();
                EventHandler h = SelectedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        private int HitTest(int x)
        {
            if (_items.Length == 0) return -1;
            float slot = Width / (float)_items.Length;
            int index = (int)(x / slot);
            return Math.Max(0, Math.Min(_items.Length - 1, index));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = HitTest(e.X);
            if (i != _hover) { _hover = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int i = HitTest(e.X);
            if (i >= 0) SelectedIndex = i;
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Width / DesignWidth;
            g.ScaleTransform(s, s);

            Theme.FillRound(g, new RectangleF(0, 0, DesignWidth, DesignHeight), 10f, Theme.Card);

            if (_items.Length == 0) return;
            float slot = DesignWidth / _items.Length;
            RectangleF sel = new RectangleF(_selected * slot + 3, 3, slot - 6, DesignHeight - 6);
            Theme.FillRound(g, sel, 8f, Theme.AccentDark);

            using (Font font = Theme.Font(9.5f, FontStyle.Regular))
            {
                for (int i = 0; i < _items.Length; i++)
                {
                    RectangleF r = new RectangleF(i * slot, 0, slot, DesignHeight);
                    Color c = i == _selected ? Color.White : (_hover == i ? Theme.Text : Theme.Muted);
                    Theme.TextCenter(g, _items[i], font, c, r);
                }
            }
        }
    }

    internal class FlatButton : Control
    {
        private bool _hover;
        private bool _primary;
        public float DesignHeight = 40f;

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        public bool Primary
        {
            get { return _primary; }
            set { _primary = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Height / DesignHeight;
            g.ScaleTransform(s, s);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width / s - 1, DesignHeight - 1);
            if (_primary)
            {
                Theme.FillRound(g, r, 9f, _hover ? Color.FromArgb(96, 155, 255) : Theme.Accent);
            }
            else
            {
                Theme.FillRound(g, r, 9f, _hover ? Color.FromArgb(46, 52, 65) : Theme.Card);
                Theme.DrawRound(g, r, 9f, Theme.CardBorder, 1f);
            }

            using (Font font = Theme.Font(9.5f, FontStyle.Regular))
            {
                Color c = _primary ? Color.White : (_hover ? Theme.Text : Color.FromArgb(196, 203, 216));
                Theme.TextCenter(g, Text, font, c, new RectangleF(0, 0, Width / s, DesignHeight));
            }
        }
    }

    internal class HotkeyBox : Control
    {
        private const float DesignHeight = 28f;
        private int _modifiers;
        private int _key;
        private bool _capturing;

        public event EventHandler Changed;
        public event EventHandler CaptureStarted;

        public HotkeyBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            BackColor = Theme.Card;
            TabStop = true;
            Cursor = Cursors.Hand;
            Size = new Size(240, 28);
        }

        public int Modifiers { get { return _modifiers; } set { _modifiers = value; Invalidate(); } }
        public int Key { get { return _key; } set { _key = value; Invalidate(); } }
        public bool Capturing { get { return _capturing; } }

        public void BeginCapture()
        {
            if (_capturing) return;
            _capturing = true;
            Focus();
            EventHandler h = CaptureStarted;
            if (h != null) h(this, EventArgs.Empty);
            Invalidate();
        }

        private void EndCapture()
        {
            if (!_capturing) return;
            _capturing = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            BeginCapture();
            base.OnMouseDown(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            EndCapture();
            base.OnLostFocus(e);
        }

        private static bool IsModifier(Keys key)
        {
            return key == Keys.ControlKey || key == Keys.LControlKey || key == Keys.RControlKey ||
                   key == Keys.Menu || key == Keys.LMenu || key == Keys.RMenu ||
                   key == Keys.ShiftKey || key == Keys.LShiftKey || key == Keys.RShiftKey ||
                   key == Keys.LWin || key == Keys.RWin;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!_capturing) { base.OnKeyDown(e); return; }

            e.Handled = true;
            e.SuppressKeyPress = true;

            if (e.KeyCode == Keys.Escape) { EndCapture(); return; }
            if (IsModifier(e.KeyCode)) return;

            int mods = 0;
            if ((Control.ModifierKeys & Keys.Control) != 0) mods |= 0x0002;
            if ((Control.ModifierKeys & Keys.Alt) != 0) mods |= 0x0001;
            if ((Control.ModifierKeys & Keys.Shift) != 0) mods |= 0x0004;
            if (Native.IsKeyDown(0x5B) || Native.IsKeyDown(0x5C)) mods |= 0x0008;

            if (mods == 0) return;   // a plain key would steal normal typing

            _modifiers = mods;
            _key = (int)e.KeyCode;
            _capturing = false;
            Invalidate();
            EventHandler h = Changed;
            if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            float s = Height / DesignHeight;
            g.ScaleTransform(s, s);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width / s - 1f, DesignHeight - 1f);
            Theme.FillRound(g, r, 8f, _capturing ? Color.FromArgb(40, 52, 74) : Color.FromArgb(32, 36, 45));
            Theme.DrawRound(g, r, 8f, _capturing ? Theme.Accent : Color.FromArgb(64, 71, 86), 1f);

            string text = _capturing ? "请按下快捷键…" : AppController.FormatHotkey(_modifiers, _key);
            using (Font f = Theme.Font(8.8f, FontStyle.Regular))
                Theme.TextCenter(g, text, f, _capturing ? Color.FromArgb(150, 190, 255) : Theme.Text,
                    new RectangleF(0, 0, Width / s, DesignHeight));
        }
    }
}
