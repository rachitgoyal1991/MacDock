// External storage pop-up (USB sticks, external HDD/SSD, SD cards, disk images): name, letter, space ring,
// Open and Eject on connect; "Safe to remove" or "Disconnected unexpectedly" on removal. Setting: island-pop-drive.
// A 2 s scan of the drive letters is the source of truth (it covers late mounts and never doubles up); the volume
// broadcast only makes it run sooner.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacDock
{
    sealed class StorageDrive
    {
        public char Letter;
        public string Name;
        public long Free, Total;
        public bool Optical;                // disc or disk image
        public bool External;
        public volatile bool Watched;       // Windows will ask us before a safe removal
        public DateTime SafeAt = DateTime.MinValue;
        public IntPtr Handle, Cookie;       // UI thread only
        public string Root { get { return Letter + ":\\"; } }
        public string Title { get { return Name + " (" + Letter + ":)"; } }
    }

    static class StorageInfo
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFileW(string name, int access, int share, IntPtr security, int creation, int flags, IntPtr template);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool DeviceIoControl(IntPtr h, int code, byte[] input, int inSize, byte[] output, int outSize, out int returned, IntPtr overlapped);

        // Bus types 1394, USB, SD, MMC and file-backed virtual disks, or anything with removable media.
        static bool OnExternalBus(char letter)
        {
            IntPtr h = CreateFileW(@"\\.\" + letter + ":", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h == new IntPtr(-1)) return false;
            try
            {
                var data = new byte[64];
                int n;
                if (!DeviceIoControl(h, 0x002D1400, new byte[12], 12, data, data.Length, out n, IntPtr.Zero) || n < 32) return false;
                int bus = BitConverter.ToInt32(data, 28);
                return data[10] != 0 || bus == 4 || bus == 7 || bus == 12 || bus == 13 || bus == 15;
            }
            finally { CloseHandle(h); }
        }

        // Null while the drive has no readable volume yet (still mounting, or an empty card reader).
        public static StorageDrive Read(DriveInfo d)
        {
            try
            {
                if (!d.IsReady) return null;
                char letter = char.ToUpperInvariant(d.Name[0]);
                bool optical = d.DriveType == DriveType.CDRom;
                string label = d.VolumeLabel;
                return new StorageDrive
                {
                    Letter = letter,
                    Name = !string.IsNullOrEmpty(label) ? label : optical ? "Disc" : "USB drive",
                    Free = d.TotalFreeSpace,
                    Total = d.TotalSize,
                    Optical = optical,
                    External = optical || d.DriveType == DriveType.Removable || OnExternalBus(letter)
                };
            }
            catch { return null; }
        }

        public static string Size(long bytes)
        {
            string[] u = { "bytes", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int i = 0;
            while (v >= 1000 && i < u.Length - 1) { v /= 1024; i++; }
            return v.ToString(v >= 100 || i == 0 ? "0" : "0.#") + " " + u[i];
        }
    }

    sealed partial class IslandForm
    {
        const int ToastDrive = 43;
        readonly Dictionary<char, StorageDrive> drives = new Dictionary<char, StorageDrive>();
        volatile bool drivesDirty;
        bool drivesSeen;
        DateTime drivesAt = DateTime.MinValue, driveAt = DateTime.MinValue;
        StorageDrive popDrive;
        bool popDriveGone;
        Action popDriveEject, popDriveOpen;

        int ToastWidth { get { return toastKind == ToastShot ? ShotPopW : toastKind == ToastBtPair ? BtPairWidth : toastKind == ToastDrive ? 420 : toastKind == ToastDisplays ? 360 : 320; } }
        int ToastHeight { get { return toastKind == ToastShot ? ShotPopH : toastKind == ToastBtPair ? BtPairHeight : toastKind == ToastDrive ? 64 : toastKind == ToastDisplays ? DisplayPopHeight : 48; } }

        // ---------- detection (hub thread) ----------

        void CheckDrives()
        {
            if (!drivesDirty && (DateTime.Now - drivesAt).TotalSeconds < 2) return;
            drivesDirty = false;
            drivesAt = DateTime.Now;
            var present = new HashSet<char>();
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                DriveType type = d.DriveType;
                if (type != DriveType.Removable && type != DriveType.Fixed && type != DriveType.CDRom) continue;
                char letter = char.ToUpperInvariant(d.Name[0]);
                StorageDrive known;
                if (drives.TryGetValue(letter, out known))
                {
                    // A card or disc can leave while its letter stays. Fixed disks are not touched again.
                    if (type == DriveType.Fixed || d.IsReady) present.Add(letter);
                    continue;
                }
                StorageDrive s = StorageInfo.Read(d);
                if (s == null) continue; // not mounted yet: the next scan tries again
                drives[letter] = s;
                present.Add(letter);
                if (!s.External) continue;
                if (drivesSeen) Program.Log("Storage connected: " + s.Title + ", " + StorageInfo.Size(s.Free) + " free of " + StorageInfo.Size(s.Total));
                bool announce = drivesSeen;
                OnUi(delegate
                {
                    WatchRemoval(s);
                    if (announce) ShowDrive(s, false);
                });
            }
            foreach (char letter in new List<char>(drives.Keys))
            {
                if (present.Contains(letter)) continue;
                StorageDrive s = drives[letter];
                drives.Remove(letter);
                if (!s.External) continue;
                OnUi(delegate
                {
                    Release(s);
                    Program.Log("Storage removed: " + s.Title + ", " + RemovalText(s));
                    ShowDrive(s, true);
                });
            }
            drivesSeen = true;
        }

        static string RemovalText(StorageDrive s)
        {
            if ((DateTime.Now - s.SafeAt).TotalSeconds < 60) return "Safe to remove";
            if (s.Optical) return "Ejected";
            return s.Watched ? "Disconnected unexpectedly" : "Disconnected";
        }

        // ---------- safe removal (UI thread) ----------

        // Holding a handle with a notification makes Windows ask before it removes the drive; we let go at once.
        void WatchRemoval(StorageDrive s)
        {
            if (deviceWindow == null || s.Handle != IntPtr.Zero) return;
            IntPtr h = StorageInfo.CreateFileW(s.Root, 0x80, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
            if (h == new IntPtr(-1)) return;
            IntPtr cookie = deviceWindow.Watch(h);
            if (cookie == IntPtr.Zero) { StorageInfo.CloseHandle(h); return; }
            s.Handle = h; s.Cookie = cookie; s.Watched = true;
            deviceWindow.Watching[h] = s;
        }

        void Release(StorageDrive s)
        {
            if (s.Handle == IntPtr.Zero) return;
            if (deviceWindow != null) { deviceWindow.Unwatch(s.Cookie); deviceWindow.Watching.Remove(s.Handle); }
            StorageInfo.CloseHandle(s.Handle);
            s.Handle = s.Cookie = IntPtr.Zero;
        }

        // what: 0x8001 may it be removed, 0x8002 removal refused, 0x8006 volume being locked (Explorer's Eject).
        void OnDriveHandle(int what, StorageDrive s)
        {
            Program.Log("Storage event " + what.ToString("X") + " for " + s.Title);
            if (what == 0x8001 || what == 0x8006) { s.SafeAt = DateTime.Now; Release(s); }
            else if (what == 0x8002) { s.SafeAt = DateTime.MinValue; Release(s); WatchRemoval(s); }
        }

        // ---------- actions ----------

        void OpenDrive(StorageDrive s)
        {
            try { Process.Start("explorer.exe", s.Root); }
            catch (Exception e) { Program.Log("Open drive: " + e.Message); }
        }

        // The same Eject as in File Explorer's right-click menu.
        void EjectDrive(StorageDrive s)
        {
            Release(s);
            s.SafeAt = DateTime.Now;
            var t = new Thread(delegate ()
            {
                try
                {
                    Type type = Type.GetTypeFromProgID("Shell.Application");
                    object shell = Activator.CreateInstance(type);
                    object computer = type.InvokeMember("NameSpace", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { 17 });
                    object item = computer.GetType().InvokeMember("ParseName", System.Reflection.BindingFlags.InvokeMethod, null, computer, new object[] { s.Root });
                    item.GetType().InvokeMember("InvokeVerb", System.Reflection.BindingFlags.InvokeMethod, null, item, new object[] { "Eject" });
                }
                catch (Exception e) { Program.Log("Eject " + s.Letter + ": " + e.Message); }
                Thread.CurrentThread.Join(8000); // keeps the apartment alive while the shell works
                bool still;
                try { still = new DriveInfo(s.Root).IsReady; } catch { still = false; }
                if (!still) return;
                Program.Log("Storage eject failed: " + s.Title);
                s.SafeAt = DateTime.MinValue;
                OnUi(delegate { WatchRemoval(s); });
                MorePop(s.Title, "Still in use", "eject", PopOrange, 4);
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        // ---------- pop-up ----------

        void ShowDrive(StorageDrive s, bool gone)
        {
            driveAt = DateTime.Now;
            if (!MorePopCfg.On("drive") || !Enabled || mode == Mode.Notif) return;
            if (mode == Mode.Panel) mode = Mode.Idle; // plugging a drive in is worth closing the panel for
            popDrive = s;
            popDriveGone = gone;
            popDriveOpen = delegate { OpenDrive(s); };
            popDriveEject = delegate { EjectDrive(s); };
            ShowToast(s.Title, "", gone ? PopGrey : PopBlue, ToastDrive, -1, gone ? 4 : 8, "externaldrive", gone ? null : popDriveOpen);
            Program.Log("Storage pop-up " + (gone ? "removed " : "connected ") + s.Letter + ": mode " + mode);
        }

        void DrawDrivePop(Graphics g, RectangleF pill, int alpha)
        {
            StorageDrive s = popDrive;
            if (s == null) return;
            const float d = 40;
            float left = pill.Left + 12, cy = pill.Top + pill.Height / 2f, right = pill.Right - 14;
            // Ring: the used share of the drive.
            float used = s.Total > 0 ? (float)((s.Total - s.Free) / (double)s.Total) : 0;
            var ring = new RectangleF(left + 2, cy - d / 2 + 2, d - 4, d - 4);
            using (var track = new Pen(A(IslandTheme.Button, alpha), 3.6f)) g.DrawEllipse(track, ring);
            if (!popDriveGone && used > 0.005f)
                using (var arc = new Pen(A(used > 0.9f ? IslandTheme.Badge : IslandTheme.Accent, alpha), 3.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(arc, ring, -90, 360 * Math.Min(1, used));
            IslandSharp.Cc(g, popDriveGone ? "eject" : "externaldrive", left + d / 2, cy, 0.8f, A(IslandTheme.Ink, alpha));

            if (!popDriveGone)
            {
                right = DrivePill(g, right, cy, "Eject", false, alpha, popDriveEject) - 6;
                right = DrivePill(g, right, cy, "Open", true, alpha, popDriveOpen) - 10;
            }
            float x = left + d + IslandTheme.PopGap;
            string detail = popDriveGone ? RemovalText(s) : StorageInfo.Size(s.Free) + " free of " + StorageInfo.Size(s.Total);
            Color detailColor = popDriveGone && detail == "Disconnected unexpectedly" ? Color.FromArgb(255, 159, 10) : IslandTheme.TextSecondary;
            // Two lines as one block, centred on the ring.
            float a = PopCap(g, boldFont), b = PopCap(g, nameFont), top = cy - (a + IslandTheme.PopLineGap + b) / 2;
            float first = (float)Math.Round(top + a), second = (float)Math.Round(first + IslandTheme.PopLineGap + b);
            using (var title = new SolidBrush(A(IslandTheme.TextPrimary, alpha)))
            using (var sub = new SolidBrush(A(detailColor, alpha)))
            {
                PopLine(g, Typography.Safe(s.Title), boldFont, title, x, right - x, first);
                PopLine(g, detail, nameFont, sub, x, right - x, second);
            }
        }

        // A capsule button ending at "right"; returns its left edge.
        float DrivePill(Graphics g, float right, float cy, string text, bool primary, int alpha, Action click)
        {
            var r = new Rectangle((int)(right - 56), (int)(cy - 14), 56, 28);
            hits.Add(new Hit { Rect = r, Click = click });
            using (var path = Layered.RoundedRect(r, 14))
            using (var fill = new SolidBrush(A(primary ? IslandTheme.Accent : IslandTheme.Button, alpha)))
                g.FillPath(fill, path);
            using (var ink = new SolidBrush(A(IslandTheme.Ink, alpha)))
                PopLine(g, text, nameFont, ink, r.Left, r.Width, (float)Math.Round(cy + PopCap(g, nameFont) / 2), StringAlignment.Center);
            return r.Left;
        }
    }
}
