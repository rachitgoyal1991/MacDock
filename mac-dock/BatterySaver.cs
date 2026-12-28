// Battery Saver through the public power-plan API (no helper processes). Windows has no direct on/off call: setting the
// "turn on at" level to 100% engages it whenever the PC runs on battery; the earlier level is restored to turn it off.
// Where Windows refuses, or the saver stays on, Settings > System > Power & battery opens instead.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacDock
{
    static class BatterySaver
    {
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, uint value);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        public static bool Live { get { return SetSys.BatterySaverOn(); } }
        // Switched on here (or in Settings): running now, or set to run as soon as the PC is unplugged.
        public static bool IsOn { get { return Live || SetSys.BatterySaverLevel() >= 100; } }

        static bool Write(int percent)
        {
            IntPtr p;
            if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0 || p == IntPtr.Zero) return false;
            try
            {
                Guid scheme = (Guid)Marshal.PtrToStructure(p, typeof(Guid));
                Guid sub = new Guid("de830923-a562-41af-a086-e3a2c6bad2da"), threshold = new Guid("e69653ca-cf7f-4f05-aa73-cb833fa90ad4");
                return PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref sub, ref threshold, (uint)percent) == 0 && PowerSetActiveScheme(IntPtr.Zero, ref scheme) == 0;
            }
            finally { LocalFree(p); }
        }

        public static void OpenSettings()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:batterysaver") { UseShellExecute = true }); }
            catch (Exception e) { Program.Log("Battery Saver settings: " + e.Message); }
        }

        // Call off the UI thread. False: Windows would not do it and Settings was opened.
        public static bool Set(bool on)
        {
            try
            {
                int level = SetSys.BatterySaverLevel();
                if (level >= 0)
                {
                    if (on && level < 100) SetCfg.Set("saver-level", level.ToString(), false);
                    int back;
                    if (!int.TryParse(SetCfg.Get("saver-level"), out back) || back < 0 || back >= 100) back = 20;
                    if (Write(on ? 100 : back))
                    {
                        if (on) return true;
                        Thread.Sleep(1500);
                        if (SetSys.BatterySaverLevel() >= 100) return true; // switched on again meanwhile
                        if (!Live) return true; // still running: it was switched on by hand, which only Windows can undo
                    }
                }
            }
            catch (Exception e) { Program.Log("Battery Saver: " + e.Message); }
            OpenSettings();
            return false;
        }
    }
}
