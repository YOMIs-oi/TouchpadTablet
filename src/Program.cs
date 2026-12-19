using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool hidden = false, diag = false;
            string shot = null, dshot = null;
            foreach (string a in args)
            {
                if (a == "--tray" || a == "/tray") hidden = true;
                else if (a == "--diag") diag = true;
                else if (a.StartsWith("--shot=")) shot = a.Substring(7);
                else if (a.StartsWith("--dshot=")) dshot = a.Substring(8);
            }

            EnableDpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // developer modes never touch the single instance guard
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
                    // already running: bring the existing window up instead of nagging
                    IntPtr existing = Native.FindWindowW(null, "触控板数位板");
                    if (existing != IntPtr.Zero)
                    {
                        Native.ShowWindow(existing, Native.IsIconic(existing) ? 9 : 5);
                        Native.SetForegroundWindow(existing);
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
                    // simulate a drag from (300,200) to (900,600), then Enter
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
                IntPtr hwnd = form.Handle;
                log.AppendLine("shown, client=" + form.ClientSize); System.IO.File.AppendAllText("diag-progress.txt", "shown\r\n");

                System.IO.File.AppendAllText("diag-progress.txt", "before-toggle\r\n");
                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5101, IntPtr.Zero); // toggle on
                Pump(1500);
                log.AppendLine("after toggle-on: mode=" + form.Controller.Settings.Mode +
                               " enabled=" + form.Controller.Enabled +
                               " penUnavailable=" + form.Controller.PenUnavailable +
                               " error=" + form.Controller.LastError);

                System.IO.File.AppendAllText("diag-progress.txt", "before-pause\r\n");
                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5102, IntPtr.Zero); // pause
                Pump(400);
                log.AppendLine("after pause: suspended=" + form.Controller.Suspended);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5102, IntPtr.Zero); // resume
                Pump(300);
                log.AppendLine("after resume: suspended=" + form.Controller.Suspended);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5101, IntPtr.Zero); // toggle off
                Pump(300);
                log.AppendLine("after toggle-off: enabled=" + form.Controller.Enabled);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5103, IntPtr.Zero); // mapping
                Pump(300);
                log.AppendLine("after mapping hotkey: mappingMode=" + form.Controller.Settings.MappingMode);

                Native.PostMessageW(hwnd, Native.WM_HOTKEY, (IntPtr)0x5104, IntPtr.Zero); // input mode
                Pump(300);
                log.AppendLine("after mode hotkey: inputMode=" + form.Controller.Settings.Mode);

                log.AppendLine("guardInstalled=" + form.Controller.Guard.Installed +
                               " guardSuppress=" + form.Controller.Guard.Suppress);
                System.IO.File.WriteAllText("diag.txt", log.ToString(), new System.Text.UTF8Encoding(false));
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
                Pump(500);
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(dialog.ClientSize.Width, dialog.ClientSize.Height))
                {
                    dialog.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height));
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
                dialog.Close();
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
                string trace = "before=" + form.ClientSize;
                form.Show();
                Application.DoEvents();
                trace += " afterShow=" + form.ClientSize;
                System.Threading.Thread.Sleep(300);
                Application.DoEvents();
                trace += " later=" + form.ClientSize + " dpi=" + form.DeviceDpi;
                System.IO.File.WriteAllText(path + ".txt", trace);
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(form.ClientSize.Width, form.ClientSize.Height))
                {
                    form.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height));
                    bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                }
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
