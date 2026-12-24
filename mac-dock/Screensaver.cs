// Screensaver, dock side: settings, idle detection (GetLastInputInfo polled once a second, no hooks) and starting
// "MacDock.exe --screensaver". The drawing (ScreensaverShow.cs) runs in that second process, so WPF and video decoding
// never load into the dock, their memory is freed on exit, and a failure there cannot take the dock with it.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    static partial class Saver
    {
        public const string Arg = "--screensaver";
        public static readonly string[] Styles = { "drift", "arabesque", "clock", "photos", "video", "wallpaper" };
        public static readonly string[] StyleNames = { "Drift", "Arabesque", "Clock", "Photos", "My video", "Wallpaper" };

        public static bool Enabled { get { return SetCfg.GetBool("screensaver", false); } }
        public static bool AllScreens { get { return SetCfg.GetBool("screensaver-all-screens", true); } }
        public static string Style { get { string s = SetCfg.Get("screensaver-style"); return Array.IndexOf(Styles, s) < 0 ? Styles[0] : s; } }
        public static string PhotoFolder { get { return SetCfg.Get("screensaver-photos"); } }
        public static string VideoPath { get { return SetCfg.Get("screensaver-video"); } }
        public static bool StandBy { get { return SetCfg.GetBool("screensaver-standby", false); } }
        public static bool StandByWeather { get { return SetCfg.GetBool("standby-weather", false); } }
        public static string StandByFace { get { return SetCfg.Get("standby-face") ?? "digital"; } }
        public static string StandByColour { get { return SetCfg.Get("standby-colour") ?? "white"; } }
        public static string StandByNight { get { return SetCfg.Get("standby-night") ?? "auto"; } }
        public static int Minutes { get { int m; return int.TryParse(SetCfg.Get("screensaver-delay"), out m) && m > 0 ? m : 5; } }

        [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level, IntPtr inBuffer, int inSize, out uint state, int outSize);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

        static uint LastInputTick()
        {
            var i = new LastInput { Size = 8 };
            return GetLastInputInfo(ref i) ? i.Time : unchecked((uint)Environment.TickCount);
        }

        static Process child;
        static Timer idleTimer;
        static bool locked;
        static uint handled; // last-input tick of the idle spell already served: one start per spell
        static string skipped;
        static int testSeconds; // "@screensaver-idle:20" in click.trigger: one idle start after that delay, no settings touched

        static bool Running { get { try { return child != null && !child.HasExited; } catch { return false; } } }

        public static void Start()
        {
            if (idleTimer != null) return;
            idleTimer = new Timer { Interval = 1000 };
            idleTimer.Tick += (s, e) => { try { Tick(); } catch (Exception ex) { Program.Log(ex); } };
            idleTimer.Start();
            Microsoft.Win32.SystemEvents.SessionSwitch += (s, e) =>
            {
                if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) locked = lockSeen = true;
                else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock) locked = false;
            };
        }

        static void Tick()
        {
            SyncLockScreen();
            if (!(Enabled || StandBy || testSeconds > 0) || locked || Running) return;
            uint last = LastInputTick();
            if (last == handled || unchecked((uint)Environment.TickCount - last) < (testSeconds > 0 ? (uint)testSeconds * 1000u : (uint)Minutes * 60000u)) return;
            string why = Busy();
            if (why != null)
            {
                if (why != skipped) Program.Log("SAVER waiting: " + why);
                skipped = why;
                return;
            }
            skipped = null;
            handled = last;
            Program.Log("SAVER idle start" + (testSeconds > 0 ? " (test delay)" : ""));
            testSeconds = 0;
            Launch(StandBy ? " style=standby" : "");
        }

        // Reasons not to cover the screen although nobody is typing: video, a call or presentation, "Keep awake".
        static string Busy()
        {
            if (ScreenCapture.Recording) return "screen recording";
            Fullscreen.Update();
            if (Fullscreen.Active) return "a full screen app";
            int q;
            if (SHQueryUserNotificationState(out q) == 0 && (q == 3 || q == 4)) return "full screen game or presentation";
            uint state;
            if (CallNtPowerInformation(16, IntPtr.Zero, 0, out state, 4) == 0 && (state & 2) != 0) return "an app is keeping the display on";
            return null;
        }

        public static void StartNow() { Launch(StandBy ? " style=standby" : ""); } // a hot corner
        public static void Preview() { Launch(" preview"); }
        public static void PreviewTransition() { Launch(" preview style=wallpaper"); }
        public static void PreviewStandBy() { Launch(" preview style=standby"); }

        // Test hook in click.trigger: "@screensaver" or "@screensaver:clock" (does not change settings).
        public static void Trigger(string want)
        {
            if (want.StartsWith("@screensaver-idle:")) { int.TryParse(want.Substring(18), out testSeconds); handled = 0; Program.Log("SAVER idle test armed: " + testSeconds + " s"); return; }
            int at = want.IndexOf(':');
            Launch(at < 0 ? " preview" : " preview style=" + want.Substring(at + 1).Trim());
        }

        static void Launch(string extra)
        {
            if (Running) return;
            try
            {
                child = Process.Start(new ProcessStartInfo(Application.ExecutablePath, Arg + extra + VideoPlace()) { UseShellExecute = false });
                if (child != null) AllowSetForegroundWindow(child.Id);
                Program.Log("SAVER start" + extra);
            }
            catch (Exception ex) { Program.Log(ex); }
        }
    }
}
