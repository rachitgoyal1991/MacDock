// macOS-style menu bar status glyphs (battery, Wi-Fi/VPN/airplane, volume, Bluetooth). All are drawn about 13 px tall,
// centred on the clock text's centre line (y = 14.5), white unless the colour means a state.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MacDock
{
    sealed partial class TopBar
    {
        static readonly Color Ink = Color.FromArgb(240, 255, 255, 255), InkFaint = Color.FromArgb(75, 255, 255, 255);
        static readonly Color StateGreen = Color.FromArgb(50, 215, 75), StateYellow = Color.FromArgb(255, 214, 10),
            StateRed = Color.FromArgb(255, 69, 58), StateOrange = Color.FromArgb(255, 159, 10);
        const float MidY = 14.5f;

        internal static bool BatteryPercentShown { get { return SetCfg.GetBool("battery-percent", true); } set { SetCfg.SetBool("battery-percent", value); } }

        // ---------- link state, polled off the UI thread ----------

        static volatile int wifiBars = 3;            // 1..3 arcs by signal strength
        static volatile bool vpnOn, airplaneOn;
        int linkPolling;

        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int version, IntPtr reserved, out int negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr handle, ref Guid adapter, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr type);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

        // Signal strength in dBm (not behind Windows' location permission, unlike the network list). 0 = unknown.
        static int WifiRssi()
        {
            IntPtr h, list; int version;
            if (WlanOpenHandle(2, IntPtr.Zero, out version, out h) != 0) return 0;
            try
            {
                if (WlanEnumInterfaces(h, IntPtr.Zero, out list) != 0) return 0;
                try
                {
                    int n = Marshal.ReadInt32(list);
                    for (int i = 0; i < n; i++)
                    {
                        Guid id = (Guid)Marshal.PtrToStructure(IntPtr.Add(list, 8 + i * 532), typeof(Guid));
                        int size; IntPtr data;
                        if (WlanQueryInterface(h, ref id, 0x10000102, IntPtr.Zero, out size, out data, IntPtr.Zero) != 0) continue;
                        int rssi = Marshal.ReadInt32(data);
                        WlanFreeMemory(data);
                        if (rssi < 0) return rssi;
                    }
                    return 0;
                }
                finally { WlanFreeMemory(list); }
            }
            finally { WlanCloseHandle(h, IntPtr.Zero); }
        }

        static readonly Regex VpnAdapter = new Regex(@"vpn|wireguard|wintun|tap-windows|tailscale|nordlynx|anyconnect|fortinet|cloudflare warp", RegexOptions.IgnoreCase);

        void PollLinks()
        {
            if (System.Threading.Interlocked.Exchange(ref linkPolling, 1) == 1) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    bool vpn = false;
                    foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                        if (n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                            && (n.NetworkInterfaceType == NetworkInterfaceType.Ppp || VpnAdapter.IsMatch(n.Name + " " + n.Description))) vpn = true;
                    vpnOn = vpn;
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\RadioManagement\SystemRadioState"))
                        airplaneOn = k != null && Equals(k.GetValue(""), 1);
                    int rssi = WifiRssi();
                    wifiBars = rssi == 0 || rssi >= -60 ? 3 : rssi >= -72 ? 2 : 1;
                }
                catch (Exception e) { Program.Log(e); }
                finally { linkPolling = 0; }
            });
        }

        // Everything these glyphs show beyond what the bar's redraw key already has.
        static string StatusKey()
        {
            return string.Join(",", SystemInfo.Saver, wifiBars, vpnOn, airplaneOn, mutedNow, BatteryPercentShown);
        }

        // ---------- glyphs ----------

        // 25 px wide: body, terminal, level fill, and a bolt (charging) or plug (on the adapter) over it.
        static void DrawBattery(Graphics g, float x)
        {
            int pct = SystemInfo.BatteryPercent;
            Color state = SystemInfo.Charging ? StateGreen : SystemInfo.Saver ? StateYellow : pct <= 20 ? StateRed : Ink;
            const float y = MidY - 6f;

            using (var pen = new Pen(Color.FromArgb(140, 255, 255, 255), 1f))
            using (GraphicsPath body = Layered.RoundedRect(new RectangleF(x, y, 22, 12), 3.5f))
            using (var fill = new SolidBrush(state))
            using (var tip = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
            {
                g.DrawPath(pen, body);
                float w = Math.Max(2f, 18f * pct / 100f);
                using (GraphicsPath inner = Layered.RoundedRect(new RectangleF(x + 2, y + 2, w, 8), Math.Min(2f, w / 2)))
                    g.FillPath(fill, inner);
                g.FillPie(tip, x + 21.5f, y + 3.5f, 4, 5, -90, 180);

                if (!SystemInfo.Charging && !SystemInfo.OnAc) return;
                using (var mark = new GraphicsPath(FillMode.Winding))
                {
                    float cx = x + 11, cy = MidY;
                    if (SystemInfo.Charging)
                        mark.AddPolygon(new[] { new PointF(cx + 1.8f, cy - 8), new PointF(cx - 4, cy + 1), new PointF(cx - .6f, cy + 1), new PointF(cx - 1.8f, cy + 8), new PointF(cx + 4, cy - 1), new PointF(cx + .6f, cy - 1) });
                    else
                    {
                        mark.AddRectangle(new RectangleF(cx - 2.8f, cy - 7, 1.6f, 4));
                        mark.AddRectangle(new RectangleF(cx + 1.2f, cy - 7, 1.6f, 4));
                        mark.AddRectangle(new RectangleF(cx - 4.2f, cy - 3.5f, 8.4f, 3f));
                        mark.AddPie(cx - 4.2f, cy - 4.5f, 8.4f, 8.4f, 0, 180);
                        mark.AddRectangle(new RectangleF(cx - 1f, cy + 3, 2f, 4.5f));
                    }
                    // A bar-coloured gap keeps the mark readable on a fill of the same colour.
                    using (var halo = new Pen(Color.FromArgb(255, 40, 48, 62), 2.6f) { LineJoin = LineJoin.Round }) g.DrawPath(halo, mark);
                    g.FillPath(fill, mark);
                }
            }
        }

        // 18 px wide: speaker with 0-3 waves by level (unused ones faint), or red with a slash when muted.
        static void DrawVolume(Graphics g, float x)
        {
            bool muted = Audio.Muted;
            Color c = muted ? Color.FromArgb(255, 105, 97) : Ink;
            const float cy = MidY;
            if (muted) x += 2;
            using (var b = new SolidBrush(c))
                g.FillPolygon(b, new[] { new PointF(x, cy - 2.5f), new PointF(x + 2.8f, cy - 2.5f), new PointF(x + 6.5f, cy - 6), new PointF(x + 6.5f, cy + 6), new PointF(x + 2.8f, cy + 2.5f), new PointF(x, cy + 2.5f) });
            if (muted)
            {
                using (var gap = new Pen(Color.FromArgb(255, 40, 48, 62), 3.6f))
                using (var pen = new Pen(c, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLine(gap, x - 1, cy - 6, x + 10, cy + 6);
                    g.DrawLine(pen, x - 1, cy - 6, x + 10, cy + 6);
                }
                return;
            }
            int waves = volumePercent <= 0 ? 0 : volumePercent <= 33 ? 1 : volumePercent <= 66 ? 2 : 3;
            for (int i = 0; i < 3; i++)
            {
                float r = 3.2f + i * 3.1f;
                using (var pen = new Pen(i < waves ? Ink : InkFaint, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, x + 7 - r, cy - r, r * 2, r * 2, -44, 88);
            }
        }

        // Bluetooth rune, always white: two dots while a device is connected, dimmed and slashed when off.
        static void DrawBluetooth(Graphics g, float x)
        {
            string glyph = BtState == 0 ? "bluetooth-off" : BtState == 2 ? "bluetooth-connected" : "bluetooth";
            CcGlyphs.Draw(g, glyph, x + 6, MidY, 0.68f, Ink);
        }

        // 18 px wide: Wi-Fi arcs by signal, a wired-network screen, or the airplane in airplane mode.
        static void DrawNetwork(Graphics g, float x)
        {
            if (airplaneOn && SystemInfo.Net == NetKind.None) { CcGlyphs.Draw(g, "airplane", x + 9, MidY, 0.7f, StateOrange); return; }
            if (SystemInfo.Net == NetKind.Ethernet)
            {
                using (var pen = new Pen(Ink, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawRectangle(pen, x + 3, MidY - 5.5f, 12, 8);
                    g.DrawLine(pen, x + 9, MidY + 2.5f, x + 9, MidY + 5.5f);
                    g.DrawLine(pen, x + 5, MidY + 5.5f, x + 13, MidY + 5.5f);
                }
                return;
            }
            bool off = SystemInfo.Net == NetKind.None;
            int bars = off ? 0 : wifiBars;
            float cx = x + 9, bottom = MidY + 6;
            using (var dot = new SolidBrush(off ? InkFaint : Ink))
                g.FillPie(dot, cx - 4.4f, bottom - 4.4f, 8.8f, 8.8f, 225, 90);
            for (int i = 1; i < 3; i++)
            {
                float r = 4.4f + i * 3.5f;
                using (var pen = new Pen(i < bars ? Ink : InkFaint, 2.1f))
                    g.DrawArc(pen, cx - r, bottom - r, r * 2, r * 2, 225, 90);
            }
            if (off)
                using (var pen = new Pen(Ink, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(pen, cx - 6, MidY - 6, cx + 6, MidY + 6);
        }

        // Blue "VPN" capsule, 25 px wide, shown beside the network icon while a VPN adapter is up.
        void DrawVpn(Graphics g, float x)
        {
            using (GraphicsPath pill = Layered.RoundedRect(new RectangleF(x, MidY - 6.5f, 25, 13), 4))
            using (var blue = new SolidBrush(Color.FromArgb(10, 132, 255)))
            using (var centre = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.FillPath(blue, pill);
                g.DrawStringAA("VPN", badgeFont, Brushes.White, new RectangleF(x - 2, MidY - 6.5f, 29, 13.5f), centre);
            }
        }
    }

    // Time until full, from the battery driver (Windows' power status only estimates time remaining on battery).
    static class BatteryTimes
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SystemBatteryState
        {
            public byte AcOnLine, BatteryPresent, Charging, Discharging, Spare1, Spare2, Spare3, Tag;
            public uint MaxCapacity, RemainingCapacity;
            public int Rate;
            public uint EstimatedTime, Alert1, Alert2;
        }

        [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level, IntPtr input, int inputSize, out SystemBatteryState output, int outputSize);

        public static int SecondsToFull()
        {
            SystemBatteryState s;
            if (CallNtPowerInformation(5, IntPtr.Zero, 0, out s, Marshal.SizeOf(typeof(SystemBatteryState))) != 0) return -1;
            if (s.Charging == 0 || s.Rate <= 0 || s.MaxCapacity <= s.RemainingCapacity) return -1;
            return (int)((s.MaxCapacity - s.RemainingCapacity) * 3600L / s.Rate);
        }
    }
}
