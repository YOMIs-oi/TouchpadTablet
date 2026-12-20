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
    /// Guesses the canvas area inside a window: the largest uniform rectangular region
    /// painted in a flat colour. Drawing apps always have one big uniform canvas
    /// surrounded by tool panels, which is exactly what this looks for.
    /// </summary>
    internal static class CanvasDetector
    {
        private const int GridW = 160;
        private const int GridH = 100;
        private const int Tolerance = 18;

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

                small = new Bitmap(GridW, GridH, PixelFormat.Format32bppArgb);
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

        private static Bitmap Capture(Rectangle clientRect, IntPtr hwnd)
        {
            int w = Math.Max(1, Math.Min(clientRect.Width, 8192));
            int h = Math.Max(1, Math.Min(clientRect.Height, 8192));
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                try { g.CopyFromScreen(clientRect.Left, clientRect.Top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy); }
                catch { }
            }

            if (IsBlank(bmp) && hwnd != IntPtr.Zero)
            {
                try
                {
                    Native.RECT wr;
                    if (Native.GetWindowRect(hwnd, out wr))
                    {
                        int ww = Math.Max(1, wr.Right - wr.Left);
                        int wh = Math.Max(1, wr.Bottom - wr.Top);
                        using (Bitmap fullWin = new Bitmap(ww, wh, PixelFormat.Format32bppArgb))
                        {
                            using (Graphics g = Graphics.FromImage(fullWin))
                            {
                                IntPtr hdc = g.GetHdc();
                                try { Native.PrintWindow(hwnd, hdc, 2 /* PW_RENDERFULLCONTENT */); }
                                finally { g.ReleaseHdc(hdc); }
                            }
                            int ox = clientRect.Left - wr.Left;
                            int oy = clientRect.Top - wr.Top;
                            Rectangle src = Rectangle.Intersect(new Rectangle(ox, oy, w, h), new Rectangle(0, 0, ww, wh));
                            if (src.Width > 0 && src.Height > 0)
                            {
                                using (Graphics g = Graphics.FromImage(bmp))
                                    g.DrawImage(fullWin, new Rectangle(0, 0, w, h), src, GraphicsUnit.Pixel);
                            }
                        }
                    }
                    else
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            IntPtr hdc = g.GetHdc();
                            try { Native.PrintWindow(hwnd, hdc, 2 /* PW_RENDERFULLCONTENT */); }
                            finally { g.ReleaseHdc(hdc); }
                        }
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
            int stepX = Math.Max(1, bmp.Width / 40);
            int stepY = Math.Max(1, bmp.Height / 40);
            for (int y = 0; y < bmp.Height; y += stepY)
                for (int x = 0; x < bmp.Width; x += stepX)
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

        private static Color[] ReadGridPixels(Bitmap small)
        {
            Color[] raw = new Color[GridW * GridH];
            BitmapData data = small.LockBits(new Rectangle(0, 0, GridW, GridH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] buf = new byte[stride * GridH];
                Marshal.Copy(data.Scan0, buf, 0, buf.Length);
                for (int y = 0; y < GridH; y++)
                {
                    int row = y * stride;
                    int dstRow = y * GridW;
                    for (int x = 0; x < GridW; x++)
                    {
                        int off = row + x * 4;
                        raw[dstRow + x] = Color.FromArgb(buf[off + 2], buf[off + 1], buf[off]);
                    }
                }
            }
            finally
            {
                small.UnlockBits(data);
            }
            return raw;
        }

        private static Rectangle Analyse(Bitmap small, Rectangle windowRect)
        {
            // 3x3 median filter: erases thin brush strokes / grid lines so a canvas that
            // already has some drawing on it still reads as one flat colour
            Color[] raw = ReadGridPixels(small);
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
            long[] sumR = new long[4096], sumG = new long[4096], sumB = new long[4096];
            for (int i = 0; i < pixels.Length; i++)
            {
                Color c = pixels[i];
                int bin = ((c.R >> 4) << 8) | ((c.G >> 4) << 4) | (c.B >> 4);
                bins[bin]++;
                sumR[bin] += c.R;
                sumG[bin] += c.G;
                sumB[bin] += c.B;
            }

            // try the most common colours: the canvas may be white while the
            // dominant colour is a large dark panel around it
            int minBinPixels = GridW * GridH / 20;
            List<int> top = new List<int>();
            for (int i = 0; i < bins.Length; i++)
            {
                if (bins[i] < minBinPixels) continue;
                top.Add(i);
            }
            top.Sort(delegate(int a, int b) { return bins[b].CompareTo(bins[a]); });

            Rectangle best = windowRect;
            double bestScore = 0;
            int minBlobPixels = GridW * GridH / 16;
            int[] candidates = top.GetRange(0, Math.Min(6, top.Count)).ToArray();

            foreach (int bin in candidates)
            {
                int count = bins[bin];
                if (count < minBlobPixels) continue;
                int kr = (int)(sumR[bin] / count);
                int kg = (int)(sumG[bin] / count);
                int kb = (int)(sumB[bin] / count);

                bool[] mask = new bool[GridW * GridH];
                for (int i = 0; i < mask.Length; i++)
                {
                    Color c = pixels[i];
                    mask[i] = Math.Abs(c.R - kr) <= Tolerance &&
                              Math.Abs(c.G - kg) <= Tolerance &&
                              Math.Abs(c.B - kb) <= Tolerance;
                }

                int x0, y0, x1, y1, blob;
                if (!LargestBlob(mask, GridW, GridH, out x0, out y0, out x1, out y1, out blob)) continue;
                if (blob < minBlobPixels) continue;

                Rectangle found = new Rectangle(
                    windowRect.Left + (int)Math.Floor(x0 * (double)windowRect.Width / GridW),
                    windowRect.Top + (int)Math.Floor(y0 * (double)windowRect.Height / GridH),
                    (int)Math.Ceiling((x1 - x0 + 1) * (double)windowRect.Width / GridW),
                    (int)Math.Ceiling((y1 - y0 + 1) * (double)windowRect.Height / GridH));

                found = Rectangle.Intersect(found, windowRect);
                if (found.Width < 200 || found.Height < 200) continue;

                // A real canvas is a solid rectangle sitting inside the window;
                // surrounding UI frames touch edges and have low rectangular fill ratio.
                int boxCells = Math.Max(1, (x1 - x0 + 1) * (y1 - y0 + 1));
                double fillRatio = blob / (double)boxCells;
                if (fillRatio < 0.45) continue;

                bool touchesEdge = x0 <= 1 || y0 <= 1 || x1 >= GridW - 2 || y1 >= GridH - 2;
                double score = blob * fillRatio * fillRatio * (touchesEdge ? 0.35 : 1.0);

                if (score <= bestScore) continue;
                bestScore = score;
                best = found;
            }
            return best;
        }

        /// <summary>
        /// Biggest 4-connected blob of true pixels in the mask, returned as its bounding box.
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
                if (!mask[start] || seen[start]) continue;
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

                    if (x > 0 && mask[idx - 1] && !seen[idx - 1]) { seen[idx - 1] = true; stack[top++] = idx - 1; }
                    if (x < w - 1 && mask[idx + 1] && !seen[idx + 1]) { seen[idx + 1] = true; stack[top++] = idx + 1; }
                    if (y > 0 && mask[idx - w] && !seen[idx - w]) { seen[idx - w] = true; stack[top++] = idx - w; }
                    if (y < h - 1 && mask[idx + w] && !seen[idx + w]) { seen[idx + w] = true; stack[top++] = idx + w; }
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
