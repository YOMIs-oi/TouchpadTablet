using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace TouchpadTablet
{
    internal static class AppPaths
    {
        private static readonly object _logLock = new object();
        private static string _dir;
        private const long MaxLogBytes = 512 * 1024;

        public static string Dir
        {
            get
            {
                if (_dir != null) return _dir;
                _dir = ResolveDir();
                return _dir;
            }
        }

        private static string ResolveDir()
        {
            try
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TouchpadTablet");
                Directory.CreateDirectory(d);
                string probe = Path.Combine(d, ".write-test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return d;
            }
            catch { }

            try
            {
                string exe = System.Windows.Forms.Application.ExecutablePath;
                string d = Path.Combine(Path.GetDirectoryName(exe), "data");
                Directory.CreateDirectory(d);
                return d;
            }
            catch { return Path.GetTempPath(); }
        }

        public static string SettingsFile { get { return Path.Combine(Dir, "settings.ini"); } }
        public static string LogFile { get { return Path.Combine(Dir, "app.log"); } }

        public static void Log(string message)
        {
            lock (_logLock)
            {
                try
                {
                    string path = LogFile;
                    FileInfo fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > MaxLogBytes)
                    {
                        string backup = path + ".old";
                        if (File.Exists(backup)) File.Delete(backup);
                        File.Move(path, backup);
                    }
                    File.AppendAllText(path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine,
                        new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }

    internal class Settings
    {
        public int Mode;                      // 0 = pen (Windows Ink), 1 = mouse
        public double Smoothing = 0.55;       // 0 = raw, 1 = very smooth
        public double Margin = 0.03;          // dead border around the touchpad, fraction (0..0.15)
        public double RelativeSensitivity = 1.0; // relative cursor multiplier (0.3..3.0)
        public bool KeepAspect = true;
        public bool BlockNativeMouse = true;
        public bool PalmRejection = true;     // ignore low-confidence (palm) touches
        public bool HoverMode;                // false = touch to draw, true = hover + press clickpad to draw
        public int PressureMode;              // 0 = fixed, 1 = follow speed, 2 = hardware pressure/area
        public int FixedPressure = 620;       // 1..1024
        public int MonitorIndex;
        public int MappingMode = 1;           // 0 = absolute (1:1 tablet), 1 = relative (lift and re-place freely)

        // drawing target: 0 = whole monitor, 1 = follow a window's client area, 2 = custom rect
        public int TargetMode;
        public int TargetX, TargetY, TargetW, TargetH;
        public long TargetWindow;
        public bool StartWithWindows;
        public bool MinimizeToTray = true;
        public bool StartEnabled;
        public int HotkeyModifiers = 0x0003;        // Ctrl + Alt
        public int HotkeyKey = 0x44;                // 'D' - toggle drawing
        public int PauseHotkeyModifiers = 0x0003;   // Ctrl + Alt
        public int PauseHotkeyKey = 0x4D;           // 'M' - temporary mouse
        public int MappingHotkeyModifiers = 0x0003; // Ctrl + Alt
        public int MappingHotkeyKey = 0x4C;         // 'L' - absolute / relative
        public int ModeHotkeyModifiers = 0x0003;    // Ctrl + Alt
        public int ModeHotkeyKey = 0x50;            // 'P' - pen / mouse

        public void Clamp()
        {
            Mode = Math.Max(0, Math.Min(1, Mode));
            Smoothing = Math.Max(0.0, Math.Min(1.0, Smoothing));
            Margin = Math.Max(0.0, Math.Min(0.15, Margin));
            RelativeSensitivity = Math.Max(0.3, Math.Min(3.0, RelativeSensitivity));
            PressureMode = Math.Max(0, Math.Min(2, PressureMode));
            FixedPressure = Math.Max(1, Math.Min(1024, FixedPressure));
            MonitorIndex = Math.Max(0, MonitorIndex);
            MappingMode = Math.Max(0, Math.Min(1, MappingMode));
            TargetMode = Math.Max(0, Math.Min(2, TargetMode));
        }

        public void Load()
        {
            if (!File.Exists(AppPaths.SettingsFile)) return;
            try
            {
                foreach (string raw in File.ReadAllLines(AppPaths.SettingsFile))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    switch (key)
                    {
                        case "Mode": Mode = Int(val); break;
                        case "Smoothing": Smoothing = Dbl(val); break;
                        case "Margin": Margin = Dbl(val); break;
                        case "RelativeSensitivity": RelativeSensitivity = Dbl(val); break;
                        case "KeepAspect": KeepAspect = Bool(val); break;
                        case "BlockNativeMouse": BlockNativeMouse = Bool(val); break;
                        case "PalmRejection": PalmRejection = Bool(val); break;
                        case "HoverMode": HoverMode = Bool(val); break;
                        case "PressureMode": PressureMode = Int(val); break;
                        case "FixedPressure": FixedPressure = Int(val); break;
                        case "MonitorIndex": MonitorIndex = Int(val); break;
                        case "MappingMode": MappingMode = Int(val); break;
                        case "TargetMode": TargetMode = Int(val); break;
                        case "TargetX": TargetX = Int(val); break;
                        case "TargetY": TargetY = Int(val); break;
                        case "TargetW": TargetW = Int(val); break;
                        case "TargetH": TargetH = Int(val); break;
                        case "TargetWindow": TargetWindow = Long(val); break;
                        case "StartWithWindows": StartWithWindows = Bool(val); break;
                        case "MinimizeToTray": MinimizeToTray = Bool(val); break;
                        case "StartEnabled": StartEnabled = Bool(val); break;
                        case "HotkeyModifiers": HotkeyModifiers = Int(val); break;
                        case "HotkeyKey": HotkeyKey = Int(val); break;
                        case "PauseHotkeyModifiers": PauseHotkeyModifiers = Int(val); break;
                        case "PauseHotkeyKey": PauseHotkeyKey = Int(val); break;
                        case "MappingHotkeyModifiers": MappingHotkeyModifiers = Int(val); break;
                        case "MappingHotkeyKey": MappingHotkeyKey = Int(val); break;
                        case "ModeHotkeyModifiers": ModeHotkeyModifiers = Int(val); break;
                        case "ModeHotkeyKey": ModeHotkeyKey = Int(val); break;
                    }
                }
                Clamp();
            }
            catch (Exception ex) { AppPaths.Log("settings load failed: " + ex.Message); }
        }

        public void Save()
        {
            Clamp();
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# TouchpadTablet settings");
                sb.AppendLine("Mode=" + Mode);
                sb.AppendLine("Smoothing=" + Smoothing.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("Margin=" + Margin.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("RelativeSensitivity=" + RelativeSensitivity.ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("KeepAspect=" + KeepAspect);
                sb.AppendLine("BlockNativeMouse=" + BlockNativeMouse);
                sb.AppendLine("PalmRejection=" + PalmRejection);
                sb.AppendLine("HoverMode=" + HoverMode);
                sb.AppendLine("PressureMode=" + PressureMode);
                sb.AppendLine("FixedPressure=" + FixedPressure);
                sb.AppendLine("MonitorIndex=" + MonitorIndex);
                sb.AppendLine("MappingMode=" + MappingMode);
                sb.AppendLine("TargetMode=" + TargetMode);
                sb.AppendLine("TargetX=" + TargetX);
                sb.AppendLine("TargetY=" + TargetY);
                sb.AppendLine("TargetW=" + TargetW);
                sb.AppendLine("TargetH=" + TargetH);
                sb.AppendLine("TargetWindow=" + TargetWindow);
                sb.AppendLine("StartWithWindows=" + StartWithWindows);
                sb.AppendLine("MinimizeToTray=" + MinimizeToTray);
                sb.AppendLine("StartEnabled=" + StartEnabled);
                sb.AppendLine("HotkeyModifiers=" + HotkeyModifiers);
                sb.AppendLine("HotkeyKey=" + HotkeyKey);
                sb.AppendLine("PauseHotkeyModifiers=" + PauseHotkeyModifiers);
                sb.AppendLine("PauseHotkeyKey=" + PauseHotkeyKey);
                sb.AppendLine("MappingHotkeyModifiers=" + MappingHotkeyModifiers);
                sb.AppendLine("MappingHotkeyKey=" + MappingHotkeyKey);
                sb.AppendLine("ModeHotkeyModifiers=" + ModeHotkeyModifiers);
                sb.AppendLine("ModeHotkeyKey=" + ModeHotkeyKey);
                File.WriteAllText(AppPaths.SettingsFile, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex) { AppPaths.Log("settings save failed: " + ex.Message); }
        }

        public static void ApplyStartup(bool enabled)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (enabled) key.SetValue("TouchpadTablet", "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --tray");
                    else key.DeleteValue("TouchpadTablet", false);
                }
            }
            catch (Exception ex) { AppPaths.Log("startup registry failed: " + ex.Message); }
        }

        private static int Int(string s) { int v; return int.TryParse(s, out v) ? v : 0; }
        private static long Long(string s) { long v; return long.TryParse(s, out v) ? v : 0; }
        private static double Dbl(string s) { double v; return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0; }
        private static bool Bool(string s) { bool v; return bool.TryParse(s, out v) ? v : s == "1"; }
    }

    /// <summary>One Euro filter: low latency while moving fast, strong smoothing while slow.</summary>
    internal class OneEuroFilter
    {
        private double _minCutoff;
        private double _beta;
        private double _dCutoff;
        private bool _started;
        private double _x, _dx;

        public double MinCutoff { get { return _minCutoff; } }
        public double Beta { get { return _beta; } }

        public OneEuroFilter(double minCutoff, double beta, double dCutoff)
        {
            _minCutoff = Math.Max(0.05, minCutoff);
            _beta = Math.Max(0.0, beta);
            _dCutoff = Math.Max(0.1, dCutoff);
        }

        public void Configure(double minCutoff, double beta, double dCutoff)
        {
            _minCutoff = Math.Max(0.05, minCutoff);
            _beta = Math.Max(0.0, beta);
            _dCutoff = Math.Max(0.1, dCutoff);
            Reset();
        }

        public void Reset() { _started = false; }

        public double Filter(double value, double dt)
        {
            if (dt <= 0) dt = 0.004;
            if (!_started) { _started = true; _x = value; _dx = 0; return value; }

            double dx = (value - _x) / dt;
            double aD = Alpha(_dCutoff, dt);
            _dx = aD * dx + (1 - aD) * _dx;

            double cutoff = _minCutoff + _beta * Math.Abs(_dx);
            double a = Alpha(cutoff, dt);
            _x = a * value + (1 - a) * _x;
            return _x;
        }

        private static double Alpha(double cutoff, double dt)
        {
            double tau = 1.0 / (2 * Math.PI * cutoff);
            return 1.0 / (1.0 + tau / dt);
        }
    }

    internal class MonitorInfo
    {
        public string Name;
        public Rectangle Bounds;
        public bool Primary;

        public override string ToString()
        {
            return Name + "  " + Bounds.Width + "×" + Bounds.Height + (Primary ? "  (主)" : "");
        }

        public static List<MonitorInfo> Enumerate()
        {
            List<MonitorInfo> list = new List<MonitorInfo>();
            try
            {
                Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr monitor, IntPtr hdc, ref Native.RECT rect, IntPtr data)
                {
                    Native.MONITORINFO mi = new Native.MONITORINFO();
                    mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFO));
                    if (!Native.GetMonitorInfoW(monitor, ref mi)) return true;
                    MonitorInfo info = new MonitorInfo();
                    info.Bounds = new Rectangle(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right - mi.rcMonitor.Left, mi.rcMonitor.Bottom - mi.rcMonitor.Top);
                    info.Primary = (mi.dwFlags & 1) != 0;
                    info.Name = "显示器 " + (list.Count + 1);
                    list.Add(info);
                    return true;
                }, IntPtr.Zero);
            }
            catch (Exception ex) { AppPaths.Log("monitor enum failed: " + ex.Message); }
            if (list.Count == 0)
            {
                MonitorInfo info = new MonitorInfo();
                info.Bounds = new Rectangle(0, 0, Native.GetSystemMetrics(0), Native.GetSystemMetrics(1));
                info.Primary = true;
                info.Name = "显示器 1";
                list.Add(info);
            }
            return list;
        }
    }

    /// <summary>Maps touchpad logical coordinates onto a screen rectangle.</summary>
    internal class CoordinateMapper
    {
        public Rectangle Target;
        public bool KeepAspect = true;
        public double Margin = 0.03;
        public int SrcMaxX = 1;
        public int SrcMaxY = 1;
        public double PhysicalAspect; // > 0 if physical W/H is known from HID descriptor

        private double _scaleX = 1, _scaleY = 1, _offsetX, _offsetY;

        public double ScaleX { get { return _scaleX; } }
        public double ScaleY { get { return _scaleY; } }

        public void Recalculate()
        {
            double mx = SrcMaxX * Margin;
            double my = SrcMaxY * Margin;
            double srcW = Math.Max(1.0, SrcMaxX - 2 * mx);
            double srcH = Math.Max(1.0, SrcMaxY - 2 * my);

            double mappedW = Math.Max(1.0, Target.Width);
            double mappedH = Math.Max(1.0, Target.Height);

            if (KeepAspect)
            {
                double padAspect = PhysicalAspect > 0.1 ? PhysicalAspect : (srcW / srcH);
                double targetAspect = mappedW / mappedH;
                if (targetAspect > padAspect)
                {
                    mappedW = mappedH * padAspect;
                }
                else
                {
                    mappedH = mappedW / padAspect;
                }
            }

            _scaleX = mappedW / srcW;
            _scaleY = mappedH / srcH;
            _offsetX = Target.Left + (Target.Width - mappedW) / 2.0 - mx * _scaleX;
            _offsetY = Target.Top + (Target.Height - mappedH) / 2.0 - my * _scaleY;
        }

        public void Map(int x, int y, out double screenX, out double screenY)
        {
            double sx = _offsetX + x * _scaleX;
            double sy = _offsetY + y * _scaleY;
            if (sx < Target.Left) sx = Target.Left;
            if (sy < Target.Top) sy = Target.Top;
            if (sx > Target.Right - 1) sx = Target.Right - 1;
            if (sy > Target.Bottom - 1) sy = Target.Bottom - 1;
            screenX = sx;
            screenY = sy;
        }
    }
}
