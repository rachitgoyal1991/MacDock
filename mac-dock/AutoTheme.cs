// "Switch automatically" (Settings > Appearance): light by day and dark by night, by the sun or at two fixed times. Off by default.
// Windows is switched once for each day or night, so a switch made by hand lasts until the next change.
// Settings (dock.txt): theme-auto (sun | times), theme-auto-light and theme-auto-dark (HH:mm), theme-auto-last (the last one applied).

using System;
using System.Globalization;
using System.Threading;

namespace MacDock
{
    static class AutoTheme
    {
        public static readonly string[] Names = { "Off", "Sunset to sunrise", "Custom times" };
        const string ModeKey = "theme-auto";
        internal const string LastKey = "theme-auto-last", LightKey = "theme-auto-light", DarkKey = "theme-auto-dark";

        // 0 off, 1 sunset to sunrise, 2 custom times
        public static int Mode { get { string v = SetCfg.Get(ModeKey); return v == "sun" ? 1 : v == "times" ? 2 : 0; } }
        public static TimeSpan LightAt { get { return ParseTime(SetCfg.Get(LightKey)) ?? new TimeSpan(7, 0, 0); } }
        public static TimeSpan DarkAt { get { return ParseTime(SetCfg.Get(DarkKey)) ?? new TimeSpan(19, 0, 0); } }

        // "19:00", "7:30 pm" and "7 pm"; null for anything else.
        internal static TimeSpan? ParseTime(string text)
        {
            DateTime t;
            foreach (CultureInfo c in new[] { CultureInfo.InvariantCulture, CultureInfo.CurrentCulture })
                if (DateTime.TryParseExact((text ?? "").Trim(), new[] { "H:mm", "h:mm tt", "h:mmtt", "h tt", "htt" }, c, DateTimeStyles.None, out t)) return t.TimeOfDay;
            return null;
        }

        // As saved and shown: the same in every region, or a time saved as "19.00" could not be read in another one.
        internal static string TimeText(TimeSpan t) { return t.ToString(@"hh\:mm", CultureInfo.InvariantCulture); }

        // ---- what it should be now ----

        // The day or night we are in and when it began.
        internal struct Span { public bool Dark; public DateTime Since; }

        internal static Span ByTimes(DateTime now, TimeSpan light, TimeSpan dark)
        {
            var best = new Span { Since = DateTime.MinValue };
            for (int d = -1; d <= 0; d++) { Take(ref best, now, now.Date.AddDays(d) + light, false); Take(ref best, now, now.Date.AddDays(d) + dark, true); }
            return best;
        }

        // Since is UTC. The days on either side count too: a place far from Greenwich has its sunset on another UTC date.
        internal static Span BySun(DateTime utc, WpSun.Place at)
        {
            var best = new Span { Since = DateTime.MinValue };
            for (int d = -2; d <= 1; d++)
            {
                DateTime rise, noon, set;
                WpSun.Times(utc.Date.AddDays(d), at, out rise, out noon, out set);
                double day = (set - rise).TotalMinutes;
                if (day > 2) Take(ref best, utc, rise, false);          // not in a polar night
                if (day < 24 * 60 - 2) Take(ref best, utc, set, true);  // not under the midnight sun
            }
            return best;
        }

        static void Take(ref Span best, DateTime now, DateTime at, bool dark) { if (at <= now && at >= best.Since) best = new Span { Dark = dark, Since = at }; }

        // Names one day or night. Not the exact time: that moves when the city or the time zone does.
        internal static string Id(bool dark, DateTime sinceLocal) { return sinceLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + (dark ? " dark" : " light"); }

        // ---- applying it ----

        static int busy;
        static volatile string applied; // as theme-auto-last, for when dock.txt can't be saved: a switch by hand must never be undone each minute

        // At start, on wake and once a minute. Any thread; the work is done on a worker.
        public static void Check()
        {
            if (Mode == 0 || Interlocked.Exchange(ref busy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Apply(); }
                catch (Exception ex) { Program.Log(ex); }
                finally { busy = 0; }
            });
        }

        static void Apply()
        {
            int mode = Mode;
            if (mode == 0) return;
            TimeSpan light = LightAt, dark = DarkAt;
            if (mode == 2 && light == dark) return;
            Span now = mode == 1 ? BySun(DateTime.UtcNow, WpSun.Current(Wallpapers.City)) : ByTimes(DateTime.Now, light, dark);
            string id = Id(now.Dark, mode == 1 ? now.Since.ToLocalTime() : now.Since);
            if (id == applied || id == SetCfg.Get(LastKey)) return;
            // Not in the middle of a film, a game or a recording: the next minute asks again.
            if (Fullscreen.Active || Fullscreen.OverDock || Fullscreen.Exclusive() || ScreenCapture.Recording || ScreenCapture.Selecting) return;
            applied = id;
            SetCfg.Set(LastKey, id, true);
            if (DarkMode.IsOn() == now.Dark) return;
            Program.Log("Appearance switched automatically: " + id);
            DarkMode.Set(now.Dark);
            if (SetUi.ThemeSetting() == "system") SettingsForm.ReapplyTheme();
        }

        // From Settings. MacDock's own windows follow Windows from here on, or they would keep the old look.
        public static void SetMode(int mode)
        {
            SetCfg.Set(ModeKey, mode == 1 ? "sun" : mode == 2 ? "times" : null, true);
            if (mode != 0) SetCfg.Set("theme", "system", false);
            Changed();
        }

        // The mode, a time or the city is another one: apply it now, whatever was applied before.
        public static void Changed()
        {
            applied = null;
            SetCfg.Set(LastKey, null, true);
            Check();
        }
    }
}
