using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

// Renders the application icon (.ico, PNG compressed entries) so the exe and
// the tray do not ship with a generic icon.
static class Program
{
    static void Main(string[] args)
    {
        string output = args.Length > 0 ? args[0] : "app.ico";
        int[] sizes = new int[] { 16, 24, 32, 48, 64, 128, 256 };

        List<byte[]> pngs = new List<byte[]>();
        foreach (int size in sizes) pngs.Add(Render(size));

        using (FileStream fs = new FileStream(output, FileMode.Create))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)sizes.Length);

            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)0);
                w.Write((byte)0);
                w.Write((ushort)1);
                w.Write((ushort)32);
                w.Write(pngs[i].Length);
                w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (byte[] data in pngs) w.Write(data);
        }
        Console.WriteLine("wrote " + output);
    }

    static byte[] Render(int size)
    {
        using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                float pad = size * 0.04f;
                RectangleF rect = new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad);
                float radius = size * 0.24f;

                using (GraphicsPath path = Round(rect, radius))
                using (LinearGradientBrush brush = new LinearGradientBrush(rect,
                    Color.FromArgb(92, 156, 255), Color.FromArgb(46, 92, 194), 45f))
                    g.FillPath(brush, path);

                float thickness = Math.Max(1.4f, size * 0.085f);
                using (Pen pen = new Pen(Color.White, thickness))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, size * 0.28f, size * 0.73f, size * 0.70f, size * 0.30f);
                }
                using (SolidBrush b = new SolidBrush(Color.White))
                {
                    float d = size * 0.12f;
                    g.FillEllipse(b, size * 0.63f, size * 0.24f, d, d);
                    g.FillRectangle(b, size * 0.25f, size * 0.78f, size * 0.34f, size * 0.055f);
                }
            }
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                return ms.ToArray();
            }
        }
    }

    static GraphicsPath Round(RectangleF r, float radius)
    {
        GraphicsPath p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
