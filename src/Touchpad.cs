using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace TouchpadTablet
{
    internal enum ContactState { None = 0, Hover = 1, Down = 2 }

    internal struct TouchContact
    {
        public int Id;
        public ContactState State;
        public int X, Y;
        public bool Confident;
        public int Pressure; // 0 = not reported by hardware, otherwise 1..1024
    }

    internal class TouchFrame
    {
        public long Timestamp;
        public int Count;              // contacts reported by the device
        public int DownCount;          // confident contacts with tip switch pressed
        public int RawDownCount;       // all contacts with tip switch pressed (including low-confidence)
        public bool ButtonDown;        // physical clickpad button pressed
        public readonly TouchContact[] Contacts = new TouchContact[10];
    }

    /// <summary>A Windows Precision Touchpad (HID collection: digitizer / touch pad).</summary>
    internal class TouchpadDevice
    {
        public string Name = "";
        public string Manufacturer = "";
        public string Path = "";
        public int MinX;
        public int MaxX = 1;
        public int MinY;
        public int MaxY = 1;
        public double PhysicalWidthMm;
        public double PhysicalHeightMm;
        public double PhysicalAspect; // > 0 when physical X/Y dimensions are valid
        public bool HasConfidence;
        public bool HasPressure;
        public int PressureMin;
        public int PressureMax;
        public bool HasContactSize;
        public int WidthMax;
        public int HeightMax;
        public bool HasClickButton;
        public int ReportLength;
        public int ContactCountLc = -1;
        public readonly List<int> ContactLcs = new List<int>();
        public IntPtr PreparsedData = IntPtr.Zero;

        internal IntPtr Handle = IntPtr.Zero;

        public int SpanX { get { return Math.Max(1, MaxX - MinX); } }
        public int SpanY { get { return Math.Max(1, MaxY - MinY); } }

        public string CapabilitySummary()
        {
            List<string> parts = new List<string>();
            parts.Add(ContactLcs.Count + " 触点");
            if (PhysicalWidthMm > 5 && PhysicalHeightMm > 5)
                parts.Add(Math.Round(PhysicalWidthMm) + "×" + Math.Round(PhysicalHeightMm) + "mm");
            if (HasConfidence) parts.Add("防误触");
            if (HasPressure) parts.Add("硬件压感");
            else if (HasContactSize) parts.Add("接触面积");
            if (HasClickButton) parts.Add("按压键");
            return string.Join(" · ", parts.ToArray());
        }

        public void Release()
        {
            if (Handle != IntPtr.Zero) { Native.CloseHandle(Handle); Handle = IntPtr.Zero; }
            if (PreparsedData != IntPtr.Zero) { Native.HidD_FreePreparsedData(PreparsedData); PreparsedData = IntPtr.Zero; }
        }
    }

    /// <summary>
    /// Reads raw HID reports from the touchpad through Raw Input and turns them
    /// into TouchFrame objects.  Does not require exclusive access to the device.
    /// </summary>
    internal class TouchpadListener : IDisposable
    {
        private readonly TouchpadDevice _device;
        private readonly HostWindow _window;
        private readonly ushort[] _usages = new ushort[32];
        private readonly TouchFrame _frame = new TouchFrame();
        private IntPtr _rawBuffer = IntPtr.Zero;
        private int _rawBufferSize;
        private byte[] _reportBuffer = new byte[128];
        private bool _disposed;

        public event Action<TouchFrame> FrameReceived;
        public IntPtr HostHandle { get { return _window.Handle; } }
        public long ReportCount;
        public bool Registered;

        private class HostWindow : Form
        {
            public TouchpadListener Listener;
            public HostWindow()
            {
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                Location = new System.Drawing.Point(-32000, -32000);
                Size = new System.Drawing.Size(2, 2);
                Opacity = 0.01;
                TopMost = false;
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x00000080 | 0x08000000; // WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE
                    return cp;
                }
            }
            public void Open()
            {
                Show();
            }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x00FF) Listener.OnRawInput(m.LParam);
                base.WndProc(ref m);
            }
        }

        public TouchpadListener(TouchpadDevice device)
        {
            _device = device;
            _window = new HostWindow();
            _window.Listener = this;
            _window.Open();
            Application.DoEvents();
            Registered = Register();
        }

        private bool Register()
        {
            Native.RAWINPUTDEVICE[] rid = new Native.RAWINPUTDEVICE[1];
            rid[0].usUsagePage = 0x0D;
            rid[0].usUsage = 0x05;
            rid[0].dwFlags = 0x00000100; // RIDEV_INPUTSINK
            rid[0].hwndTarget = _window.Handle;
            return Native.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE)));
        }

        public void ReRegister()
        {
            Registered = Register();
            AppPaths.Log("raw input re-registered: " + Registered);
        }

        private void EnsureRawBuffer(int size)
        {
            if (_rawBuffer != IntPtr.Zero && _rawBufferSize >= size) return;
            if (_rawBuffer != IntPtr.Zero) Marshal.FreeHGlobal(_rawBuffer);
            int alloc = Math.Max(size, 512);
            _rawBuffer = Marshal.AllocHGlobal(alloc);
            _rawBufferSize = alloc;
        }

        private void OnRawInput(IntPtr hRawInput)
        {
            if (_disposed) return;
            ReportCount++;
            uint size = 0;
            uint headerSizeU = (uint)Marshal.SizeOf(typeof(Native.RAWINPUTHEADER));
            Native.GetRawInputData(hRawInput, 0x10000003, IntPtr.Zero, ref size, headerSizeU);
            if (size == 0 || size > 4096) return;

            EnsureRawBuffer((int)size);
            if (Native.GetRawInputData(hRawInput, 0x10000003, _rawBuffer, ref size, headerSizeU) != size) return;
            if (Marshal.ReadInt32(_rawBuffer, 0) != 2) return; // RIM_TYPEHID

            int headerSize = (int)headerSizeU;
            int sizeHid = Marshal.ReadInt32(_rawBuffer, headerSize);
            int count = Marshal.ReadInt32(_rawBuffer, headerSize + 4);
            if (sizeHid <= 0 || count <= 0 || sizeHid > 512 || count > 32) return;
            if (headerSize + 8 + sizeHid * count > (int)size) return;

            if (_reportBuffer.Length < sizeHid) _reportBuffer = new byte[sizeHid];

            long dataBase = _rawBuffer.ToInt64() + headerSize + 8;
            Action<TouchFrame> handler = FrameReceived;

            // Process every HID report in the batch individually
            for (int r = 0; r < count; r++)
            {
                Marshal.Copy(new IntPtr(dataBase + r * sizeHid), _reportBuffer, 0, sizeHid);
                Decode(_reportBuffer, sizeHid);
                if (handler != null) handler(_frame);
            }
        }

        private void Decode(byte[] report, int reportLen)
        {
            TouchFrame f = _frame;
            f.Timestamp = DateTime.UtcNow.Ticks;
            f.Count = 0;
            f.DownCount = 0;
            f.RawDownCount = 0;
            f.ButtonDown = false;

            // the frame object is reused: contacts left over from the previous
            // report would otherwise look like fingers that are still down
            for (int i = 0; i < f.Contacts.Length; i++)
            {
                f.Contacts[i].State = ContactState.None;
                f.Contacts[i].Id = 0;
                f.Contacts[i].X = 0;
                f.Contacts[i].Y = 0;
                f.Contacts[i].Confident = true;
                f.Contacts[i].Pressure = 0;
            }

            uint uLen = (uint)reportLen;
            uint v;
            int reported = 0;
            if (_device.ContactCountLc >= 0 &&
                Native.HidP_GetUsageValue(0, 0x0D, (ushort)_device.ContactCountLc, 0x54, out v, _device.PreparsedData, report, uLen) == Native.HIDP_STATUS_SUCCESS)
                reported = (int)v;
            f.Count = reported;

            // Physical clickpad button (Usage Page 0x09 Button, Usage 0x01 Button 1)
            if (_device.HasClickButton)
            {
                uint bLen = (uint)_usages.Length;
                if (Native.HidP_GetUsages(0, 0x09, 0, _usages, ref bLen, _device.PreparsedData, report, uLen) == Native.HIDP_STATUS_SUCCESS)
                {
                    for (uint k = 0; k < bLen; k++)
                    {
                        if (_usages[k] == 0x01) { f.ButtonDown = true; break; }
                    }
                }
            }

            int n = 0;
            for (int i = 0; i < _device.ContactLcs.Count; i++)
            {
                int lc = _device.ContactLcs[i];
                TouchContact c = new TouchContact();
                c.State = ContactState.None;
                c.Confident = true;

                uint x, y;
                if (Native.HidP_GetUsageValue(0, 0x01, (ushort)lc, 0x30, out x, _device.PreparsedData, report, uLen) != Native.HIDP_STATUS_SUCCESS) continue;
                if (Native.HidP_GetUsageValue(0, 0x01, (ushort)lc, 0x31, out y, _device.PreparsedData, report, uLen) != Native.HIDP_STATUS_SUCCESS) continue;

                bool tip = false, confident = false, inRange = false;
                uint len = (uint)_usages.Length;
                if (Native.HidP_GetUsages(0, 0x0D, (ushort)lc, _usages, ref len, _device.PreparsedData, report, uLen) == Native.HIDP_STATUS_SUCCESS)
                {
                    for (uint k = 0; k < len; k++)
                    {
                        ushort u = _usages[k];
                        if (u == 0x42) tip = true;             // Tip Switch
                        else if (u == 0x47) confident = true;  // Confidence (palm rejection)
                        else if (u == 0x32) inRange = true;    // In Range
                    }
                }

                // If device supports Confidence (0x47), use it for palm rejection; otherwise default true
                c.Confident = _device.HasConfidence ? confident : true;
                if (!tip && !inRange && !confident) continue;

                uint id;
                if (Native.HidP_GetUsageValue(0, 0x0D, (ushort)lc, 0x51, out id, _device.PreparsedData, report, uLen) != Native.HIDP_STATUS_SUCCESS) id = (uint)i;

                c.Id = (int)id;
                c.X = (int)x - _device.MinX;
                c.Y = (int)y - _device.MinY;
                c.State = tip ? ContactState.Down : ContactState.Hover;

                if (tip)
                {
                    f.RawDownCount++;
                    if (c.Confident) f.DownCount++;

                    // Optional hardware pressure or contact area
                    if (_device.HasPressure)
                    {
                        uint pVal;
                        if (Native.HidP_GetUsageValue(0, 0x0D, (ushort)lc, 0x30, out pVal, _device.PreparsedData, report, uLen) == Native.HIDP_STATUS_SUCCESS)
                        {
                            double span = Math.Max(1.0, _device.PressureMax - _device.PressureMin);
                            double norm = ((int)pVal - _device.PressureMin) / span;
                            c.Pressure = Math.Max(1, Math.Min(1024, (int)Math.Round(norm * 1024.0)));
                        }
                    }
                    else if (_device.HasContactSize)
                    {
                        uint cw = 0, ch = 0;
                        bool hasW = Native.HidP_GetUsageValue(0, 0x0D, (ushort)lc, 0x48, out cw, _device.PreparsedData, report, uLen) == Native.HIDP_STATUS_SUCCESS;
                        bool hasH = Native.HidP_GetUsageValue(0, 0x0D, (ushort)lc, 0x49, out ch, _device.PreparsedData, report, uLen) == Native.HIDP_STATUS_SUCCESS;
                        if (hasW || hasH)
                        {
                            double wn = hasW && _device.WidthMax > 0 ? cw / (double)_device.WidthMax : 0;
                            double hn = hasH && _device.HeightMax > 0 ? ch / (double)_device.HeightMax : wn;
                            if (!hasW) wn = hn;
                            double area = Math.Sqrt(Math.Max(0, wn * hn));
                            c.Pressure = Math.Max(1, Math.Min(1024, (int)Math.Round(area * 1024.0)));
                        }
                    }
                }

                f.Contacts[n++] = c;
                if (n >= f.Contacts.Length) break;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Native.RAWINPUTDEVICE[] rid = new Native.RAWINPUTDEVICE[1];
            rid[0].usUsagePage = 0x0D;
            rid[0].usUsage = 0x05;
            rid[0].dwFlags = 0x00000001; // RIDEV_REMOVE
            rid[0].hwndTarget = IntPtr.Zero;
            Native.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE)));
            if (_window != null) { try { _window.Close(); _window.Dispose(); } catch { } }
            if (_rawBuffer != IntPtr.Zero) { Marshal.FreeHGlobal(_rawBuffer); _rawBuffer = IntPtr.Zero; }
        }
    }

    internal static class TouchpadFinder
    {
        /// <summary>Finds the first precision touchpad. Returns null when there is none.</summary>
        public static TouchpadDevice Find()
        {
            TouchpadDevice best = null;
            Guid g = Native.GUID_DEVINTERFACE_HID;
            IntPtr set = Native.SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, Native.DIGCF_PRESENT | Native.DIGCF_DEVICEINTERFACE);
            if (set == IntPtr.Zero || set == (IntPtr)(-1)) return null;
            try
            {
                Native.SP_DEVICE_INTERFACE_DATA did = new Native.SP_DEVICE_INTERFACE_DATA();
                did.cbSize = Marshal.SizeOf(typeof(Native.SP_DEVICE_INTERFACE_DATA));
                for (int i = 0; ; i++)
                {
                    if (!Native.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref did)) break;
                    Native.SP_DEVINFO_DATA info = new Native.SP_DEVINFO_DATA();
                    info.cbSize = Marshal.SizeOf(typeof(Native.SP_DEVINFO_DATA));
                    int need;
                    Native.SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out need, ref info);
                    if (need <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(need);
                    string path;
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!Native.SetupDiGetDeviceInterfaceDetail(set, ref did, buf, need, out need, ref info)) continue;
                        path = Marshal.PtrToStringUni((IntPtr)((long)buf + 4));
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                    if (string.IsNullOrEmpty(path)) continue;

                    string friendly = ReadStringProperty(set, ref info, 0x0C); // SPDRP_FRIENDLYNAME
                    if (string.IsNullOrEmpty(friendly)) friendly = ReadStringProperty(set, ref info, 0x00); // DEVICEDESC

                    TouchpadDevice dev = Probe(path, friendly);
                    if (dev != null) { best = dev; break; }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(set); }
            return best;
        }

        private static string ReadStringProperty(IntPtr set, ref Native.SP_DEVINFO_DATA info, int property)
        {
            byte[] buffer = new byte[1024];
            int required;
            int type;
            if (!Native.SetupDiGetDeviceRegistryProperty(set, ref info, property, out type, buffer, buffer.Length, out required))
                return "";
            if (required <= 0 || required > buffer.Length) return "";
            return Encoding.Unicode.GetString(buffer, 0, Math.Min(required, buffer.Length)).TrimEnd('\0');
        }

        private static double PhysicalSpanMm(int pMin, int pMax, uint units, uint unitsExp)
        {
            if (pMax <= pMin) return 0;
            double span = pMax - pMin;
            int exp = (int)(unitsExp & 0x0F);
            if (exp >= 8) exp -= 16;
            double scale = Math.Pow(10.0, exp);
            uint system = units & 0x0F;
            if (system == 1) return span * scale * 10.0;        // SI Linear (cm -> mm)
            if (system == 3) return span * scale * 25.4;        // English Linear (in -> mm)
            return 0;
        }

        private static TouchpadDevice Probe(string path, string friendlyName)
        {
            // query-only access is enough to read the report descriptor and works
            // even when the touchpad driver keeps the device open for reading
            IntPtr h = Native.CreateFileW(path, 0u, 3u, IntPtr.Zero, 3u, 0u, IntPtr.Zero);
            if (h == (IntPtr)(-1)) return null;

            IntPtr ppd;
            if (!Native.HidD_GetPreparsedData(h, out ppd)) { Native.CloseHandle(h); return null; }

            Native.HIDP_CAPS caps = new Native.HIDP_CAPS();
            caps.Reserved = new ushort[17];
            if (Native.HidP_GetCaps(ppd, ref caps) != Native.HIDP_STATUS_SUCCESS ||
                caps.UsagePage != 0x0D || caps.Usage != 0x05)
            {
                Native.HidD_FreePreparsedData(ppd);
                Native.CloseHandle(h);
                return null;
            }

            TouchpadDevice dev = new TouchpadDevice();
            dev.Path = path;
            dev.Handle = h;
            dev.PreparsedData = ppd;
            dev.ReportLength = caps.InputReportByteLength;

            StringBuilder sb = new StringBuilder(256);
            if (Native.HidD_GetProductString(h, sb, 256)) dev.Name = sb.ToString();
            sb = new StringBuilder(256);
            if (Native.HidD_GetManufacturerString(h, sb, 256)) dev.Manufacturer = sb.ToString();
            if (!string.IsNullOrEmpty(friendlyName)) dev.Name = friendlyName.Replace("&amp;", "&");
            if (string.IsNullOrEmpty(dev.Name)) dev.Name = "Precision Touchpad";

            // Inspect button caps: Confidence (0x0D/0x47) and physical click button (0x09/0x01)
            ushort btnCount = caps.NumberInputButtonCaps;
            if (btnCount > 0 && btnCount <= 1024)
            {
                Native.HIDP_BUTTON_CAPS[] btnCaps = new Native.HIDP_BUTTON_CAPS[btnCount];
                for (int i = 0; i < btnCaps.Length; i++) btnCaps[i].Reserved = new uint[10];
                ushort bLen = btnCount;
                if (Native.HidP_GetButtonCaps(0, btnCaps, ref bLen, ppd) == Native.HIDP_STATUS_SUCCESS)
                {
                    for (int i = 0; i < bLen; i++)
                    {
                        Native.HIDP_BUTTON_CAPS bc = btnCaps[i];
                        ushort uMin = bc.UsageMin;
                        ushort uMax = bc.IsRange != 0 ? bc.UsageMax : bc.UsageMin;
                        if (bc.UsagePage == 0x0D && uMin <= 0x47 && 0x47 <= uMax) dev.HasConfidence = true;
                        if (bc.UsagePage == 0x09 && uMin <= 0x01 && 0x01 <= uMax) dev.HasClickButton = true;
                    }
                }
            }

            // work out which link collections carry a contact, and the coordinate range
            ushort count = caps.NumberInputValueCaps;
            if (count == 0 || count > 1024) { dev.Release(); return null; }

            Native.HIDP_VALUE_CAPS[] valueCaps = new Native.HIDP_VALUE_CAPS[count];
            for (int i = 0; i < valueCaps.Length; i++) valueCaps[i].Reserved2 = new ushort[5];
            ushort len = count;
            if (Native.HidP_GetValueCaps(0, valueCaps, ref len, ppd) != Native.HIDP_STATUS_SUCCESS) { dev.Release(); return null; }

            List<int> xLc = new List<int>(), yLc = new List<int>();
            int physSpanX = 0, physSpanY = 0;
            uint unitsX = 0, unitsY = 0, expX = 0, expY = 0;

            for (int i = 0; i < len; i++)
            {
                Native.HIDP_VALUE_CAPS c = valueCaps[i];
                if (c.UsagePage == 0x01 && c.UsageMin == 0x30)
                {
                    xLc.Add(c.LinkCollection);
                    dev.MinX = c.LogicalMin;
                    dev.MaxX = Math.Max(c.LogicalMin + 1, c.LogicalMax);
                    if (c.PhysicalMax > c.PhysicalMin)
                    {
                        physSpanX = c.PhysicalMax - c.PhysicalMin;
                        unitsX = c.Units;
                        expX = c.UnitsExp;
                        dev.PhysicalWidthMm = PhysicalSpanMm(c.PhysicalMin, c.PhysicalMax, c.Units, c.UnitsExp);
                    }
                }
                else if (c.UsagePage == 0x01 && c.UsageMin == 0x31)
                {
                    yLc.Add(c.LinkCollection);
                    dev.MinY = c.LogicalMin;
                    dev.MaxY = Math.Max(c.LogicalMin + 1, c.LogicalMax);
                    if (c.PhysicalMax > c.PhysicalMin)
                    {
                        physSpanY = c.PhysicalMax - c.PhysicalMin;
                        unitsY = c.Units;
                        expY = c.UnitsExp;
                        dev.PhysicalHeightMm = PhysicalSpanMm(c.PhysicalMin, c.PhysicalMax, c.Units, c.UnitsExp);
                    }
                }
                else if (c.UsagePage == 0x0D && c.UsageMin == 0x54)
                {
                    dev.ContactCountLc = c.LinkCollection;
                }
                else if (c.UsagePage == 0x0D && c.UsageMin == 0x30 && c.LogicalMax > c.LogicalMin)
                {
                    dev.HasPressure = true;
                    dev.PressureMin = c.LogicalMin;
                    dev.PressureMax = c.LogicalMax;
                }
                else if (c.UsagePage == 0x0D && c.UsageMin == 0x48 && c.LogicalMax > 0)
                {
                    dev.HasContactSize = true;
                    dev.WidthMax = Math.Max(dev.WidthMax, c.LogicalMax);
                }
                else if (c.UsagePage == 0x0D && c.UsageMin == 0x49 && c.LogicalMax > 0)
                {
                    dev.HasContactSize = true;
                    dev.HeightMax = Math.Max(dev.HeightMax, c.LogicalMax);
                }
            }

            if (dev.PhysicalWidthMm > 5 && dev.PhysicalHeightMm > 5)
            {
                dev.PhysicalAspect = dev.PhysicalWidthMm / dev.PhysicalHeightMm;
            }
            else if (physSpanX > 0 && physSpanY > 0 && unitsX == unitsY && expX == expY)
            {
                dev.PhysicalAspect = physSpanX / (double)physSpanY;
            }

            for (int i = 0; i < xLc.Count; i++)
                if (yLc.Contains(xLc[i]) && xLc[i] > 0) dev.ContactLcs.Add(xLc[i]);

            if (dev.ContactLcs.Count == 0) { dev.Release(); return null; }
            return dev;
        }
    }
}
