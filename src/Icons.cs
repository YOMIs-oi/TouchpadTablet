using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace TouchpadTablet
{
    internal enum TrayState { Off = 0, Active = 1, Paused = 2 }

    internal static class TrayIcon
    {
        private static readonly Icon[] _cache = new Icon[3];

        public static Icon Build(TrayState state)
        {
            int idx = (int)state;
            if (_cache[idx] != null) return _cache[idx];

            Bitmap bmp = new Bitmap(32, 32);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                RectangleF r = new RectangleF(1, 1, 30, 30);
                Color top, bottom;
                if (state == TrayState.Active)
                {
                    top = Color.FromArgb(96, 158, 255);
                    bottom = Color.FromArgb(52, 96, 196);
                }
                else if (state == TrayState.Paused)
                {
                    top = Color.FromArgb(255, 190, 78);
                    bottom = Color.FromArgb(204, 130, 34);
                }
                else
                {
                    top = Color.FromArgb(96, 102, 116);
                    bottom = Color.FromArgb(70, 76, 88);
                }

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
            Icon cloned;
            try
            {
                using (Icon temp = Icon.FromHandle(handle))
                    cloned = (Icon)temp.Clone();
            }
            finally
            {
                Native.DestroyIcon(handle);
                bmp.Dispose();
            }

            _cache[idx] = cloned;
            return cloned;
        }
    }
}
