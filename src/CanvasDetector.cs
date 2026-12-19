using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TouchpadTablet
{
    internal enum CanvasResult { Found, WholeWindow, CaptureFailed }

    /// <summary>
    /// Guesses the canvas area inside a window: the largest rectangle painted in a
    /// single flat colour.  Drawing apps always have one big uniform canvas
    /// surrounded by panels, which is exactly what this looks for.
    /// </summary>
    internal static class CanvasDetector
    {
        private const int GridW = 160;
        private const int GridH = 100;
        private const int Tolerance = 18;

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

        public static Rectangle Detect(Rectangle windowRect, IntPtr hwnd, out CanvasResult result)
        {
            result = CanvasResult.WholeWindow;
            if (windowRect.Width < 120 || windowRect.Height < 120) return windowRect;

            Bitmap full;
            try { full = Capture(windowRect, hwnd); }
            catch (Exception ex)
            {
                AppPaths.Log("canvas capture failed: " + ex.Message);
                result = CanvasResult.CaptureFailed;
                return windowRect;
            }

            Bitmap small = null;
            try
            {
                if (IsBlank(full))
                {
                    AppPaths.Log("canvas capture looks blank (protected / GPU window)");
                    full.Dispose();
                    result = CanvasResult.CaptureFailed;
                    return windowRect;
                }

                small = new Bitmap(GridW, GridH);
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(full, new Rectangle(0, 0, GridW, GridH));
                }
                full.Dispose();
                full = null;

                SaveDebug(small);
                Rectangle found = Analyse(small, windowRect);
                if (found == windowRect) { result = CanvasResult.WholeWindow; return windowRect; }
                result = CanvasResult.Found;
                AppPaths.Log("canvas detected: " + found);
                return found;
            }
            catch (Exception ex)
            {
                AppPaths.Log("canvas detect failed: " + ex.Message);
                result = CanvasResult.WholeWindow;
                return windowRect;
            }
            finally
            {
                if (full != null) full.Dispose();
                if (small != null) small.Dispose();
            }
        }

        private static Bitmap Capture(Rectangle rect, IntPtr hwnd)
        {
            int w = Math.Min(rect.Width, 2560);
            int h = Math.Min(rect.Height, 1600);
            Bitmap bmp = new Bitmap(w, h);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                try { g.CopyFromScreen(rect.Left, rect.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy); }
                catch { }
            }

            if (IsBlank(bmp) && hwnd != IntPtr.Zero)
            {
                try
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        IntPtr hdc = g.GetHdc();
                        try { PrintWindow(hwnd, hdc, 2 /* PW_RENDERFULLCONTENT */); }
                        finally { g.ReleaseHdc(hdc); }
                    }
                    AppPaths.Log("canvas: used PrintWindow fallback");
                }
                catch { }
            }
            return bmp;
        }

        private static bool IsBlank(Bitmap bmp)
        {
            int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
            for (int y = 0; y < bmp.Height; y += 17)
                for (int x = 0; x < bmp.Width; x += 17)
                {
                    Color c = bmp.GetPixel(x, y);
                    if (c.R < minR) minR = c.R; if (c.R > maxR) maxR = c.R;
                    if (c.G < minG) minG = c.G; if (c.G > maxG) maxG = c.G;
                    if (c.B < minB) minB = c.B; if (c.B > maxB) maxB = c.B;
                }
            return (maxR - minR) < 6 && (maxG - minG) < 6 && (maxB - minB) < 6;
        }

        private static void SaveDebug(Bitmap small)
        {
            try
            {
                using (Bitmap big = new Bitmap(GridW * 4, GridH * 4))
                {
                    using (Graphics g = Graphics.FromImage(big))
                    {
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(small, new Rectangle(0, 0, big.Width, big.Height));
                    }
                    big.Save(System.IO.Path.Combine(AppPaths.Dir, "canvas-capture.png"), ImageFormat.Png);
                }
            }
            catch { }
        }

        public static Rectangle AnalyseForTest(Bitmap small, Rectangle windowRect) { return Analyse(small, windowRect); }

        private static Rectangle Analyse(Bitmap small, Rectangle windowRect)
        {
            // median filter: erases thin brush strokes / grid lines so a canvas that
            // already has some drawing on it still reads as one flat colour
            Color[] raw = new Color[GridW * GridH];
            for (int y = 0; y < GridH; y++)
                for (int x = 0; x < GridW; x++)
                    raw[y * GridW + x] = small.GetPixel(x, y);

            Color[] pixels = new Color[GridW * GridH];
            int[] rs = new int[9], gs = new int[9], bs = new int[9];
            for (int y = 0; y < GridH; y++)
                for (int x = 0; x < GridW; x++)
                {
                    int n = 0;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = Math.Min(GridW - 1, Math.Max(0, x + dx));
                            int yy = Math.Min(GridH - 1, Math.Max(0, y + dy));
                            Color c = raw[yy * GridW + xx];
                            rs[n] = c.R; gs[n] = c.G; bs[n] = c.B; n++;
                        }
                    Array.Sort(rs); Array.Sort(gs); Array.Sort(bs);
                    pixels[y * GridW + x] = Color.FromArgb(rs[4], gs[4], bs[4]);
                }

            int[] bins = new int[4096];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color c = pixels[i];
                bins[((c.R >> 4) << 8) | ((c.G >> 4) << 4) | (c.B >> 4)]++;
            }



            // try the most common colours: the canvas may be white while the
            // dominant colour is a large dark panel around it
            List<int> top = new List<int>();
            for (int i = 0; i < bins.Length; i++)
            {
                if (bins[i] < GridW * GridH / 20) continue;
                top.Add(i);
            }
            top.Sort(delegate(int a, int b) { return bins[b].CompareTo(bins[a]); });

            Rectangle best = windowRect;
            int bestArea = 0;
            int[] candidates = top.GetRange(0, Math.Min(5, top.Count)).ToArray();
            foreach (int bin in candidates)
            {
                if (bins[bin] < GridW * GridH / 10) continue;
                Color key = Color.FromArgb(((bin >> 8) & 0xF) * 17, ((bin >> 4) & 0xF) * 17, (bin & 0xF) * 17);
                bool[] mask = new bool[GridW * GridH];
                for (int i = 0; i < mask.Length; i++)
                {
                    Color c = pixels[i];
                    mask[i] = Math.Abs(c.R - key.R) <= Tolerance &&
                              Math.Abs(c.G - key.G) <= Tolerance &&
                              Math.Abs(c.B - key.B) <= Tolerance;
                }

                int x0, y0, x1, y1, blob;
                if (!LargestBlob(mask, GridW, GridH, out x0, out y0, out x1, out y1, out blob)) continue;
                if (blob < GridW * GridH / 12) continue;

                Rectangle found = new Rectangle(
                    windowRect.Left + (int)Math.Floor(x0 * (double)windowRect.Width / GridW),
                    windowRect.Top + (int)Math.Floor(y0 * (double)windowRect.Height / GridH),
                    (int)Math.Ceiling((x1 - x0 + 1) * (double)windowRect.Width / GridW),
                    (int)Math.Ceiling((y1 - y0 + 1) * (double)windowRect.Height / GridH));

                found = Rectangle.Intersect(found, windowRect);
                if (found.Width < 200 || found.Height < 200) continue;

                // a real canvas sits inside the window; side panels and toolbars
                // run all the way to an edge, so penalise boxes that touch one
                bool touchesEdge = x0 <= 1 || y0 <= 1 || x1 >= GridW - 2 || y1 >= GridH - 2;
                int score = (int)(blob * (touchesEdge ? 0.4 : 1.0));

                if (score <= bestArea) continue;
                bestArea = score;
                best = found;
            }
            return best;
        }

        /// <summary>
        /// Biggest 4-connected blob of the mask, returned as its bounding box.
        /// The canvas usually has brush strokes on it, so a largest-rectangle
        /// search shrinks to a corner; the blob's box still spans the whole canvas.
        /// </summary>
        private static bool LargestBlob(bool[] mask, int w, int h, out int bx0, out int by0, out int bx1, out int by1, out int bestSize)
        {
            bx0 = by0 = bx1 = by1 = 0;
            bestSize = 0;
            bool[] seen = new bool[mask.Length];
            int[] stack = new int[mask.Length];

            for (int start = 0; start < mask.Length; start++)
            {
                if (mask[start] || seen[start]) continue;
                int top = 0;
                stack[top++] = start;
                seen[start] = true;
                int size = 0;
                int minX = w, maxX = 0, minY = h, maxY = 0;

                while (top > 0)
                {
                    int idx = stack[--top];
                    int x = idx % w;
                    int y = idx / w;
                    size++;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;

                    if (x > 0 && !mask[idx - 1] && !seen[idx - 1]) { seen[idx - 1] = true; stack[top++] = idx - 1; }
                    if (x < w - 1 && !mask[idx + 1] && !seen[idx + 1]) { seen[idx + 1] = true; stack[top++] = idx + 1; }
                    if (y > 0 && !mask[idx - w] && !seen[idx - w]) { seen[idx - w] = true; stack[top++] = idx - w; }
                    if (y < h - 1 && !mask[idx + w] && !seen[idx + w]) { seen[idx + w] = true; stack[top++] = idx + w; }
                }

                if (size > bestSize)
                {
                    bestSize = size;
                    bx0 = minX; bx1 = maxX; by0 = minY; by1 = maxY;
                }
            }
            return bestSize > 0;
        }


    }
}
