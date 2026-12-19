using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal static class TrayIcon
    {
        private static Icon _on;
        private static Icon _off;

        public static Icon Build(bool enabled)
        {
            if (enabled && _on != null) return _on;
            if (!enabled && _off != null) return _off;

            Bitmap bmp = new Bitmap(32, 32);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                RectangleF r = new RectangleF(1, 1, 30, 30);
                Color top = enabled ? Color.FromArgb(96, 158, 255) : Color.FromArgb(96, 102, 116);
                Color bottom = enabled ? Color.FromArgb(52, 96, 196) : Color.FromArgb(70, 76, 88);
                using (LinearGradientBrush b = new LinearGradientBrush(r, top, bottom, 45f))
                using (GraphicsPath p = Theme.Round(r, 8f))
                    g.FillPath(b, p);

                using (Pen pen = new Pen(Color.White, 2.6f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, 8.5f, 23.5f, 22f, 10f);
                }
                using (SolidBrush b = new SolidBrush(Color.White))
                {
                    g.FillEllipse(b, 19.4f, 7.6f, 3.8f, 3.8f);
                    g.FillRectangle(b, 7f, 25f, 11f, 2.2f);
                }
            }

            IntPtr handle = bmp.GetHicon();
            Icon icon = Icon.FromHandle(handle);
            if (enabled) _on = icon; else _off = icon;
            bmp.Dispose();
            return icon;
        }
    }
}
