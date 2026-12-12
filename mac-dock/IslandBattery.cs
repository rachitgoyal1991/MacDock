// Device batteries: the level Windows records for Bluetooth devices (headsets, phones, LE mice and keyboards).
// Devices on a USB radio dongle, and ones that don't report a level to Windows, can't be shown.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace MacDock
{
    sealed class DeviceBattery
    {
        public string Name;
        public int Percent;
    }

    static class BatteryWatch
    {
        public static volatile DeviceBattery[] Devices = new DeviceBattery[0];
        public static volatile bool Wanted; // the panel opened: refresh sooner
        static DateTime last = DateTime.MinValue;

        [StructLayout(LayoutKind.Sequential)]
        struct PropKey { public Guid Id; public uint Pid; }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int len, string filter, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, char[] buffer, int len, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out int node, string id, int flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_PropertyW(int node, ref PropKey key, out uint type, byte[] buffer, ref int size, int flags);

        static byte[] Prop(int node, string id, uint pid)
        {
            var key = new PropKey { Id = new Guid(id), Pid = pid };
            var buf = new byte[512];
            int size = buf.Length;
            uint type;
            if (CM_Get_DevNode_PropertyW(node, ref key, out type, buf, ref size, 0) != 0 || size <= 0) return null;
            Array.Resize(ref buf, size);
            return buf;
        }

        public static void Poll()
        {
            double age = (DateTime.Now - last).TotalSeconds;
            if (age < 60 && !(Wanted && age > 15)) return;
            last = DateTime.Now;
            Wanted = false;

            var paired = new Dictionary<string, BtDevice>(StringComparer.OrdinalIgnoreCase);
            foreach (BtDevice d in BtClassic.Paired()) paired[d.Address.ToString("X12")] = d;

            var found = new Dictionary<string, DeviceBattery>(StringComparer.OrdinalIgnoreCase);
            foreach (string filter in new[] { "BTHENUM", "BTHLE", "BTHLEDEVICE" })
            {
                int len;
                if (CM_Get_Device_ID_List_SizeW(out len, filter, 1) != 0 || len <= 1) continue;
                var buffer = new char[len];
                if (CM_Get_Device_ID_ListW(filter, buffer, len, 1) != 0) continue;
                foreach (string id in new string(buffer).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int node;
                    if (CM_Locate_DevNodeW(out node, id, 0) != 0) continue; // present devices only
                    byte[] level = Prop(node, "104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);
                    if (level == null || level[0] > 100) continue;
                    MatchCollection m = Regex.Matches(id.ToUpperInvariant(), @"(?<![0-9A-F])[0-9A-F]{12}(?![0-9A-F])");
                    string address = m.Count > 0 ? m[m.Count - 1].Value : id;
                    BtDevice bt;
                    bool classic = filter == "BTHENUM";
                    if (paired.TryGetValue(address, out bt) && classic) { if (!bt.Connected) continue; }
                    else
                    {
                        // Low Energy devices: PnP knows whether they are connected; the classic list does not.
                        byte[] connected = Prop(node, "83DA6326-97A6-4088-9453-A1923F573B29", 15);
                        if (connected != null && connected[0] == 0) continue;
                    }
                    string name = bt != null ? bt.Name : null;
                    if (name == null)
                    {
                        byte[] n = Prop(node, "B725F130-47EF-101A-A5F1-02608C9EEBAC", 10);
                        if (n == null) continue;
                        name = Encoding.Unicode.GetString(n).TrimEnd('\0');
                    }
                    found[address] = new DeviceBattery { Name = Typography.Safe(name.Trim()), Percent = level[0] };
                }
            }
            var list = new List<DeviceBattery>(found.Values);
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            Devices = list.ToArray();
        }

        public static string Glyph(string name)
        {
            string n = name.ToLowerInvariant();
            if (Regex.IsMatch(n, "mouse|swarm|mx master|trackpad")) return "mouse";
            if (Regex.IsMatch(n, "keyboard|keychron|keys")) return "keyboard";
            if (Regex.IsMatch(n, "phone|galaxy [sam]|pixel|redmi|realme|oneplus|poco|vivo|oppo|iqoo|moto")) return "iphone";
            return "headphones";
        }
    }

    sealed partial class IslandForm
    {
        int BatteryHeight { get { return Math.Max(1, (Math.Min(4, BatteryWatch.Devices.Length) + 1) / 2) * (int)(30 * Ds) + 2; } }

        void DrawBatteries(Graphics g, RectangleF pill, float y, Brush white, Brush gray, int alpha)
        {
            var fmt = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            DeviceBattery[] list = BatteryWatch.Devices;
            float h = (int)(30 * Ds), w = (pill.Width - 28) / 2f;
            if (list.Length == 0)
            {
                g.DrawStringAA("No device is reporting a battery level", nameFont, gray, new RectangleF(pill.Left + 22, pill.Top + y, pill.Width - 44, h), fmt);
                return;
            }
            for (int i = 0; i < list.Length && i < 4; i++)
            {
                DeviceBattery d = list[i];
                var r = new RectangleF(pill.Left + 12 + (i % 2) * (w + 4), pill.Top + y + (i / 2) * h, w, h - 4);
                using (var path = Layered.RoundedRect(r, r.Height / 2f))
                using (var fb = new SolidBrush(A(IslandTheme.InkA(28), alpha)))
                    g.FillPath(fb, path);
                float s = r.Height - 6, cy = r.Top + r.Height / 2f;
                Color c = d.Percent <= 20 ? Color.FromArgb(255, 69, 58) : Color.FromArgb(48, 209, 88);
                HubArt.Ring(g, new RectangleF(r.Left + 4, r.Top + 3, s, s), 2.2f, c, d.Percent / 100.0, alpha);
                IslandSharp.Hub(g, BatteryWatch.Glyph(d.Name), r.Left + 4 + s / 2f, cy, s / 30f, A(IslandTheme.Ink, alpha));
                float tx = r.Left + s + 11, pw = 36 * Ds;
                g.DrawStringAA(d.Name, Typography.FontFor(nameFont, d.Name), white, new RectangleF(tx, r.Top, r.Right - pw - 8 - tx, r.Height), fmt);
                g.DrawStringAA(d.Percent + "%", nameFont, gray, new RectangleF(r.Right - pw - 8, r.Top, pw, r.Height), new StringFormat(fmt) { Alignment = StringAlignment.Far });
            }
        }
    }
}
