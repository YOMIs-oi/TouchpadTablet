using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal static class Program
    {
        public static int ShowWindowMessage;

        [STAThread]
        static void Main(string[] args)
        {
            ShowWindowMessage = Native.RegisterWindowMessageW("TouchpadTablet.Activate.v2");

            bool hidden = false, diag = false, selftest = false;
            string shot = null, dshot = null;
            foreach (string a in args)
            {
                if (a == "--tray" || a == "/tray") hidden = true;
                else if (a == "--diag") diag = true;
                else if (a == "--selftest-logic") selftest = true;
                else if (a.StartsWith("--shot=")) shot = a.Substring(7);
                else if (a.StartsWith("--dshot=")) dshot = a.Substring(8);
            }

            EnableDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // developer modes never touch the single instance guard
            if (selftest) { RunLogicSelfTest(); return; }
            if (shot != null) { RenderShot(shot); return; }
            if (dshot != null) { RenderDialogShot(dshot); return; }
            if (diag) { RunDiag(); return; }
            if (Array.IndexOf(args, "--picktest") >= 0) { RunPickTest(); return; }
            foreach (string a in args)
            {
                if (a.StartsWith("--canvasimg="))
                {
                    RunCanvasImageTest(a.Substring(12));
                    return;
                }
                if (a.StartsWith("--canvastest="))
                {
                    RunCanvasTest(a.Substring(13));
                    return;
                }
            }

            bool created;
            using (Mutex mutex = new Mutex(true, "TouchpadTablet.SingleInstance.7F1C.v2", out created))
            {
                if (!created)
                {
                    // already running: wake the existing instance cleanly (even if hidden in tray)
                    IntPtr existing = Native.FindWindowW(null, "触控板数位板");
                    if (existing != IntPtr.Zero)
                    {
                        if (ShowWindowMessage != 0)
                            Native.PostMessageW(existing, ShowWindowMessage, IntPtr.Zero, IntPtr.Zero);
                        else
                        {
                            Native.ShowWindow(existing, Native.IsIconic(existing) ? 9 : 5);
                            Native.SetForegroundWindow(existing);
                        }
                    }
                    return;
                }

                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    AppPaths.Log("FATAL: " + e.Exception);
                    MessageBox.Show("出错了：\r\n" + e.Exception.Message, "触控板数位板",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    AppPaths.Log("UNHANDLED: " + e.ExceptionObject);
                };

                AppPaths.Log("---- start (hidden=" + hidden + ") ----");
                using (MainForm form = new MainForm(hidden))
                {
                    Application.Run(form);
                }
                AppPaths.Log("---- exit ----");
            }
        }

        private static void RunLogicSelfTest()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int failures = 0;

            // 1. OneEuroFilter dynamic configuration test
            OneEuroFilter fast = new OneEuroFilter(12.0, 0.02, 1.0);
            OneEuroFilter smooth = new OneEuroFilter(0.5, 0.002, 1.0);
            fast.Filter(0, 0.008); smooth.Filter(0, 0.008);
            double fStep = fast.Filter(100, 0.008);
            double sStep = smooth.Filter(100, 0.008);
            if (!(fStep > sStep + 10.0)) { failures++; sb.AppendLine("FAIL: OneEuroFilter cutoff did not affect response: fast=" + fStep + " smooth=" + sStep); }
            else sb.AppendLine("PASS: OneEuroFilter fast=" + fStep.ToString("0.0") + " > smooth=" + sStep.ToString("0.0"));

            fast.Configure(0.5, 0.002, 1.0);
            fast.Filter(0, 0.008);
            double reconfStep = fast.Filter(100, 0.008);
            if (Math.Abs(reconfStep - sStep) > 0.001) { failures++; sb.AppendLine("FAIL: OneEuroFilter.Configure mismatch"); }
            else sb.AppendLine("PASS: OneEuroFilter.Configure works");

            // 2. CoordinateMapper physical aspect ratio & target clamping test
            CoordinateMapper map = new CoordinateMapper();
            map.Target = new Rectangle(100, 50, 1000, 1000);
            map.SrcMaxX = 1000;
            map.SrcMaxY = 1000; // square logical, but 2:1 physical touchpad!
            map.PhysicalAspect = 2.0;
            map.Margin = 0.05;
            map.KeepAspect = true;
            map.Recalculate();
            double sx0, sy0, sx1, sy1;
            map.Map(50, 50, out sx0, out sy0);
            map.Map(950, 950, out sx1, out sy1);
            double mappedAspect = (sx1 - sx0) / Math.Max(1.0, sy1 - sy0);
            if (Math.Abs(mappedAspect - 2.0) > 0.02) { failures++; sb.AppendLine("FAIL: PhysicalAspect expected 2.0 got " + mappedAspect); }
            else sb.AppendLine("PASS: CoordinateMapper PhysicalAspect=" + mappedAspect.ToString("0.00"));

            // Clamping test in margin zone
            double cx, cy;
            map.Map(0, 0, out cx, out cy);
            if (cx < map.Target.Left || cy < map.Target.Top) { failures++; sb.AppendLine("FAIL: CoordinateMapper clamp failed: " + cx + "," + cy); }
            else sb.AppendLine("PASS: CoordinateMapper clamps inside target");

            // 3. CanvasDetector synthetic dark-UI + white canvas with strokes test
            using (Bitmap img = new Bitmap(160, 100))
            {
                using (Graphics g = Graphics.FromImage(img))
                {
                    g.Clear(Color.FromArgb(32, 34, 40)); // dark panels
                    using (SolidBrush tb = new SolidBrush(Color.FromArgb(44, 47, 56)))
                    {
                        g.FillRectangle(tb, 0, 0, 160, 12);   // top toolbar
                        g.FillRectangle(tb, 0, 12, 22, 88);   // left tool panel
                        g.FillRectangle(tb, 132, 12, 28, 88); // right layer panel
                    }
                    // white canvas at (28, 18, 98, 74)
                    g.FillRectangle(Brushes.White, 28, 18, 98, 74);
                    // draw some thin brush strokes across canvas
                    using (Pen pen = new Pen(Color.Black, 1f))
                    {
                        g.DrawLine(pen, 35, 30, 110, 75);
                        g.DrawEllipse(pen, 50, 30, 40, 40);
                    }
                }
                Rectangle win = new Rectangle(0, 0, 1600, 1000);
                Rectangle det = CanvasDetector.AnalyseForTest(img, win);
                bool okCanvas = Math.Abs(det.X - 280) <= 30 && Math.Abs(det.Y - 180) <= 30 &&
                                Math.Abs(det.Width - 980) <= 40 && Math.Abs(det.Height - 740) <= 40;
                if (!okCanvas) { failures++; sb.AppendLine("FAIL: CanvasDetector expected ~(280,180,980,740) got " + det); }
                else sb.AppendLine("PASS: CanvasDetector found " + det);
            }

            // 4. Settings clamping test
            Settings st = new Settings();
            st.Smoothing = 5.0;
            st.Margin = -1.0;
            st.RelativeSensitivity = 99.0;
            st.FixedPressure = 0;
            st.Clamp();
            if (st.Smoothing != 1.0 || st.Margin != 0.0 || st.RelativeSensitivity != 3.0 || st.FixedPressure != 1)
            {
                failures++; sb.AppendLine("FAIL: Settings.Clamp failed");
            }
            else sb.AppendLine("PASS: Settings.Clamp valid");

            sb.AppendLine("TOTAL_FAILURES=" + failures);
            System.IO.File.WriteAllText("selftest-logic.txt", sb.ToString(), new System.Text.UTF8Encoding(false));
            if (failures > 0) Environment.ExitCode = 1;
        }

        private static void RunPickTest()
        {
            string report = "not shown";
            using (RegionSelector selector = new RegionSelector())
            {
                System.Windows.Forms.Timer auto = new System.Windows.Forms.Timer();
                auto.Interval = 900;
                auto.Tick += delegate
                {
                    auto.Stop();
                    IntPtr h = selector.Handle;
                    Native.PostMessageW(h, 0x0201, (IntPtr)1, (IntPtr)((200 << 16) | 300));
                    Native.PostMessageW(h, 0x0200, IntPtr.Zero, (IntPtr)((400 << 16) | 600));
                    Native.PostMessageW(h, 0x0200, IntPtr.Zero, (IntPtr)((600 << 16) | 900));
                    Native.PostMessageW(h, 0x0202, IntPtr.Zero, (IntPtr)((600 << 16) | 900));
                    Pump(150);
                    report = "rect=" + selector.CurrentRect + " | ";
                    Native.PostMessageW(h, 0x0100, (IntPtr)0x0D, IntPtr.Zero); // VK_RETURN
                    report = report + "after enter, confirmed=" + selector.Confirmed + " selected=" + selector.Selected;
                    System.Windows.Forms.Timer close = new System.Windows.Forms.Timer();
                    close.Interval = 700;
                    close.Tick += delegate { close.Stop(); selector.Close(); };
                    close.Start();
                };
                auto.Start();
                selector.ShowDialog();
                auto.Stop();
            }
            System.IO.File.WriteAllText("picktest.txt", report, new System.Text.UTF8Encoding(false));
        }

        private static void RunCanvasImageTest(string path)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            try
            {
                using (Bitmap src = new Bitmap(path))
                {
                    sb.AppendLine("image=" + src.Width + "x" + src.Height);
                    using (Bitmap small = new Bitmap(160, 100))
                    {
                        using (Graphics g = Graphics.FromImage(small))
                        {
                            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                            g.DrawImage(src, new Rectangle(0, 0, 160, 100));
                        }
                        Rectangle window = new Rectangle(0, 0, 2560, 1566);
                        System.Windows.Forms.Application.DoEvents();
                        Rectangle found = CanvasDetector.AnalyseForTest(small, window);
                        sb.AppendLine("detected=" + found);
                    }
                }
            }
            catch (Exception ex) { sb.AppendLine("error=" + ex.Message); }
            System.IO.File.WriteAllText("canvasimg.txt", sb.ToString(), new System.Text.UTF8Encoding(false));
        }

        private static void RunCanvasTest(string title)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            IntPtr hwnd = Native.FindWindowW(null, title);
            sb.AppendLine("hwnd=" + hwnd);
            if (hwnd == IntPtr.Zero)
            {
                System.IO.File.WriteAllText("canvastest.txt", sb.ToString());
                return;
            }
            Rectangle rect;
            bool ok = AppController.TryGetClientRect(hwnd, out rect);
            sb.AppendLine("client=" + rect + " ok=" + ok);
            CanvasResult how;
            System.Drawing.Rectangle found = CanvasDetector.Detect(rect, hwnd, out how);
            sb.AppendLine("result=" + how + " found=" + found);
            System.IO.File.WriteAllText("canvastest.txt", sb.ToString(), new System.Text.UTF8Encoding(false));
        }

        private static void Pump(int milliseconds)
        {
            DateTime end = DateTime.Now.AddMilliseconds(milliseconds);
            while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
        }

        private static void RunDiag()
        {
            System.Text.StringBuilder log = new System.Text.StringBuilder();
            using (MainForm form = new MainForm(false))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new System.Drawing.Point(60, 60);
                form.ShowInTaskbar = false;
                form.Show();
                Pump(400);

                int origMode = form.Controller.Settings.Mode;
                int origMap = form.Controller.Settings.MappingMode;
                bool origMin = form.Controller.Settings.MinimizeToTray;
                form.Controller.Settings.MinimizeToTray = false;

                IntPtr hwnd = form.Handle;
                log.AppendLine("shown, client=" + form.ClientSize);
                log.AppendLine("device=" + form.Controller.DeviceName);
                if (form.Controller.Device != null)
                {
                    log.AppendLine("range=" + form.Controller.Device.SpanX + "x" + form.Controller.Device.SpanY +
                                   " caps=" + form.Controller.Device.CapabilitySummary());
                }
                log.AppendLine("hotkeyConflict=" + form.Controller.HasHotkeyConflict);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5101, IntPtr.Zero); // toggle on
                Pump(600);
                log.AppendLine("after toggle-on: mode=" + form.Controller.Settings.Mode +
                               " enabled=" + form.Controller.Enabled +
                               " penUnavailable=" + form.Controller.PenUnavailable +
                               " error=" + form.Controller.LastError);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5102, IntPtr.Zero); // pause
                Pump(300);
                log.AppendLine("after pause: suspended=" + form.Controller.Suspended);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5102, IntPtr.Zero); // resume
                Pump(300);
                log.AppendLine("after resume: suspended=" + form.Controller.Suspended);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5101, IntPtr.Zero); // toggle off
                Pump(300);
                log.AppendLine("after toggle-off: enabled=" + form.Controller.Enabled);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5103, IntPtr.Zero); // mapping
                Pump(250);
                log.AppendLine("after mapping hotkey: mappingMode=" + form.Controller.Settings.MappingMode);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5104, IntPtr.Zero); // input mode
                Pump(250);
                log.AppendLine("after mode hotkey: inputMode=" + form.Controller.Settings.Mode);

                // Restore original user settings
                form.Controller.Settings.Mode = origMode;
                form.Controller.Settings.MappingMode = origMap;
                form.Controller.Settings.MinimizeToTray = origMin;
                form.Controller.Settings.Save();

                log.AppendLine("guardInstalled=" + form.Controller.Guard.Installed +
                               " guardSuppress=" + form.Controller.Guard.Suppress);
                System.IO.File.WriteAllText("diag.txt", log.ToString(), new System.Text.UTF8Encoding(false));
                form.Controller.Settings.MinimizeToTray = false;
                form.Close();
            }
        }

        private static void RenderDialogShot(string spec)
        {
            int colon = spec.IndexOf(':');
            string which = spec.Substring(0, colon);
            string path = spec.Substring(colon + 1);

            using (MainForm owner = new MainForm(false))
            {
                owner.StartPosition = FormStartPosition.Manual;
                owner.Location = new System.Drawing.Point(60, 60);
                owner.ShowInTaskbar = false;
                owner.Show();
                Pump(300);

                Form dialog;
                if (which == "settings") dialog = new SettingsDialog(owner.Controller);
                else dialog = new SelfTestDialog(owner.Controller);

                dialog.StartPosition = FormStartPosition.Manual;
                dialog.Location = new System.Drawing.Point(700, 60);
                dialog.Show();
                Pump(400);
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(dialog.ClientSize.Width, dialog.ClientSize.Height))
                {
                    dialog.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height));
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                dialog.Close();
                owner.Controller.Settings.MinimizeToTray = false;
                owner.Close();
            }
        }

        private static void RenderShot(string path)
        {
            using (MainForm form = new MainForm(false))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new System.Drawing.Point(80, 80);
                form.ShowInTaskbar = false;
                form.Show();
                Pump(350);
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(form.ClientSize.Width, form.ClientSize.Height))
                {
                    form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height));
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                form.Controller.Settings.MinimizeToTray = false;
                form.Close();
            }
        }

        private static void EnableDpi()
        {
            try
            {
                if (!Native.SetProcessDpiAwarenessContext(Native.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                    Native.SetProcessDPIAware();
            }
            catch
            {
                try { Native.SetProcessDPIAware(); } catch { }
            }
        }
    }
}
