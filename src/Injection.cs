using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace TouchpadTablet
{
    internal abstract class PointerOutput
    {
        public bool IsDown;
        public int LastX, LastY;
        public string Error = "";

        public abstract bool EnsureReady();
        public abstract void Hover(int x, int y);
        public abstract void Down(int x, int y, int pressure);
        public abstract void Move(int x, int y, int pressure);
        public abstract void Up();
        public virtual void Leave() { }
        public virtual void RefreshBounds() { }
        public virtual void Dispose() { }
    }

    /// <summary>Injects a real Windows Ink pen pointer (pressure aware).</summary>
    internal class PenOutput : PointerOutput
    {
        private const uint PenId = 1;
        private IntPtr _device = IntPtr.Zero;
        private bool _inRange;

        public IntPtr Device { get { return _device; } }

        public override bool EnsureReady()
        {
            if (_device != IntPtr.Zero) return true;
            _device = Native.CreateSyntheticPointerDevice(Native.PT_PEN, 1, Native.POINTER_FEEDBACK_NONE);
            if (_device == IntPtr.Zero)
            {
                int code = Marshal.GetLastWin32Error();
                Error = Native.FormatError(code);
                AppPaths.Log("CreateSyntheticPointerDevice failed: " + Error);
                return false;
            }
            Error = "";
            AppPaths.Log("synthetic pen device created");
            return true;
        }

        private bool Send(int x, int y, int pressure, uint flags)
        {
            Native.POINTER_TYPE_INFO info = new Native.POINTER_TYPE_INFO();
            info.type = Native.PT_PEN;

            Native.POINTER_PEN_INFO pen = new Native.POINTER_PEN_INFO();
            pen.pointerInfo.pointerType = Native.PT_PEN;
            pen.pointerInfo.pointerId = PenId;
            pen.pointerInfo.ptPixelLocation = new Native.POINT { X = x, Y = y };
            pen.pointerInfo.ptPixelLocationRaw = pen.pointerInfo.ptPixelLocation;
            pen.pointerInfo.ptHimetricLocation = pen.pointerInfo.ptPixelLocation;
            pen.pointerInfo.ptHimetricLocationRaw = pen.pointerInfo.ptPixelLocation;
            pen.pointerInfo.pointerFlags = flags;
            pen.pointerInfo.dwTime = 0;
            pen.penMask = Native.PEN_MASK_PRESSURE;
            pen.pressure = (uint)Math.Max(1, Math.Min(1024, pressure));
            pen.penFlags = 0;
            info.penInfo = pen;

            if (!Native.InjectSyntheticPointerInput(_device, ref info, 1))
            {
                int code = Marshal.GetLastWin32Error();
                Error = Native.FormatError(code);
                return false;
            }
            Error = "";
            return true;
        }

        public override void Hover(int x, int y)
        {
            if (_device == IntPtr.Zero) return;
            if (IsDown) Up();
            LastX = x; LastY = y;
            if (Send(x, y, 1, Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_UPDATE))
                _inRange = true;
        }

        public override void Down(int x, int y, int pressure)
        {
            if (_device == IntPtr.Zero) return;
            if (!_inRange)
            {
                // some apps ignore a pen that has never been "seen" in range
                Send(x, y, 1, Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_UPDATE);
                _inRange = true;
            }
            LastX = x; LastY = y;
            if (Send(x, y, pressure, Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_INCONTACT |
                                     Native.POINTER_FLAG_DOWN | Native.POINTER_FLAG_PRIMARY))
            {
                IsDown = true;
            }
        }

        public override void Move(int x, int y, int pressure)
        {
            if (_device == IntPtr.Zero || !IsDown) return;
            LastX = x; LastY = y;
            Send(x, y, pressure, Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_INCONTACT | Native.POINTER_FLAG_UPDATE);
        }

        public override void Up()
        {
            if (_device == IntPtr.Zero || !IsDown) return;
            IsDown = false;
            Send(LastX, LastY, 1, Native.POINTER_FLAG_INRANGE | Native.POINTER_FLAG_UP);
        }

        public override void Leave()
        {
            if (_device == IntPtr.Zero) return;
            if (IsDown) Up();
            if (_inRange)
            {
                Send(LastX, LastY, 1, Native.POINTER_FLAG_UPDATE);
                _inRange = false;
            }
        }

        public override void Dispose()
        {
            if (_device != IntPtr.Zero)
            {
                Leave();
                Native.DestroySyntheticPointerDevice(_device);
                _device = IntPtr.Zero;
            }
        }
    }

    /// <summary>Fallback: absolute mouse movement - works with every app, no pressure.</summary>
    internal class MouseOutput : PointerOutput
    {
        public const ulong Magic = 0x54505442UL; // "TPTB"

        private Rectangle _virtual;

        public MouseOutput()
        {
            RefreshBounds();
        }

        public override void RefreshBounds()
        {
            _virtual = new Rectangle(
                Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN),
                Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN),
                Math.Max(1, Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN)),
                Math.Max(1, Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN)));
        }

        public override bool EnsureReady() { return true; }

        private static uint Normalize(int value, int origin, int size)
        {
            if (size <= 1) return 0;
            double t = (value - origin) / (double)(size - 1);
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return (uint)Math.Round(t * 65535.0);
        }

        private void Send(uint flags)
        {
            Native.INPUT input = new Native.INPUT();
            input.type = Native.INPUT_MOUSE;
            input.mi.dx = (int)Normalize(LastX, _virtual.Left, _virtual.Width);
            input.mi.dy = (int)Normalize(LastY, _virtual.Top, _virtual.Height);
            input.mi.mouseData = 0;
            input.mi.dwFlags = flags | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK | Native.MOUSEEVENTF_MOVE;
            input.mi.time = 0;
            input.mi.dwExtraInfo = new IntPtr((long)Magic);
            Native.INPUT[] arr = new Native.INPUT[1];
            arr[0] = input;
            Native.SendInput(1, arr, Marshal.SizeOf(typeof(Native.INPUT)));
        }

        public override void Hover(int x, int y)
        {
            if (IsDown) Up();
            LastX = x; LastY = y;
            Send(0);
        }

        public override void Down(int x, int y, int pressure)
        {
            LastX = x; LastY = y;
            IsDown = true;
            Send(Native.MOUSEEVENTF_LEFTDOWN);
        }

        public override void Move(int x, int y, int pressure)
        {
            if (!IsDown) return;
            LastX = x; LastY = y;
            Send(0);
        }

        public override void Up()
        {
            if (!IsDown) return;
            IsDown = false;
            Send(Native.MOUSEEVENTF_LEFTUP);
        }
    }

    /// <summary>
    /// Swallows the mouse events that the touchpad's own driver generates while a
    /// finger is on the pad, so they do not fight with the injected pointer.
    /// </summary>
    internal class MouseGuard : IDisposable
    {
        private Native.LowLevelMouseProc _proc;
        private IntPtr _hook = IntPtr.Zero;
        private volatile bool _suppress;

        public bool Installed { get { return _hook != IntPtr.Zero; } }
        public bool Suppress
        {
            get { return _suppress; }
            set { _suppress = value; }
        }

        public bool Install()
        {
            if (_hook != IntPtr.Zero) return true;
            _proc = HookProc;
            IntPtr module = Native.GetModuleHandleW(null);
            _hook = Native.SetWindowsHookExW(Native.WH_MOUSE_LL, _proc, module, 0);
            if (_hook == IntPtr.Zero)
                AppPaths.Log("SetWindowsHookEx failed: " + Native.FormatError(Marshal.GetLastWin32Error()));
            return _hook != IntPtr.Zero;
        }

        private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _suppress)
            {
                int msg = (int)wParam;
                if (msg == Native.WM_MOUSEMOVE || msg == Native.WM_LBUTTONDOWN || msg == Native.WM_LBUTTONUP ||
                    msg == Native.WM_RBUTTONDOWN || msg == Native.WM_RBUTTONUP || msg == Native.WM_MBUTTONDOWN ||
                    msg == Native.WM_MBUTTONUP || msg == Native.WM_MOUSEWHEEL || msg == Native.WM_MOUSEHWHEEL)
                {
                    Native.MSLLHOOKSTRUCT info = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    if ((ulong)info.dwExtraInfo.ToInt64() != MouseOutput.Magic)
                        return (IntPtr)1;
                }
            }
            return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (_hook != IntPtr.Zero)
            {
                Native.UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
        }
    }
}
