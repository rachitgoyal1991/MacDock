// Cheap system readings for the top bar and island, plus the background feed for notifications and media.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacDock
{
    enum NetKind { None, Wifi, Ethernet }

    static class SystemInfo
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public int BatteryLifeTime, BatteryFullLifeTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

        public static bool HasBattery;
        public static int BatteryPercent;
        public static bool OnAc;
        public static bool Charging;
        public static bool Saver;               // Windows battery saver is on
        public static int BatterySecondsLeft = -1; // -1 when Windows can't estimate it
        public static int Cpu;
        public static int Ram;
        public static NetKind Net;
        public static int DiskPct;              // system drive used %
        public static long NetDownBps, NetUpBps; // bytes/s over all up interfaces
        public static int TempC = -1;            // -1 = not exposed by this PC
        static long lastRx, lastTx, lastNetTick;
        static int tempTick;
        public static string Weather = "";       // e.g. "24°C Delhi"; empty until fetched

        static long lastIdle, lastKernel, lastUser;

        // Battery, CPU and memory: a few cheap kernel calls.
        // The same, on a worker: the three calls took ~1.4 ms together (the battery status asks the battery driver), on the
        // UI thread twice a second. Callers that draw from the fields on a later tick use this; the panels that need the
        // values right now call UpdateFast. One at a time.
        static int fastBusy;
        public static void UpdateFastSoon()
        {
            if (Interlocked.Exchange(ref fastBusy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Perf.Bg("sysinfo.fast", UpdateFast); }
                catch (Exception ex) { Program.Log(ex); }
                finally { fastBusy = 0; }
            });
        }

        static readonly object fastGate = new object(); // the CPU sample keeps the last totals: one caller at a time

        public static void UpdateFast()
        {
            lock (fastGate) UpdateFast0();
        }

        static void UpdateFast0()
        {
            SYSTEM_POWER_STATUS p;
            if (GetSystemPowerStatus(out p))
            {
                HasBattery = (p.BatteryFlag & 128) == 0 && p.BatteryLifePercent <= 100;
                BatteryPercent = p.BatteryLifePercent <= 100 ? p.BatteryLifePercent : 0;
                OnAc = p.ACLineStatus == 1;
                Charging = (p.BatteryFlag & 8) != 0;
                Saver = p.SystemStatusFlag == 1;
                BatterySecondsLeft = p.BatteryLifeTime;
            }

            long idle, kernel, user;
            if (GetSystemTimes(out idle, out kernel, out user))
            {
                long dIdle = idle - lastIdle, dKernel = kernel - lastKernel, dUser = user - lastUser;
                long total = dKernel + dUser; // kernel time already includes idle time
                if (lastKernel != 0 && total > 0) Cpu = (int)Math.Max(0, Math.Min(100, 100 - dIdle * 100 / total));
                lastIdle = idle; lastKernel = kernel; lastUser = user;
            }

            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (GlobalMemoryStatusEx(ref mem)) Ram = (int)mem.dwMemoryLoad;
        }

        // The slow samples (adapter list, network counters, disk) on a worker, one at a time. Listing the adapters takes
        // 50-300 ms on PCs with many virtual adapters (39 here: ~280 ms), which froze the bar every 5 s on the UI thread.
        // The bar repaints from the fields on its next tick. A connection-kind check that can't run now waits for the next call.
        static int slowBusy;
        static volatile bool netDue;
        public static void PollSlow(bool connection, bool disk, bool net, bool temp)
        {
            if (connection) netDue = true;
            if (!netDue && !disk && !net && !temp) return;
            if (Interlocked.Exchange(ref slowBusy, 1) == 1) return;
            bool kind = netDue; netDue = false;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    Perf.Bg("sysinfo", () =>
                    {
                        if (kind) UpdateNet();
                        if (disk || net || temp) UpdateExtra(disk, net, temp);
                    });
                }
                catch (Exception ex) { DockLog.Swallowed(ex); }
                finally { Interlocked.Exchange(ref slowBusy, 0); }
            });
        }

        // Disk usage, network speed and (when ACPI exposes it) temperature. Call through PollSlow: it is slow.
        static void UpdateExtra(bool disk, bool net, bool temp)
        {
            try
            {
                if (disk)
                {
                    var d = new System.IO.DriveInfo(System.IO.Path.GetPathRoot(Environment.SystemDirectory));
                    DiskPct = (int)Math.Round(100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize);
                }
                if (net)
                {
                    long rx, tx;
                    NetAdapters.Totals(null, out rx, out tx);
                    long now = Environment.TickCount;
                    if (lastNetTick != 0 && now > lastNetTick && rx >= lastRx)
                    {
                        long ms = now - lastNetTick;
                        NetDownBps = (rx - lastRx) * 1000 / ms; NetUpBps = Math.Max(0, (tx - lastTx) * 1000 / ms);
                    }
                    lastRx = rx; lastTx = tx; lastNetTick = now;
                }
                if (temp && ++tempTick % 10 == 1)
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try
                        {
                            using (var q = new System.Management.ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
                                foreach (System.Management.ManagementObject o in q.Get())
                                { TempC = (int)Math.Round(Convert.ToDouble(o["CurrentTemperature"]) / 10.0 - 273.15); break; }
                        }
                        catch { TempC = -1; }
                    });
            }
            catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
        }

        public static string Speed(long bps)
        {
            if (bps >= 1048576) return (bps / 1048576.0).ToString("0.0") + "MB/s";
            return (bps / 1024) + "KB/s";
        }

        // The menu bar readout: same city, unit and cache as the other weather views.
        public static void UpdateWeather()
        {
            if (!NetCfg.Weather) { Weather = NetCfg.Allowed ? "Weather off" : "Internet off"; return; }
            WeatherFeed.Ensure();
            var w = WeatherFeed.Current;
            Weather = w == null ? "" : w.Temp + (WeatherFeed.Fahrenheit ? "°F " : "°C ") + Typography.Safe(w.City);
        }

        // Which kind of connection is up. Slower, so called every few seconds.
        static void UpdateNet()
        {
            NetKind kind = NetKind.None;
            try
            {
                foreach (NetAdapters.Adapter a in NetAdapters.Up())
                {
                    if (a.Type == NetworkInterfaceType.Wireless80211) { kind = NetKind.Wifi; break; }
                    if (a.Type == NetworkInterfaceType.Ethernet && a.Gateway) kind = NetKind.Ethernet;
                }
            }
            catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            Net = kind;
        }
    }

    // Polls notifications and media on a worker thread and raises events on the UI thread.
    static class Feed
    {
        public static List<NotificationInfo> History = new List<NotificationInfo>();
        public static MediaInfo Media;
        public static int Unread;
        public static event Action<NotificationInfo> Arrived;
        public static event Action Changed;

        static SynchronizationContext ui;

        public static void Start()
        {
            ui = SynchronizationContext.Current;
            ThreadPool.QueueUserWorkItem(_ => { AppDirectory.Build(); MissionControl.Preload();
                DockForm d = DockForm.Instance; // icons built before the app list existed (Store apps) are rebuilt now
                try { if (d != null && d.IsHandleCreated) d.BeginInvoke((Action)d.RefreshIcons); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); } }); // friendly app names for notifications and search
            var thread = new Thread(Loop) { IsBackground = true, Name = "MacDock feed" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            PhoneLink.Apply(); // does nothing unless phone notifications are switched on
        }

        // Phone notifications (PhoneLink.cs) share this list; popup is the one that just arrived, if it should show.
        public static void PhoneChanged(NotificationInfo popup)
        {
            if (ui == null) return;
            ui.Post(_ =>
            {
                History = PhoneLink.Merge(History);
                if (popup != null) { Unread++; if (Arrived != null) Arrived(popup); }
                if (Changed != null) Changed();
            }, null);
        }

        public static void PhoneClear() { PhoneLink.ForgetAll(); PhoneChanged(null); }

        public static void ClearAll()
        {
            PhoneLink.ForgetAll();
            NotificationFeed.DismissAll(); // before the poll can re-read Windows' database and bring them back
            History = new List<NotificationInfo>();
            Unread = 0;
            ThreadPool.QueueUserWorkItem(_ => NotificationFeed.ClearAll());
            if (Changed != null) Changed();
        }

        // Dismisses one notification (swipe). Windows' own copy is left alone: its ids differ from the listener's.
        public static void Remove(NotificationInfo n)
        {
            if (n.Id < 0) PhoneLink.Forget(n.Id); // phone entries live in memory only
            else NotificationFeed.Dismiss(n.Id);
            var next = new List<NotificationInfo>(History);
            next.RemoveAll(x => x.Id == n.Id);
            History = next;
            if (Changed != null) Changed();
        }

        static void Loop()
        {
            Perf.NameThread("Feed");
            while (true)
            {
                List<NotificationInfo> added;
                List<NotificationInfo> all = NotificationFeed.Poll(out added);
                MediaInfo media = MediaFeed.Poll();

                // Only wake the UI thread when something actually changed.
                List<NotificationInfo> shown = History.Where(x => x.Id >= 0).ToList();
                bool changed = added.Count > 0
                    || all.Count != shown.Count
                    || (all.Count > 0 && shown.Count > 0 && all[0].Id != shown[0].Id)
                    || (media == null) != (Media == null)
                    || (media != null && Media != null && (media.Title != Media.Title || media.Playing != Media.Playing || media.Art != Media.Art));

                if (ui != null && changed)
                {
                    ui.Post(_ =>
                    {
                        History = PhoneLink.Merge(all.Where(x => !NotificationFeed.IsDismissed(x))); // a poll in flight may predate a dismissal
                        Media = media;
                        foreach (NotificationInfo n in added)
                        {
                            Unread++;
                            if (Arrived != null) Arrived(n);
                        }
                        if (Changed != null) Changed();
                    }, null);
                }
                Thread.Sleep(700); // each poll only compares file timestamps unless something changed
            }
        }
    }
}
