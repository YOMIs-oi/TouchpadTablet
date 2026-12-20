using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TouchpadTablet
{
    /// <summary>Full-screen overlay used to drag out the drawing rectangle.</summary>
    internal class RegionSelector : Form
    {
        private Point _anchor;
        private Rectangle _rect;
        private bool _dragging;
        private bool _hasRect;
        private float _s = 1f;

        public Rectangle Selected;
        public bool Confirmed;
        public Rectangle CurrentRect { get { return _rect; } }

        private Rectangle ActiveMonitorClientBounds()
        {
            Point center;
            if (_hasRect && _rect.Width > 0 && _rect.Height > 0)
                center = new Point(Bounds.X + _rect.X + _rect.Width / 2, Bounds.Y + _rect.Y + _rect.Height / 2);
            else
                center = Cursor.Position;

            Screen scr = Screen.FromPoint(center);
            Rectangle sb = scr.Bounds;
            return new Rectangle(sb.X - Bounds.X, sb.Y - Bounds.Y, sb.Width, sb.Height);
        }

        private Rectangle ConfirmButton
        {
            get
            {
                Rectangle mon = ActiveMonitorClientBounds();
                int w = (int)Math.Round(250 * _s);
                int h = (int)Math.Round(46 * _s);
                int margin = (int)Math.Round(70 * _s);
                return new Rectangle(mon.X + (mon.Width - w) / 2, mon.Bottom - h - margin, w, h);
            }
        }

        public RegionSelector() : this(Rectangle.Empty) { }

        public RegionSelector(Rectangle preset)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = AppController.VirtualScreen();
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.Black;
            Opacity = 0.45;
            DoubleBuffered = true;
            Cursor = Cursors.Cross;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            Text = "框选画布";

            if (preset.Width >= 80 && preset.Height >= 80)
            {
                Rectangle client = new Rectangle(preset.X - Bounds.X, preset.Y - Bounds.Y, preset.Width, preset.Height);
                _rect = Rectangle.Intersect(client, new Rectangle(0, 0, Bounds.Width, Bounds.Height));
                _hasRect = _rect.Width >= 80 && _rect.Height >= 80;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (Graphics g = CreateGraphics()) _s = g.DpiX / 96f;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { Confirmed = false; Close(); return; }
            if (e.Button != MouseButtons.Left) return;
            if (_hasRect && ConfirmButton.Contains(e.Location)) { Confirm(); return; }
            _anchor = e.Location;
            _rect = new Rectangle(_anchor, Size.Empty);
            _dragging = true;
            _hasRect = false;
            Invalidate();
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!_dragging) return;
            _rect = Normalize(_anchor, e.Location);
            _hasRect = _rect.Width > 4 || _rect.Height > 4;
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _dragging = false;
            _rect = Normalize(_anchor, e.Location);
            _hasRect = _rect.Width >= 80 && _rect.Height >= 80;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (_hasRect) Confirm();
            base.OnMouseDoubleClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Confirmed = false; Close(); return; }
            if (e.KeyCode == Keys.Enter && _hasRect) { Confirm(); return; }
            base.OnKeyDown(e);
        }

        private void Confirm()
        {
            Selected = new Rectangle(Bounds.X + _rect.X, Bounds.Y + _rect.Y, _rect.Width, _rect.Height);
            Confirmed = true;
            Close();
        }

        private static Rectangle Normalize(Point a, Point b)
        {
            return new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            Rectangle mon = ActiveMonitorClientBounds();

            if (_hasRect)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(75, 90, 145, 240)))
                    g.FillRectangle(b, _rect);
                using (Pen p = new Pen(Color.FromArgb(255, 120, 175, 255), 2f * _s))
                    g.DrawRectangle(p, _rect);

                // corner marks
                using (Pen p = new Pen(Color.White, 3f * _s))
                {
                    int c = (int)Math.Round(16 * _s);
                    Rectangle r = _rect;
                    g.DrawLine(p, r.Left, r.Top, r.Left + c, r.Top);
                    g.DrawLine(p, r.Left, r.Top, r.Left, r.Top + c);
                    g.DrawLine(p, r.Right, r.Top, r.Right - c, r.Top);
                    g.DrawLine(p, r.Right, r.Top, r.Right, r.Top + c);
                    g.DrawLine(p, r.Left, r.Bottom, r.Left + c, r.Bottom);
                    g.DrawLine(p, r.Left, r.Bottom, r.Left, r.Bottom - c);
                    g.DrawLine(p, r.Right, r.Bottom, r.Right - c, r.Bottom);
                    g.DrawLine(p, r.Right, r.Bottom, r.Right, r.Bottom - c);
                }

                using (Font f = Theme.Font(10f * _s, FontStyle.Bold))
                {
                    string size = _rect.Width + " × " + _rect.Height;
                    SizeF m = g.MeasureString(size, f);
                    float pad = 10f * _s;
                    float x = Math.Min(_rect.Right + pad, mon.Right - m.Width - pad * 1.4f);
                    float y = Math.Max(_rect.Top - m.Height - pad, mon.Top + pad);
                    using (SolidBrush bg = new SolidBrush(Color.FromArgb(220, 20, 24, 32)))
                        g.FillRectangle(bg, x - 8 * _s, y - 4 * _s, m.Width + 16 * _s, m.Height + 8 * _s);
                    using (SolidBrush b = new SolidBrush(Color.White))
                        g.DrawString(size, f, b, x, y);
                }

                Rectangle btn = ConfirmButton;
                Theme.FillRound(g, btn, 12f * _s, Color.FromArgb(245, 78, 141, 255));
                using (Font f = Theme.Font(10.5f * _s, FontStyle.Bold))
                    Theme.TextCenter(g, "✓ 使用这块区域（回车）", f, Color.White, btn);
            }

            using (Font f = Theme.Font(10f * _s, FontStyle.Regular))
            using (Font fb = Theme.Font(10.5f * _s, FontStyle.Bold))
            {
                string tip = "拖拽框出画布区域";
                string tip2 = "回车 / 双击 确认　·　右键 / Esc 取消";
                SizeF a = g.MeasureString(tip, fb);
                SizeF b2 = g.MeasureString(tip2, f);
                float w = Math.Max(a.Width, b2.Width) + 48 * _s;
                float h = a.Height + b2.Height + 28 * _s;
                RectangleF box = new RectangleF(mon.X + (mon.Width - w) / 2f, mon.Y + 24 * _s, w, h);
                using (GraphicsPath path = Theme.Round(box, 10f * _s))
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(225, 16, 20, 28)))
                    g.FillPath(bg, path);
                using (SolidBrush t = new SolidBrush(Color.FromArgb(245, 245, 250)))
                    g.DrawString(tip, fb, t, box.Left + (w - a.Width) / 2f, box.Top + 8 * _s);
                using (SolidBrush t = new SolidBrush(Color.FromArgb(150, 190, 255)))
                    g.DrawString(tip2, f, t, box.Left + (w - b2.Width) / 2f, box.Top + 12 * _s + a.Height);
            }
        }
    }
}
