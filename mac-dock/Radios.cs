// Airplane mode for Control Center and Settings: turns Wi-Fi and Bluetooth off together, and afterwards turns on only the
// ones that were on. Which those are is kept in dock.txt (airplane-restore), so a restart in between changes nothing.

using System;
using System.Collections.Generic;
using System.Threading;

namespace MacDock
{
    static class Radios
    {
        const string Key = "airplane-restore";
        public const string Refused = " Windows refused the change. It may need administrator rights, or a policy or hardware switch is blocking it.";

        // The radios that are on, as saved; null when none is.
        internal static string Saved(bool? wifi, bool? bt)
        {
            var on = new List<string>();
            if (wifi == true) on.Add("WiFi");
            if (bt == true) on.Add("Bluetooth");
            return on.Count == 0 ? null : string.Join(",", on.ToArray());
        }

        // The radios to turn on when airplane mode ends: the saved ones. All of them when nothing useful is saved (both were
        // turned off by hand), or the switch would do nothing.
        internal static List<string> ToTurnOn(string saved, bool? wifi, bool? bt)
        {
            var all = new List<string>();
            if (wifi == false) all.Add("WiFi");
            if (bt == false) all.Add("Bluetooth");
            List<string> kept = all.FindAll(k => Array.IndexOf((saved ?? "").Split(','), k) >= 0);
            return kept.Count == 0 && wifi != true && bt != true ? all : kept;
        }

        // Call off the UI thread. False: Windows refused at least one radio.
        public static bool SetAirplane(bool on)
        {
            bool? wifi = DeviceFeed.RadioOn("WiFi"), bt = DeviceFeed.RadioOn("Bluetooth");
            string saved = on ? Saved(wifi, bt) : SetCfg.Get(Key); // read before the first radio comes on, which forgets it
            if (on && saved == null) return true; // both are off already
            if (on) SetCfg.Set(Key, saved, false);
            bool ok = true;
            foreach (string kind in on ? new List<string>(saved.Split(',')) : ToTurnOn(saved, wifi, bt)) ok &= Set(kind, !on);
            return ok;
        }

        // Switches one radio and waits a moment until Windows reports the new state. Call off the UI thread.
        public static bool Set(string kind, bool on)
        {
            if (!DeviceFeed.SetRadio(kind, on)) return false;
            for (int i = 0; i < 12 && DeviceFeed.RadioOn(kind) != on; i++) Thread.Sleep(250);
            return true;
        }

        // A radio was turned on, so airplane mode is over and what it saved is out of date.
        public static void Forget() { if (SetCfg.Get(Key) != null) SetCfg.Set(Key, null, false); }
    }
}
