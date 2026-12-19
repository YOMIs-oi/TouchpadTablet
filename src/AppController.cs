using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal class AppController : IDisposable
    {
        public Settings Settings = new Settings();
        public TouchpadDevice Device;
        public TouchpadListener Listener;
        public readonly MouseGuard Guard = new MouseGuard();
        public string DeviceName = "未找到精确式触控板";
        public string LastError = "";
        public bool PenUnavailable;

        private readonly CoordinateMapper _mapper = new CoordinateMapper();
        private readonly OneEuroFilter _filterX = new OneEuroFilter(1.2, 0.012, 1.0);
        private readonly OneEuroFilter _filterY = new OneEuroFilter(1.2, 0.012, 1.0);
        private PointerOutput _output;
        private bool _enabled;
        private bool _pointerDown;
        private bool _suppressUntilLift;
        private DateTime _suppressDeadline = DateTime.MinValue;
        private long _lastFrameTicks;
        private double _pressure = 600;
        private double _speed;
        private int _framesThisSecond;
        private DateTime _rateStamp = DateTime.Now;
        private DateTime _lastFrameAt = DateTime.MinValue;
        private bool _relativeAnchored;
        private int _relLastX, _relLastY;
        private double _relCursorX, _relCursorY;
        private int _strokeContactId = -1;
        private DateTime _watchdogStamp = DateTime.MinValue;
        private DateTime _targetCheckStamp = DateTime.MinValue;
        private int _strokeLogCount;
        private int _lastDownCount;
        private bool _rescanned;
        private DateTime _enabledAt = DateTime.MinValue;
        private bool _started;
        private int _framesSinceEnable;
        private int _noContactFrames;
        private DateTime _hbStamp = DateTime.MinValue;
        private bool _disposed;

        public int ReportsPerSecond;
        public bool HasContact;
        public int ContactCount;
        public int LastContactId = -1;
        public int LastScreenX, LastScreenY;

        /// <summary>True once at least one touchpad report arrived since drawing was turned on.</summary>
        public bool ReceivedAnyFrame { get { return _framesSinceEnable > 0; } }
        public double SecondsSinceEnable { get { return (DateTime.Now - _enabledAt).TotalSeconds; } }

        public event Action StateChanged;
        public event Action<string> Message;

        public bool Enabled { get { return _enabled; } }

        /// <summary>Drawing is paused: the touchpad behaves like a normal mouse again.</summary>
        public bool Suspended;

        public AppController()
        {
            Settings.Load();
            Guard.Install();
            Rescan();
        }

        /// <summary>Starts listening. Called after the message loop is running - creating
        /// the listener window before that silently gets no raw input on some systems.</summary>
        public void Start()
        {
            if (_started) return;
            _started = true;
            EnsureListener();
        }

        private void EnsureListener()
        {
            if (!_started || Device == null) return;
            try
            {
                if (Listener != null) { Listener.Dispose(); Listener = null; }
                Listener = new TouchpadListener(Device);
                Listener.FrameReceived += OnFrame;
                AppPaths.Log("listener started hwnd=" + Listener.HostHandle.ToInt64().ToString("X") +
                             " registered=" + Listener.Registered);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                AppPaths.Log("listener failed: " + ex);
            }
        }

        public void Rescan()
        {
            if (Listener != null) { Listener.Dispose(); Listener = null; }
            if (Device != null) { Device.Release(); Device = null; }

            Device = TouchpadFinder.Find();
            if (Device == null)
            {
                DeviceName = "未找到精确式触控板";
                AppPaths.Log("no precision touchpad found");
                RaiseState();
                return;
            }

            DeviceName = Device.Name;
            _mapper.SrcMaxX = Device.MaxX;
            _mapper.SrcMaxY = Device.MaxY;
            ApplyTarget();
            EnsureListener();
            RaiseState();
        }

        public void ApplyTarget()
        {
            _mapper.Target = ComputeTarget();
            _mapper.KeepAspect = Settings.KeepAspect;
            _mapper.Margin = Settings.Margin;
            _mapper.Recalculate();
            _filterX.Reset();
            _filterY.Reset();
            ResetRelativeToCursor();
        }

        public Rectangle CurrentTarget { get { return _mapper.Target; } }

        public static Rectangle VirtualScreen()
        {
            return new Rectangle(
                Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN),
                Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN),
                Math.Max(1, Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN)),
                Math.Max(1, Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN)));
        }

        private Rectangle MonitorBounds()
        {
            System.Collections.Generic.List<MonitorInfo> monitors = MonitorInfo.Enumerate();
            int index = Settings.MonitorIndex;
            if (index < 0 || index >= monitors.Count) index = 0;
            return monitors[index].Bounds;
        }

        /// <summary>
        /// The rectangle the touchpad is mapped onto: the whole monitor, the live
        /// client area of a chosen window, or a hand-picked rectangle.
        /// </summary>
        public Rectangle ComputeTarget()
        {
            Rectangle monitor = MonitorBounds();
            if (Settings.TargetMode == 0) return monitor;

            Rectangle rect = new Rectangle(Settings.TargetX, Settings.TargetY, Settings.TargetW, Settings.TargetH);

            if (Settings.TargetMode == 1)
            {
                IntPtr hwnd = new IntPtr(Settings.TargetWindow);
                Rectangle live;
                if (hwnd != IntPtr.Zero && Native.IsWindow(hwnd) && TryGetClientRect(hwnd, out live))
                {
                    rect = live;
                    Settings.TargetX = live.X;
                    Settings.TargetY = live.Y;
                    Settings.TargetW = live.Width;
                    Settings.TargetH = live.Height;
                }
            }

            if (rect.Width < 80 || rect.Height < 80) return monitor;

            Rectangle screen = VirtualScreen();
            Rectangle clamped = Rectangle.Intersect(rect, screen);
            if (clamped.Width < 80 || clamped.Height < 80) return monitor;
            return clamped;
        }

        public static bool TryGetClientRect(IntPtr hwnd, out Rectangle rect)
        {
            rect = Rectangle.Empty;
            if (hwnd == IntPtr.Zero || !Native.IsWindow(hwnd)) return false;

            Native.RECT rc;
            if (!Native.GetClientRect(hwnd, out rc)) return false;

            Native.POINT origin = new Native.POINT();
            origin.X = 0;
            origin.Y = 0;
            if (!Native.ClientToScreen(hwnd, ref origin)) return false;

            int w = rc.Right - rc.Left;
            int h = rc.Bottom - rc.Top;
            if (w <= 0 || h <= 0) return false;
            rect = new Rectangle(origin.X, origin.Y, w, h);
            return true;
        }

        /// <summary>Takes the client area of whatever window is in the foreground.</summary>
        public bool CaptureForegroundWindow(out string error)
        {
            error = "";
            IntPtr hwnd = Native.GetForegroundWindow();
            if (hwnd == IntPtr.Zero) { error = "没有检测到前台窗口"; return false; }

            uint pid;
            Native.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == (uint)Process.GetCurrentProcess().Id)
            {
                error = "现在的前台窗口是本程序，请先切到绘画软件";
                return false;
            }

            Rectangle rect;
            if (!TryGetClientRect(hwnd, out rect)) { error = "读不到窗口大小"; return false; }

            Settings.TargetMode = 1;
            Settings.TargetWindow = hwnd.ToInt64();
            Settings.TargetX = rect.X;
            Settings.TargetY = rect.Y;
            Settings.TargetW = rect.Width;
            Settings.TargetH = rect.Height;
            Settings.Save();
            ApplyTarget();
            AppPaths.Log("target window captured: " + rect);
            return true;
        }

        public void SetCustomTarget(Rectangle rect)
        {
            if (rect.Width < 80 || rect.Height < 80) return;
            Settings.TargetMode = 2;
            Settings.TargetWindow = 0;
            Settings.TargetX = rect.X;
            Settings.TargetY = rect.Y;
            Settings.TargetW = rect.Width;
            Settings.TargetH = rect.Height;
            Settings.Save();
            ApplyTarget();
            AppPaths.Log("custom target: " + rect);
        }

        public void ApplySmoothing()
        {
            // smoothing 0 -> cutoff 8 Hz (crisp), 1 -> 0.5 Hz (very smooth)
            double cutoff = 8.0 - Settings.Smoothing * 7.5;
            _filterX.Reset();
            _filterY.Reset();
            _smoothingCutoff = cutoff;
        }

        private double _smoothingCutoff = 2.0;

        public void SetEnabled(bool value)
        {
            if (value == _enabled) return;
            if (value)
            {
                if (Device == null) Rescan();
                if (Device == null)
                {
                    LastError = "没有检测到精确式触控板";
                    Notify("未找到触控板，无法开启");
                    return;
                }
                ApplyTarget();
                ApplySmoothing();

                    if (_output == null) _output = CreateOutput();
                if (_output != null && !_output.EnsureReady())
                {
                    if (Settings.Mode == 0)
                    {
                        PenUnavailable = true;
                        LastError = "笔注入不可用：" + _output.Error;
                        Notify("笔模式不可用，已自动切换到鼠标模式");
                        Settings.Mode = 1;
                        _output.Dispose();
                        _output = new MouseOutput();
                        _output.EnsureReady();
                    }
                    else
                    {
                        LastError = _output.Error;
                    }
                }
                    Guard.Suppress = false;
                _pointerDown = false;
                ResetRelativeToCursor();
            }
            else
            {
                ReleasePointer();
                Guard.Suppress = false;
            }
            _enabled = value;
            Suspended = false;
            _rescanned = false;
            _enabledAt = DateTime.Now;
            _framesSinceEnable = 0;
            AppPaths.Log("enabled=" + value + " mode=" + Settings.Mode + " penUnavailable=" + PenUnavailable +
                         " target=" + _mapper.Target.Width + "x" + _mapper.Target.Height);
            RaiseState();
        }

        /// <summary>
        /// Temporarily hand the touchpad back to the mouse without turning drawing off.
        /// Any stroke in progress is released first, so no stray line is drawn.
        /// </summary>
        public void ToggleSuspended()
        {
            if (!_enabled) return;
            Suspended = !Suspended;
            if (Suspended)
            {
                ReleasePointer();
                Guard.Suppress = false;
            }
            RaiseState();
        }

        private PointerOutput CreateOutput()
        {
            if (Settings.Mode == 0) return new PenOutput();
            return new MouseOutput();
        }

        public void SwitchMode(int mode)
        {
            if (Settings.Mode == mode) return;
            bool was = _enabled;
            if (was) SetEnabled(false);
            Settings.Mode = mode;
            if (_output != null) { _output.Dispose(); _output = null; }
            Settings.Save();
            if (was) SetEnabled(true);
            RaiseState();
        }

        private void OnFrame(TouchFrame frame)
        {
            _framesThisSecond++;
            _framesSinceEnable++;
            DateTime now = DateTime.Now;
            double gapMs = _lastFrameAt == DateTime.MinValue ? 0 : (now - _lastFrameAt).TotalMilliseconds;
            _lastFrameAt = now;

            long ticks = frame.Timestamp;
            double dt = _lastFrameTicks == 0 ? 0.004 : (ticks - _lastFrameTicks) / 10000000.0;
            _lastFrameTicks = ticks;
            if (dt <= 0 || dt > 0.2) dt = 0.004;

            if (!_enabled || Suspended)
            {
                ReleasePointer();
                if (Suspended) Guard.Suppress = false;
                return;
            }

            ContactCount = frame.Count;
            int downCount = 0;
            TouchContact contact = new TouchContact();
            bool found = false;

            for (int i = 0; i < frame.Contacts.Length; i++)
            {
                if (frame.Contacts[i].State == ContactState.None) break;
                if (frame.Contacts[i].State == ContactState.Down) downCount++;
            }
            ContactCount = Math.Max(ContactCount, downCount);
            HasContact = downCount > 0;
            _lastDownCount = downCount;

            // two fingers: get out of the way and let the touchpad scroll normally
            if (downCount >= 2)
            {
                ReleasePointer();
                Guard.Suppress = false;
                return;
            }

            for (int i = 0; i < frame.Contacts.Length; i++)
            {
                if (frame.Contacts[i].State == ContactState.None) continue;
                contact = frame.Contacts[i];
                found = true;
                break;
            }

            if (!found || downCount == 0)
            {
                _noContactFrames++;
                ReleasePointer();
                if (DateTime.Now > _suppressDeadline)
                {
                    Guard.Suppress = false;
                    _suppressUntilLift = false;
                }
                return;
            }

            // The panel stops sending reports while a finger is held still, so a
            // genuine lift can be missed.  A different contact id, a long silence,
            // or a teleport across the screen all mean "new stroke" - otherwise the
            // pen would draw a long line from the old position to the new one.
            bool newStroke = contact.Id != _strokeContactId || gapMs > 700;
            if (!newStroke && gapMs > 12 && _pointerDown && Settings.MappingMode == 0)
            {
                double mx, my;
                _mapper.Map(contact.X, contact.Y, out mx, out my);
                double ddx = mx - LastScreenX;
                double ddy = my - LastScreenY;
                double dist = Math.Sqrt(ddx * ddx + ddy * ddy);
                double limit = Math.Max(140.0, _mapper.Target.Width * 0.12);
                if (dist > limit) newStroke = true;
            }
            if (_pointerDown && newStroke)
            {
                ReleasePointer();
            }
            if (!_pointerDown)
            {
                _strokeContactId = contact.Id;
                if (_strokeLogCount < 12)
                {
                    _strokeLogCount++;
                    AppPaths.Log("stroke start id=" + contact.Id + " gap=" + (int)gapMs + "ms");
                }
            }
            LastContactId = contact.Id;

            double sx, sy;
            if (Settings.MappingMode == 0)
            {
                // absolute: the touchpad surface is the screen
                _mapper.Map(contact.X, contact.Y, out sx, out sy);
                _relativeAnchored = false;
            }
            else
            {
                // relative: lifting the finger does not move the cursor, so the
                // stroke can be continued after re-placing the finger anywhere
                if (!_relativeAnchored)
                {
                    _relLastX = contact.X;
                    _relLastY = contact.Y;
                    _relativeAnchored = true;
                }
                _relCursorX += (contact.X - _relLastX) * _mapper.ScaleX;
                _relCursorY += (contact.Y - _relLastY) * _mapper.ScaleY;
                _relLastX = contact.X;
                _relLastY = contact.Y;

                Rectangle target = _mapper.Target;
                if (_relCursorX < target.Left) _relCursorX = target.Left;
                if (_relCursorY < target.Top) _relCursorY = target.Top;
                if (_relCursorX > target.Right - 1) _relCursorX = target.Right - 1;
                if (_relCursorY > target.Bottom - 1) _relCursorY = target.Bottom - 1;

                sx = _relCursorX;
                sy = _relCursorY;
            }

            // A fresh stroke must start exactly under the finger.  Without this the
            // low pass filter still holds the previous position and the pen would
            // sweep from there to the new contact, drawing a long stray line.
            if (!_pointerDown)
            {
                _filterX.Reset();
                _filterY.Reset();
            }

            double fx = _filterX.Filter(sx, dt);
            double fy = _filterY.Filter(sy, dt);

            int x = (int)Math.Round(fx);
            int y = (int)Math.Round(fy);

            double vx = (fx - LastScreenX) / dt;
            double vy = (fy - LastScreenY) / dt;
            if (_pointerDown)
            {
                double instant = Math.Sqrt(vx * vx + vy * vy);
                _speed = _speed * 0.7 + instant * 0.3;
            }
            else
            {
                _speed = 0;
            }

            LastScreenX = x;
            LastScreenY = y;
            int pressure = ComputePressure(_speed);

            if (Settings.BlockNativeMouse)
            {
                Guard.Suppress = true;
                _suppressDeadline = now.AddMilliseconds(120);
                _suppressUntilLift = true;
            }

            if (_output == null) _output = CreateOutput();
            if (!_output.EnsureReady()) return;

            if (!_pointerDown)
            {
                _output.Down(x, y, pressure);
                _pointerDown = _output.IsDown;
            }
            else
            {
                _output.Move(x, y, pressure);
            }
            _pressure = pressure;
        }

        private int ComputePressure(double speed)
        {
            double p;
            if (Settings.PressureMode == 0)
                p = Settings.FixedPressure;
            else
                p = 1024.0 * (0.28 + 0.72 * Math.Exp(-speed / 1100.0));

            _pressure = _pressure * 0.65 + p * 0.35;
            int value = (int)Math.Round(_pressure);
            if (value < 1) value = 1;
            if (value > 1024) value = 1024;
            return value;
        }

        public void ReleasePointer()
        {
            if (_output != null && _pointerDown)
            {
                _output.Up();
            }
            _pointerDown = false;
            _relativeAnchored = false;
            _strokeContactId = -1;
        }

        /// <summary>Anchors the relative cursor to wherever the system cursor currently is.</summary>
        public void ResetRelativeToCursor()
        {
            Native.POINT p;
            if (Native.GetCursorPos(out p)) { _relCursorX = p.X; _relCursorY = p.Y; }
            Rectangle target = _mapper.Target;
            if (_relCursorX < target.Left) _relCursorX = target.Left;
            if (_relCursorY < target.Top) _relCursorY = target.Top;
            if (_relCursorX > target.Right - 1) _relCursorX = target.Right - 1;
            if (_relCursorY > target.Bottom - 1) _relCursorY = target.Bottom - 1;
            _relativeAnchored = false;
        }

        /// <summary>Called from a UI timer: rate metering, guard linger and the safety watchdog.</summary>
        public void Maintain()
        {
            DateTime now = DateTime.Now;
            if ((now - _rateStamp).TotalMilliseconds >= 1000)
            {
                ReportsPerSecond = _framesThisSecond;
                _framesThisSecond = 0;
                _rateStamp = now;
            }

            // last-resort watchdog: the panel goes quiet while a finger rests on it,
            // so only a long silence (device gone / driver restarted) may drop the
            // stroke.  Dropping it on every short pause is what made the cursor jump.
            if (_enabled && _pointerDown && _lastFrameAt != DateTime.MinValue &&
                (now - _lastFrameAt).TotalMilliseconds > 5000)
            {
                if ((now - _watchdogStamp).TotalSeconds > 5)
                {
                    _watchdogStamp = now;
                    AppPaths.Log("watchdog: no reports for 5s, releasing pointer");
                }
                ReleasePointer();
                Guard.Suppress = false;
                _suppressUntilLift = false;
            }

            if (_suppressUntilLift && !_pointerDown && now > _suppressDeadline)
            {
                Guard.Suppress = false;
                _suppressUntilLift = false;
            }

            // nothing has ever arrived: re-register (the window handle may have been
            // recreated, which silently invalidates a raw input registration)
            DateTime frameRef = _lastFrameAt > _enabledAt ? _lastFrameAt : _enabledAt;
            if (_enabled && !_rescanned && (now - frameRef).TotalSeconds > 3)
            {
                _rescanned = true;
                AppPaths.Log("no frames for 3s -> re-register raw input, hwnd=" +
                             (Listener != null ? Listener.HostHandle.ToInt64().ToString("X") : "none"));
                if (Listener != null) Listener.ReRegister();
                _lastFrameAt = DateTime.Now;
            }

            if ((now - _hbStamp).TotalSeconds >= 2.0)
            {
                _hbStamp = now;
                if (_enabled)
                    AppPaths.Log("hb fps=" + ReportsPerSecond + " down=" + _lastDownCount + " ptr=" + _pointerDown +
                                 " susp=" + Suspended + " mode=" + Settings.Mode + " map=" + Settings.MappingMode +
                                 " target=" + _mapper.Target.Width + "x" + _mapper.Target.Height +
                                 " hwnd=" + (Listener != null ? Listener.HostHandle.ToInt64().ToString("X") : "none") +
                                 " noct=" + _noContactFrames);
                _noContactFrames = 0;
            }

            // "follow the window" target: pick up moves / resizes between strokes
            if (_enabled && Settings.TargetMode == 1 && !_pointerDown &&
                (now - _targetCheckStamp).TotalSeconds > 1.0)
            {
                _targetCheckStamp = now;
                Rectangle before = _mapper.Target;
                Rectangle after = ComputeTarget();
                if (after != before) ApplyTarget();
            }
        }

        public int Pressure { get { return (int)_pressure; } }

        private void RaiseState()
        {
            Action action = StateChanged;
            if (action != null) action();
        }

        private void Notify(string text)
        {
            Action<string> action = Message;
            if (action != null) action(text);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnregisterHotkeys();
            ReleasePointer();
            Guard.Suppress = false;
            Guard.Dispose();
            if (_output != null) { _output.Dispose(); _output = null; }
            if (Listener != null) { Listener.Dispose(); Listener = null; }
            if (Device != null) { Device.Release(); Device = null; }
        }

        public string HotkeyText()
        {
            return FormatHotkey(Settings.HotkeyModifiers, Settings.HotkeyKey);
        }

        public string PauseHotkeyText()
        {
            return FormatHotkey(Settings.PauseHotkeyModifiers, Settings.PauseHotkeyKey);
        }

        public string MappingHotkeyText()
        {
            return FormatHotkey(Settings.MappingHotkeyModifiers, Settings.MappingHotkeyKey);
        }

        public string ModeHotkeyText()
        {
            return FormatHotkey(Settings.ModeHotkeyModifiers, Settings.ModeHotkeyKey);
        }

        // ---------------------------------------------------------------- global hotkeys

        public const int HkToggle = 1;
        public const int HkPause = 2;
        public const int HkMapping = 3;
        public const int HkMode = 4;
        private const int HotkeyBase = 0x5100;

        public IntPtr HotkeyWindow = IntPtr.Zero;
        public readonly bool[] HotkeyOk = new bool[6];

        public void ReloadHotkeys()
        {
            UnregisterHotkeys();
            if (HotkeyWindow == IntPtr.Zero) return;
            HotkeyOk[HkToggle] = RegisterOne(HkToggle, Settings.HotkeyModifiers, Settings.HotkeyKey);
            HotkeyOk[HkPause] = RegisterOne(HkPause, Settings.PauseHotkeyModifiers, Settings.PauseHotkeyKey);
            HotkeyOk[HkMapping] = RegisterOne(HkMapping, Settings.MappingHotkeyModifiers, Settings.MappingHotkeyKey);
            HotkeyOk[HkMode] = RegisterOne(HkMode, Settings.ModeHotkeyModifiers, Settings.ModeHotkeyKey);
        }

        private bool RegisterOne(int id, int modifiers, int key)
        {
            bool ok = Native.RegisterHotKey(HotkeyWindow, HotkeyBase + id, (uint)modifiers, (uint)key);
            if (!ok) AppPaths.Log("RegisterHotKey(" + id + ") failed: " + Native.FormatError(System.Runtime.InteropServices.Marshal.GetLastWin32Error()));
            return ok;
        }

        public void UnregisterHotkeys()
        {
            for (int id = 1; id <= 4; id++)
            {
                if (HotkeyOk[id])
                {
                    Native.UnregisterHotKey(HotkeyWindow, HotkeyBase + id);
                    HotkeyOk[id] = false;
                }
            }
        }

        public void HandleHotkey(int id)
        {
            switch (id)
            {
                case HkToggle:
                    SetEnabled(!Enabled);
                    break;
                case HkPause:
                    ToggleSuspended();
                    break;
                case HkMapping:
                    Settings.MappingMode = 1 - Settings.MappingMode;
                    ReleasePointer();
                    ApplyTarget();
                    Settings.Save();
                    RaiseState();
                    break;
                case HkMode:
                    SwitchMode(1 - Settings.Mode);
                    RaiseState();
                    break;
            }
        }

        public static string FormatHotkey(int modifiers, int key)
        {
            string text = "";
            if ((modifiers & 0x0002) != 0) text += "Ctrl + ";
            if ((modifiers & 0x0001) != 0) text += "Alt + ";
            if ((modifiers & 0x0004) != 0) text += "Shift + ";
            if ((modifiers & 0x0008) != 0) text += "Win + ";
            Keys k = (Keys)key;
            if (k == Keys.Space) text += "空格";
            else text += k.ToString();
            return text;
        }
    }
}
