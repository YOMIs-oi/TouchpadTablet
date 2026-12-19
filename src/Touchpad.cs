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
    }

    internal class TouchFrame
    {
        public long Timestamp;
        public int Count;              // contacts reported by the device
        public int DownCount;          // contacts with tip switch pressed
        public readonly TouchContact[] Contacts = new TouchContact[10];
    }

    /// <summary>A Windows Precision Touchpad (HID collection: digitizer / touch pad).</summary>
    internal class TouchpadDevice
    {
        public string Name = "";
        public string Manufacturer = "";
        public string Path = "";
        public int MaxX = 1;
        public int MaxY = 1;
        public int ReportLength;
        public int ContactCountLc = -1;
        public readonly List<int> ContactLcs = new List<int>();
        public IntPtr PreparsedData = IntPtr.Zero;

        internal IntPtr Handle = IntPtr.Zero;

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

        private void OnRawInput(IntPtr hRawInput)
        {
            ReportCount++;
            uint size = 0;
            Native.GetRawInputData(hRawInput, 0x10000003, IntPtr.Zero, ref size, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTHEADER)));
            if (size == 0 || size > 1024) return;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (Native.GetRawInputData(hRawInput, 0x10000003, buffer, ref size, (uint)Marshal.SizeOf(typeof(Native.RAWINPUTHEADER))) != size) return;
                if (Marshal.ReadInt32(buffer, 0) != 2) return;  // RIM_TYPEHID

                int headerSize = Marshal.SizeOf(typeof(Native.RAWINPUTHEADER));
                int sizeHid = Marshal.ReadInt32(buffer, headerSize);
                int count = Marshal.ReadInt32(buffer, headerSize + 4);
                IntPtr data = (IntPtr)((long)buffer + headerSize + 8);
                int total = sizeHid * count;
                if (total <= 0 || total > 512) return;

                byte[] report = new byte[total];
                Marshal.Copy(data, report, 0, total);
                Decode(report);

                Action<TouchFrame> handler = FrameReceived;
                if (handler != null) handler(_frame);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        private void Decode(byte[] report)
        {
            TouchFrame f = _frame;
            f.Timestamp = DateTime.UtcNow.Ticks;
            f.Count = 0;
            f.DownCount = 0;

            // the frame object is reused: contacts left over from the previous
            // report would otherwise look like fingers that are still down
            for (int i = 0; i < f.Contacts.Length; i++)
            {
                f.Contacts[i].State = ContactState.None;
                f.Contacts[i].Id = 0;
                f.Contacts[i].X = 0;
                f.Contacts[i].Y = 0;
            }

            uint v;
            int reported = 0;
            if (_device.ContactCountLc >= 0 &&
                Native.HidP_GetUsageValue(0, 0x0D, (ushort)_device.ContactCountLc, 0x54, out v, _device.PreparsedData, report, (uint)report.Length) == Native.HIDP_STATUS_SUCCESS)
                reported = (int)v;
            f.Count = reported;

            int n = 0;
            for (int i = 0; i < _device.ContactLcs.Count; i++)
            {
                int lc = _device.ContactLcs[i];
                TouchContact c = new TouchContact();
                c.State = ContactState.None;

                uint x, y;
                if (Native.HidP_GetUsageValue(0, 0x01, (ushort)lc, 0x30, out x, _device.PreparsedData, report, (uint)report.Length) != Native.HIDP_STATUS_SUCCESS) continue;
                if (Native.HidP_GetUsageValue(0, 0x01, (ushort)lc, 0x31, out y, _device.PreparsedData, report, (uint)report.Length) != Native.HIDP_STATUS_SUCCESS) continue;

                bool tip = false, inRange = false;
                uint len = (uint)_usages.Length;
                if (Native.HidP_GetUsages(0, 0x0D, (ushort)lc, _usages, ref len, _device.PreparsedData, report, (uint)report.Length) == Native.HIDP_STATUS_SUCCESS)
                {
                    for (uint k = 0; k < len; k++)
                    {
                        if (_usages[k] == 0x42) tip = true;       // Tip Switch
                        else if (_usages[k] == 0x47) inRange = true; // In Range
                    }
                }
                if (!tip && !inRange) continue;

                uint id;
                if (Native.HidP_GetUsageValue(0, 0x0D, (ushort)lc, 0x51, out id, _device.PreparsedData, report, (uint)report.Length) != Native.HIDP_STATUS_SUCCESS) id = (uint)i;

                c.Id = (int)id;
                c.X = (int)x;
                c.Y = (int)y;
                c.State = tip ? ContactState.Down : ContactState.Hover;
                if (tip) f.DownCount++;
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

            // work out which link collections carry a contact, and the coordinate range
            ushort count = 0;
            Native.HidP_GetValueCaps(0, null, ref count, ppd);
            if (count == 0 || count > 1024) { dev.Release(); return null; }

            Native.HIDP_VALUE_CAPS[] valueCaps = new Native.HIDP_VALUE_CAPS[count];
            for (int i = 0; i < valueCaps.Length; i++) valueCaps[i].Reserved2 = new ushort[5];
            ushort len = count;
            if (Native.HidP_GetValueCaps(0, valueCaps, ref len, ppd) != Native.HIDP_STATUS_SUCCESS) { dev.Release(); return null; }

            List<int> xLc = new List<int>(), yLc = new List<int>();
            for (int i = 0; i < len; i++)
            {
                Native.HIDP_VALUE_CAPS c = valueCaps[i];
                if (c.UsagePage == 0x01 && c.UsageMin == 0x30) { xLc.Add(c.LinkCollection); dev.MaxX = Math.Max(1, c.LogicalMax); }
                if (c.UsagePage == 0x01 && c.UsageMin == 0x31) { yLc.Add(c.LinkCollection); dev.MaxY = Math.Max(1, c.LogicalMax); }
                if (c.UsagePage == 0x0D && c.UsageMin == 0x54) dev.ContactCountLc = c.LinkCollection;
            }
            for (int i = 0; i < xLc.Count; i++)
                if (yLc.Contains(xLc[i]) && xLc[i] > 0) dev.ContactLcs.Add(xLc[i]);

            if (dev.ContactLcs.Count == 0) { dev.Release(); return null; }
            return dev;
        }
    }
}
