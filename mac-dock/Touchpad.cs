// Reads a Windows Precision Touchpad's raw HID reports (every finger's position) on a background thread and hands
// complete frames to GestureRecognizer. Raw input only: no keyboard or mouse hooks, and other apps still get the touchpad.
//
// Windows also reacts to 3- and 4-finger gestures unless they are set to "Nothing" in
// Settings > Bluetooth & devices > Touchpad; MacDock never changes those settings.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    sealed class TouchpadReader : NativeWindow
    {
        const int WM_INPUT = 0xFF;
        const uint RID_INPUT = 0x10000003, RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICEINFO = 0x2000000b;
        const uint RIDEV_INPUTSINK = 0x100;
        const uint RIM_TYPEHID = 2;
        const uint HIDP_STATUS_SUCCESS = 0x110000;
        const ushort PageDigitizer = 0x0D, PageDesktop = 0x01;
        const ushort UsageTouchPad = 0x05, UsageContactCount = 0x54, UsageContactId = 0x51, UsageTipSwitch = 0x42;
        const ushort UsageX = 0x30, UsageY = 0x31;
        const ushort PageButton = 0x09;

        [StructLayout(LayoutKind.Sequential)]
        struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

        [StructLayout(LayoutKind.Sequential)]
        struct RAWINPUTHEADER { public uint Type, Size; public IntPtr Device; public IntPtr WParam; }

        [StructLayout(LayoutKind.Sequential)]
        struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
            public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_VALUE_CAPS
        {
            public ushort UsagePage;
            public byte ReportID, IsAlias;
            public ushort BitField, LinkCollection, LinkUsage, LinkUsagePage;
            public byte IsRange, IsStringRange, IsDesignatorRange, IsAbsolute, HasNull, Reserved;
            public ushort BitSize, ReportCount;
            public ushort Reserved2a, Reserved2b, Reserved2c, Reserved2d, Reserved2e;
            public uint UnitsExp, Units;
            public int LogicalMin, LogicalMax, PhysicalMin, PhysicalMax;
            public ushort UsageMin, UsageMax, StringMin, StringMax, DesignatorMin, DesignatorMax, DataIndexMin, DataIndexMax;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll")]
        static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
        [DllImport("user32.dll")]
        static extern uint GetRawInputDeviceList([In, Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);
        [DllImport("hid.dll")]
        static extern int HidP_GetCaps(IntPtr preparsed, out HIDP_CAPS caps);
        [DllImport("hid.dll")]
        static extern int HidP_GetValueCaps(int reportType, [Out] HIDP_VALUE_CAPS[] caps, ref ushort length, IntPtr preparsed);
        [DllImport("hid.dll")]
        static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint value, IntPtr preparsed, byte[] report, uint reportLength);
        [DllImport("hid.dll")]
        static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, [Out] ushort[] usages, ref uint length, IntPtr preparsed, byte[] report, uint reportLength);

        sealed class Pad
        {
            public bool IsTouchpad;
            public IntPtr Preparsed;
            public List<ushort> Fingers = new List<ushort>(); // link collection of each finger slot
            public int XMin, XMax = 1, YMin, YMax = 1;
            public double Aspect = 1.5; // width over height, from the physical size
            public int Pending;         // contacts still to come for this frame
            public readonly List<Finger> Frame = new List<Finger>();
        }

        readonly Dictionary<IntPtr, Pad> pads = new Dictionary<IntPtr, Pad>();
        readonly GestureRecognizer recognizer;
        readonly System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        readonly ThreeFingerDrag drag;
        readonly Action configure;
        System.Threading.Timer failsafe;

        // Starts the reader on its own thread. The recogniser's events arrive on that thread.
        public static void Start(GestureRecognizer recognizer, ThreeFingerDrag drag, Action configure)
        {
            var thread = new System.Threading.Thread(() =>
            {
                Perf.NameThread("Touchpad");
                try
                {
                    var reader = new TouchpadReader(recognizer, drag, configure);
                    // On the thread pool, so a stuck touchpad thread cannot keep the mouse button down.
                    reader.failsafe = new System.Threading.Timer(_ => { try { drag.Check(reader.watch.Elapsed.TotalSeconds); } catch (Exception ex) { Program.Log(ex); } }, null, 200, 200);
                    var idle = new Timer { Interval = 100 };
                    idle.Tick += (s, e) => { try { recognizer.Tick(reader.watch.Elapsed.TotalSeconds); } catch (Exception ex) { Program.Log(ex); } };
                    idle.Start();
                    Application.Run();
                }
                catch (Exception ex) { Program.Log(ex); }
            }) { IsBackground = true, Name = "Touchpad gestures" };
            thread.Priority = System.Threading.ThreadPriority.AboveNormal;
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
        }

        TouchpadReader(GestureRecognizer r, ThreeFingerDrag d, Action c)
        {
            recognizer = r; drag = d; configure = c;
            CreateHandle(new CreateParams { ClassName = "Message", Parent = (IntPtr)(-3) }); // message-only window
            var device = new RAWINPUTDEVICE { UsagePage = PageDigitizer, Usage = UsageTouchPad, Flags = RIDEV_INPUTSINK, Target = Handle };
            if (!RegisterRawInputDevices(new[] { device }, 1, (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICE))))
                Program.Log("Touchpad raw input registration failed, error " + Marshal.GetLastWin32Error());
        }

        // Whether Windows reports a precision touchpad (HID usage page 0x0D, usage 0x05).
        public static bool Present()
        {
            try
            {
                uint count = 0, each = (uint)Marshal.SizeOf(typeof(RAWINPUTDEVICELIST));
                GetRawInputDeviceList(null, ref count, each);
                var list = new RAWINPUTDEVICELIST[count];
                uint got = GetRawInputDeviceList(list, ref count, each);
                if (got == uint.MaxValue) return false;
                foreach (RAWINPUTDEVICELIST d in list.Take((int)got))
                {
                    if (d.Type != RIM_TYPEHID) continue;
                    uint size = 32;
                    IntPtr info = Marshal.AllocHGlobal(32);
                    try
                    {
                        // RID_DEVICE_INFO for HID: size, type, vendor, product, version, usage page, usage.
                        Marshal.WriteInt32(info, 32);
                        if (GetRawInputDeviceInfo(d.Device, RIDI_DEVICEINFO, info, ref size) != uint.MaxValue
                            && (ushort)Marshal.ReadInt16(info, 20) == PageDigitizer && (ushort)Marshal.ReadInt16(info, 22) == UsageTouchPad) return true;
                    }
                    finally { Marshal.FreeHGlobal(info); }
                }
            }
            catch (Exception ex) { Program.Log(ex); }
            return false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_INPUT)
            {
                try { HandleInput(m.LParam); }
                catch (Exception ex) { Program.Log(ex); }
            }
            base.WndProc(ref m);
        }

        // ---------- raw input ----------

        void HandleInput(IntPtr rawInput)
        {
            uint headerSize = (uint)Marshal.SizeOf(typeof(RAWINPUTHEADER));
            uint size = 0;
            GetRawInputData(rawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (size == 0) return;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (GetRawInputData(rawInput, RID_INPUT, buffer, ref size, headerSize) == uint.MaxValue) return;
                var header = (RAWINPUTHEADER)Marshal.PtrToStructure(buffer, typeof(RAWINPUTHEADER));
                if (header.Type != RIM_TYPEHID) return;

                int sizeHid = Marshal.ReadInt32(buffer, (int)headerSize);
                int count = Marshal.ReadInt32(buffer, (int)headerSize + 4);
                IntPtr data = IntPtr.Add(buffer, (int)headerSize + 8);

                Pad pad = GetPad(header.Device);
                if (pad == null || !pad.IsTouchpad || sizeHid <= 0) return;

                for (int i = 0; i < count; i++)
                {
                    var report = new byte[sizeHid];
                    Marshal.Copy(IntPtr.Add(data, i * sizeHid), report, 0, sizeHid);
                    ProcessReport(pad, report);
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        Pad GetPad(IntPtr device)
        {
            Pad pad;
            if (pads.TryGetValue(device, out pad)) return pad;

            pad = new Pad();
            pads[device] = pad;

            uint size = 0;
            GetRawInputDeviceInfo(device, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size);
            if (size == 0) return pad;

            pad.Preparsed = Marshal.AllocHGlobal((int)size);
            if (GetRawInputDeviceInfo(device, RIDI_PREPARSEDDATA, pad.Preparsed, ref size) == uint.MaxValue) return pad;

            HIDP_CAPS caps;
            if (HidP_GetCaps(pad.Preparsed, out caps) != (int)HIDP_STATUS_SUCCESS) return pad;
            if (caps.UsagePage != PageDigitizer || caps.Usage != UsageTouchPad) return pad;

            // Each finger slot is its own link collection holding X, Y, contact id and tip switch.
            ushort count = caps.NumberInputValueCaps;
            var valueCaps = new HIDP_VALUE_CAPS[count];
            if (HidP_GetValueCaps(0, valueCaps, ref count, pad.Preparsed) != (int)HIDP_STATUS_SUCCESS) return pad;

            double physW = 0, physH = 0;
            foreach (HIDP_VALUE_CAPS v in valueCaps.Take(count))
            {
                if (v.UsagePage != PageDesktop || v.IsRange != 0) continue;
                if (v.UsageMin == UsageX)
                {
                    if (!pad.Fingers.Contains(v.LinkCollection)) pad.Fingers.Add(v.LinkCollection);
                    pad.XMin = v.LogicalMin; pad.XMax = Math.Max(v.LogicalMax, v.LogicalMin + 1);
                    if (v.PhysicalMax > v.PhysicalMin) physW = v.PhysicalMax - v.PhysicalMin;
                }
                else if (v.UsageMin == UsageY)
                {
                    pad.YMin = v.LogicalMin; pad.YMax = Math.Max(v.LogicalMax, v.LogicalMin + 1);
                    if (v.PhysicalMax > v.PhysicalMin) physH = v.PhysicalMax - v.PhysicalMin;
                }
            }
            double aspect = physW > 0 && physH > 0 ? physW / physH : (pad.XMax - pad.XMin) / (double)(pad.YMax - pad.YMin);
            if (aspect > 0.8 && aspect < 3) pad.Aspect = aspect;

            pad.IsTouchpad = pad.Fingers.Count > 0;
            if (pad.IsTouchpad)
                Program.Log("Touchpad found: " + pad.Fingers.Count + " finger slots per report, aspect " + pad.Aspect.ToString("0.00"));
            return pad;
        }

        void ProcessReport(Pad pad, byte[] report)
        {
            // A frame may span several reports: only its first carries the contact count (hybrid mode).
            uint reported;
            if (HidP_GetUsageValue(0, PageDigitizer, 0, UsageContactCount, out reported, pad.Preparsed, report, (uint)report.Length) != (int)HIDP_STATUS_SUCCESS) return;
            if (reported > 0) { pad.Pending = (int)Math.Min(reported, 10u); pad.Frame.Clear(); }
            else if (pad.Pending <= 0) return;

            foreach (ushort link in pad.Fingers)
            {
                if (pad.Pending <= 0) break;
                pad.Pending--;
                uint rawX, rawY, id;
                if (HidP_GetUsageValue(0, PageDesktop, link, UsageX, out rawX, pad.Preparsed, report, (uint)report.Length) != (int)HIDP_STATUS_SUCCESS) continue;
                if (HidP_GetUsageValue(0, PageDesktop, link, UsageY, out rawY, pad.Preparsed, report, (uint)report.Length) != (int)HIDP_STATUS_SUCCESS) continue;
                if (HidP_GetUsageValue(0, PageDigitizer, link, UsageContactId, out id, pad.Preparsed, report, (uint)report.Length) != (int)HIDP_STATUS_SUCCESS) id = link;

                // A finger slot that isn't touching reports its tip switch as released.
                var pressed = new ushort[8];
                uint pressedCount = (uint)pressed.Length;
                bool tip = HidP_GetUsages(0, PageDigitizer, link, pressed, ref pressedCount, pad.Preparsed, report, (uint)report.Length) == (int)HIDP_STATUS_SUCCESS
                    && pressed.Take((int)pressedCount).Contains(UsageTipSwitch);

                if (tip)
                    pad.Frame.Add(new Finger((int)id,
                        (rawX - pad.XMin) / (double)(pad.XMax - pad.XMin) * pad.Aspect,
                        (rawY - pad.YMin) / (double)(pad.YMax - pad.YMin)));
            }

            if (pad.Pending > 0) return;
            configure();
            var buttons = new ushort[8];
            uint held = (uint)buttons.Length;
            bool clicked = HidP_GetUsages(0, PageButton, 0, buttons, ref held, pad.Preparsed, report, (uint)report.Length) == (int)HIDP_STATUS_SUCCESS && held > 0;
            if (clicked) { drag.Release(); recognizer.Spoil(); }
            else if (drag.Enabled) drag.Frame(pad.Frame, watch.Elapsed.TotalSeconds);
            if (drag.Dragging) recognizer.Spoil(); // a drag held down is never a tap
            recognizer.Frame(pad.Frame, pad.Aspect, watch.Elapsed.TotalSeconds);
        }
    }
}
