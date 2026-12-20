using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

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
        private readonly OneEuroFilter _filterX = new OneEuroFilter(2.0, 0.012, 1.0);
        private readonly OneEuroFilter _filterY = new OneEuroFilter(2.0, 0.012, 1.0);
        private PointerOutput _output;
        private bool _enabled;
        private bool _pointerDown;
        private bool _pointerHovering;
        private bool _wasMultiTouch;
        private bool _suppressUntilLift;
        private DateTime _suppressDeadline = DateTime.MinValue;
        private long _lastFrameTicks;
        private double _lastFx, _lastFy;
        private bool _hasLastFilter;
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
        private bool _rescanned;
        private DateTime _enabledAt = DateTime.MinValue;
        private bool _started;
        private int _framesSinceEnable;
        private bool _disposed;
        private bool _displayHooked;
        private bool _hotkeyCaptureActive;

        public int ReportsPerSecond;
        public bool HasContact;
        public int ContactCount;
        public int LastContactId = -1;
        public int LastScreenX, LastScreenY;
        public int LastRawX, LastRawY;
        public bool RawButtonDown;

        /// <summary>True once at least one touchpad report arrived since drawing was turned on.</summary>
        public bool ReceivedAnyFrame { get { return _framesSinceEnable > 0; } }
        public double SecondsSinceEnable { get { return (DateTime.Now - _enabledAt).TotalSeconds; } }
        public bool HardwarePressureAvailable { get { return Device != null && (Device.HasPressure || Device.HasContactSize); } }

        public event Action StateChanged;
        public event Action<string> Message;

        public bool Enabled { get { return _enabled; } }

        /// <summary>Drawing is paused: the touchpad behaves like a normal mouse again.</summary>
        public bool Suspended;

        public AppController()
        {
            Settings.Load();
            ApplySmoothing();
            Guard.Install();
            try
            {
                SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
                _displayHooked = true;
            }
            catch { }
            Rescan();
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            AppPaths.Log("display settings changed -> refreshing target bounds");
            ApplyTarget();
            RaiseState();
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
            _mapper.SrcMaxX = Device.SpanX;
            _mapper.SrcMaxY = Device.SpanY;
            _mapper.PhysicalAspect = Device.PhysicalAspect;

            // If saved PressureMode was hardware pressure but new machine lacks it, fall back safely
            if (Settings.PressureMode == 2 && !HardwarePressureAvailable)
                Settings.PressureMode = 0;

            AppPaths.Log("touchpad found: " + Device.Name + " range=" + Device.SpanX + "x" + Device.SpanY +
                         " caps=[" + Device.CapabilitySummary() + "]");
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
            if (_output != null) _output.RefreshBounds();
            _filterX.Reset();
            _filterY.Reset();
            _hasLastFilter = false;
            ResetRelativeToCursor();
        }

        public Rectangle CurrentTarget { get { return _mapper.Target; } }

        public string TargetSummary()
        {
            Rectangle r = _mapper.Target;
            if (Settings.TargetMode == 0)
                return "显示器 " + (Settings.MonitorIndex + 1) + " · " + r.Width + "×" + r.Height;
            if (Settings.TargetMode == 1)
                return "窗口 · " + r.Width + "×" + r.Height;
            return "自定义 · " + r.Width + "×" + r.Height;
        }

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
            double s = Math.Max(0.0, Math.Min(1.0, Settings.Smoothing));
            // smoothing 0 -> bypassed (raw); 0.01..1.0 -> exponential cutoff 12 Hz down to 0.5 Hz
            double cutoff = 0.5 * Math.Pow(24.0, 1.0 - s);
            double beta = 0.002 + (1.0 - s) * 0.025;
            _filterX.Configure(cutoff, beta, 1.0);
            _filterY.Configure(cutoff, beta, 1.0);
            _hasLastFilter = false;
        }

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
                if (!Guard.Installed) Guard.Install();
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
                _pointerHovering = false;
                _wasMultiTouch = false;
                ResetRelativeToCursor();
            }
            else
            {
                ReleasePointer(true);
                Guard.Suppress = false;
                _suppressUntilLift = false;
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
            SetSuspended(!Suspended);
        }

        public void SetSuspended(bool value)
        {
            if (!_enabled || Suspended == value) return;
            Suspended = value;
            if (Suspended)
            {
                ReleasePointer(true);
                Guard.Suppress = false;
                _suppressUntilLift = false;
            }
            else
            {
                // Pick up from wherever the user moved the system cursor while paused
                ResetRelativeToCursor();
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
            if (_enabled) _framesSinceEnable++;
            DateTime now = DateTime.Now;
            double gapMs = _lastFrameAt == DateTime.MinValue ? 0 : (now - _lastFrameAt).TotalMilliseconds;
            _lastFrameAt = now;

            long ticks = frame.Timestamp;
            double dt = _lastFrameTicks == 0 ? 0.004 : (ticks - _lastFrameTicks) / 10000000.0;
            _lastFrameTicks = ticks;
            if (dt <= 0 || dt > 0.2) dt = 0.004;

            bool rejectPalm = Settings.PalmRejection && Device != null && Device.HasConfidence;
            int downCount = 0;
            TouchContact contact = new TouchContact();
            bool found = false;

            for (int i = 0; i < frame.Contacts.Length; i++)
            {
                TouchContact c = frame.Contacts[i];
                if (c.State == ContactState.None) break;
                if (rejectPalm && !c.Confident) continue;
                if (c.State == ContactState.Down)
                {
                    downCount++;
                    if (!found) { contact = c; found = true; }
                }
            }

            ContactCount = Math.Max(downCount, rejectPalm ? downCount : frame.Count);
            HasContact = downCount > 0;
            RawButtonDown = frame.ButtonDown;
            if (found)
            {
                LastRawX = contact.X;
                LastRawY = contact.Y;
                LastContactId = contact.Id;
            }

            if (!_enabled || Suspended)
            {
                if (_pointerDown || _pointerHovering) ReleasePointer(true);
                if (Suspended || !_enabled) Guard.Suppress = false;
                return;
            }

            // two or more fingers: get out of the way and let the touchpad scroll / zoom normally
            if (downCount >= 2 || (!rejectPalm && frame.RawDownCount >= 2))
            {
                _wasMultiTouch = true;
                ReleasePointer(false);
                Guard.Suppress = false;
                _suppressUntilLift = false;
                return;
            }

            if (!found || downCount == 0)
            {
                ReleasePointer(false);
                if (now > _suppressDeadline)
                {
                    Guard.Suppress = false;
                    _suppressUntilLift = false;
                }
                return;
            }

            // Returning from a 2-finger gesture: re-anchor relative cursor to system cursor
            if (_wasMultiTouch)
            {
                _wasMultiTouch = false;
                ResetRelativeToCursor();
            }

            bool wantDraw = !Settings.HoverMode || frame.ButtonDown;

            // The panel stops sending reports while a finger is held still, so a
            // genuine lift can be missed. A different contact id, a long silence,
            // or a teleport across the screen all mean "new stroke" - otherwise the
            // pen would draw a long line from the old position to the new one.
            bool newContact = contact.Id != _strokeContactId || gapMs > 700;
            if (!newContact && gapMs > 12 && _pointerDown && Settings.MappingMode == 0)
            {
                double mx, my;
                _mapper.Map(contact.X, contact.Y, out mx, out my);
                double ddx = mx - _lastFx;
                double ddy = my - _lastFy;
                double dist = Math.Sqrt(ddx * ddx + ddy * ddy);
                double limit = Math.Max(140.0, _mapper.Target.Width * 0.12);
                if (dist > limit) newContact = true;
            }

            if (newContact)
            {
                if (_pointerDown) ReleasePointer(false);
                _relativeAnchored = false;
                _strokeContactId = contact.Id;
                _filterX.Reset();
                _filterY.Reset();
                _hasLastFilter = false;
                _speed = 0;
            }

            double sx, sy;
            if (Settings.MappingMode == 0)
            {
                // absolute: the touchpad surface is the screen / canvas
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
                double sens = Settings.RelativeSensitivity;
                _relCursorX += (contact.X - _relLastX) * _mapper.ScaleX * sens;
                _relCursorY += (contact.Y - _relLastY) * _mapper.ScaleY * sens;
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

            double fx, fy;
            if (Settings.Smoothing <= 0.001)
            {
                fx = sx;
                fy = sy;
            }
            else
            {
                fx = _filterX.Filter(sx, dt);
                fy = _filterY.Filter(sy, dt);
            }

            if (_hasLastFilter)
            {
                double vx = (fx - _lastFx) / dt;
                double vy = (fy - _lastFy) / dt;
                double instant = Math.Sqrt(vx * vx + vy * vy);
                _speed = _speed * 0.7 + instant * 0.3;
            }
            else
            {
                _speed = 0;
                _hasLastFilter = true;
            }
            _lastFx = fx;
            _lastFy = fy;

            int x = (int)Math.Round(fx);
            int y = (int)Math.Round(fy);
            LastScreenX = x;
            LastScreenY = y;

            int pressure = ComputePressure(_speed, contact.Pressure);

            if (Settings.BlockNativeMouse)
            {
                Guard.Suppress = true;
                _suppressDeadline = now.AddMilliseconds(120);
                _suppressUntilLift = true;
            }
            else
            {
                Guard.Suppress = false;
                _suppressUntilLift = false;
            }

            if (_output == null) _output = CreateOutput();
            if (!_output.EnsureReady()) return;

            if (!wantDraw)
            {
                if (_pointerDown)
                {
                    _output.Up();
                    _pointerDown = false;
                }
                _output.Hover(x, y);
                _pointerHovering = true;
                return;
            }

            if (!_pointerDown)
            {
                _output.Down(x, y, pressure);
                _pointerDown = _output.IsDown;
                _pointerHovering = true;
            }
            else
            {
                _output.Move(x, y, pressure);
            }
        }

        private int ComputePressure(double speed, int hardwarePressure)
        {
            double p;
            if (Settings.PressureMode == 2 && hardwarePressure > 0)
            {
                double gain = 0.5 + (Settings.FixedPressure / 1024.0);
                p = hardwarePressure * gain;
            }
            else if (Settings.PressureMode == 1)
            {
                double scale = 0.4 + 0.85 * (Settings.FixedPressure / 1024.0);
                p = 1024.0 * scale * (0.28 + 0.72 * Math.Exp(-speed / 1100.0));
            }
            else
            {
                p = Settings.FixedPressure;
            }

            _pressure = _pressure * 0.65 + p * 0.35;
            int value = (int)Math.Round(_pressure);
            if (value < 1) value = 1;
            if (value > 1024) value = 1024;
            return value;
        }

        public void ReleasePointer()
        {
            ReleasePointer(false);
        }

        public void ReleasePointer(bool leaveRange)
        {
            if (_output != null)
            {
                if (_pointerDown) _output.Up();
                if (leaveRange && _pointerHovering)
                {
                    _output.Leave();
                    _pointerHovering = false;
                }
            }
            _pointerDown = false;
            _relativeAnchored = false;
            _strokeContactId = -1;
            _hasLastFilter = false;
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
            // so only a long silence (device gone / driver restarted) may drop the stroke
            if (_enabled && _pointerDown && _lastFrameAt != DateTime.MinValue &&
                (now - _lastFrameAt).TotalMilliseconds > 5000)
            {
                if ((now - _watchdogStamp).TotalSeconds > 5)
                {
                    _watchdogStamp = now;
                    AppPaths.Log("watchdog: no reports for 5s, releasing pointer");
                }
                ReleasePointer(true);
                Guard.Suppress = false;
                _suppressUntilLift = false;
            }

            // cleanly exit pen hover range after 1.5s of idle time
            if (_enabled && !_pointerDown && _pointerHovering && _lastFrameAt != DateTime.MinValue &&
                (now - _lastFrameAt).TotalMilliseconds > 1500)
            {
                ReleasePointer(true);
            }

            if (_suppressUntilLift && !_pointerDown && now > _suppressDeadline)
            {
                Guard.Suppress = false;
                _suppressUntilLift = false;
            }

            // nothing has ever arrived since enabling: re-register raw input once
            DateTime frameRef = _lastFrameAt > _enabledAt ? _lastFrameAt : _enabledAt;
            if (_enabled && !_rescanned && _framesSinceEnable == 0 && (now - frameRef).TotalSeconds > 3)
            {
                _rescanned = true;
                AppPaths.Log("no frames for 3s -> re-register raw input, hwnd=" +
                             (Listener != null ? Listener.HostHandle.ToInt64().ToString("X") : "none"));
                if (Listener != null) Listener.ReRegister();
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
            if (_displayHooked)
            {
                try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
                _displayHooked = false;
            }
            UnregisterHotkeys();
            ReleasePointer(true);
            Guard.Suppress = false;
            Guard.Dispose();
            if (_output != null) { _output.Dispose(); _output = null; }
            if (Listener != null) { Listener.Dispose(); Listener = null; }
            if (Device != null) { Device.Release(); Device = null; }
        }

        public string HotkeyText() { return FormatHotkey(Settings.HotkeyModifiers, Settings.HotkeyKey); }
        public string PauseHotkeyText() { return FormatHotkey(Settings.PauseHotkeyModifiers, Settings.PauseHotkeyKey); }
        public string MappingHotkeyText() { return FormatHotkey(Settings.MappingHotkeyModifiers, Settings.MappingHotkeyKey); }
        public string ModeHotkeyText() { return FormatHotkey(Settings.ModeHotkeyModifiers, Settings.ModeHotkeyKey); }

        // ---------------------------------------------------------------- global hotkeys

        public const int HkToggle = 1;
        public const int HkPause = 2;
        public const int HkMapping = 3;
        public const int HkMode = 4;
        private const int HotkeyBase = 0x5100;

        public IntPtr HotkeyWindow = IntPtr.Zero;
        public readonly bool[] HotkeyOk = new bool[6];
        private readonly bool[] _hotkeyRegistered = new bool[6];

        public bool HasHotkeyConflict
        {
            get
            {
                for (int i = 1; i <= 4; i++) if (!HotkeyOk[i]) return true;
                return false;
            }
        }

        /// <summary>Temporarily unregisters hotkeys while a HotkeyBox is recording,
        /// without clearing HotkeyOk conflict flags.</summary>
        public void BeginHotkeyCapture()
        {
            if (_hotkeyCaptureActive) return;
            _hotkeyCaptureActive = true;
            UnregisterRegisteredOnly();
        }

        public void EndHotkeyCapture()
        {
            if (!_hotkeyCaptureActive) return;
            _hotkeyCaptureActive = false;
            ReloadHotkeys();
        }

        public void ReloadHotkeys()
        {
            _hotkeyCaptureActive = false;
            UnregisterRegisteredOnly();
            if (HotkeyWindow == IntPtr.Zero) return;

            int[] mods = new int[5];
            int[] keys = new int[5];
            mods[HkToggle] = Settings.HotkeyModifiers; keys[HkToggle] = Settings.HotkeyKey;
            mods[HkPause] = Settings.PauseHotkeyModifiers; keys[HkPause] = Settings.PauseHotkeyKey;
            mods[HkMapping] = Settings.MappingHotkeyModifiers; keys[HkMapping] = Settings.MappingHotkeyKey;
            mods[HkMode] = Settings.ModeHotkeyModifiers; keys[HkMode] = Settings.ModeHotkeyKey;

            for (int id = 1; id <= 4; id++)
            {
                bool dup = false;
                for (int j = 1; j < id; j++)
                {
                    if (mods[j] == mods[id] && keys[j] == keys[id]) { dup = true; break; }
                }
                if (dup)
                {
                    HotkeyOk[id] = false;
                    _hotkeyRegistered[id] = false;
                    AppPaths.Log("RegisterHotKey(" + id + ") duplicate binding");
                    continue;
                }
                bool ok = RegisterOne(id, mods[id], keys[id]);
                HotkeyOk[id] = ok;
                _hotkeyRegistered[id] = ok;
            }
        }

        private bool RegisterOne(int id, int modifiers, int key)
        {
            bool ok = Native.RegisterHotKey(HotkeyWindow, HotkeyBase + id, (uint)modifiers, (uint)key);
            if (!ok) AppPaths.Log("RegisterHotKey(" + id + ") failed: " + Native.FormatError(System.Runtime.InteropServices.Marshal.GetLastWin32Error()));
            return ok;
        }

        private void UnregisterRegisteredOnly()
        {
            for (int id = 1; id <= 4; id++)
            {
                if (_hotkeyRegistered[id])
                {
                    Native.UnregisterHotKey(HotkeyWindow, HotkeyBase + id);
                    _hotkeyRegistered[id] = false;
                }
            }
        }

        public void UnregisterHotkeys()
        {
            UnregisterRegisteredOnly();
            for (int id = 1; id <= 4; id++) HotkeyOk[id] = false;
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
                    ReleasePointer(false);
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
            text += FormatKeyName(k);
            return text;
        }

        private static string FormatKeyName(Keys k)
        {
            if (k >= Keys.D0 && k <= Keys.D9) return ((char)('0' + (k - Keys.D0))).ToString();
            switch (k)
            {
                case Keys.Space: return "空格";
                case Keys.Oemtilde: return "`";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                case Keys.OemOpenBrackets: return "[";
                case Keys.OemCloseBrackets: return "]";
                case Keys.OemSemicolon: return ";";
                case Keys.OemQuotes: return "'";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
                case Keys.OemPipe: return "\\";
                case Keys.Back: return "Backspace";
                case Keys.Return: return "Enter";
                default: return k.ToString();
            }
        }
    }
}
