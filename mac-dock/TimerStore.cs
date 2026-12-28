// Keeps the timer, the stopwatch, the extra timers and a snoozed alarm through a restart (timers.json in the data folder).
// Times are saved as UTC clock times, so they run on while MacDock is closed. Written only after a change.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace MacDock
{
    static class TimerStore
    {
        public sealed class SavedClock { public double Length, Held; public long Since; public bool Running, Done; public List<double> Laps; }
        public sealed class SavedExtra { public long End; public int Minutes; }
        public sealed class Saved { public SavedClock Timer, Watch; public bool ShowWatch; public List<SavedExtra> Extras; public long SnoozeAt; public string SnoozeText; }

        static string FilePath { get { return Path.Combine(AppPaths.DataDir, "timers.json"); } }
        static bool loaded, dirty;
        static string pending;
        static readonly object gate = new object();

        // The snoozed alarm (local time; MinValue: none).
        public static DateTime SnoozeAt { get; private set; }
        public static string SnoozeText { get; private set; }
        public static void Snooze(DateTime at, string text) { SnoozeAt = at; SnoozeText = text; Changed(); }

        // When timers ran out while MacDock was closed (local time), until they have been announced.
        public static readonly Queue<DateTime> Late = new Queue<DateTime>();

        // Something that came due less than an hour ago still rings; after a night with the PC off nothing does.
        public static bool Recent(DateTime due, DateTime now) { return now - due < TimeSpan.FromHours(1); }

        // UI thread. Nothing is written before Load, so test and benchmark runs leave the file alone.
        public static void Changed() { if (loaded) dirty = true; }

        // Called every second; one click changes a timer several times, which makes one write. "wait": MacDock is closing.
        public static void Flush(bool wait)
        {
            if (dirty) { dirty = false; Interlocked.Exchange(ref pending, ToJson(Snapshot())); if (!wait) ThreadPool.QueueUserWorkItem(_ => Write()); }
            if (wait) Write();
        }

        static void Write()
        {
            lock (gate)
            {
                string json = Interlocked.Exchange(ref pending, null);
                if (json == null) return;
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDir);
                    string f = FilePath;
                    File.WriteAllText(f + ".tmp", json, Encoding.UTF8);
                    if (File.Exists(f)) File.Replace(f + ".tmp", f, null); else File.Move(f + ".tmp", f);
                }
                catch (Exception e) { Program.Log("Timers: " + e.Message); }
            }
        }

        // Once, at startup, before anything looks at a timer.
        public static void Load()
        {
            if (loaded) return;
            Saved s = null;
            try
            {
                if (File.Exists(FilePath)) s = Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                if (s != null) Restore(s, DateTime.UtcNow);
            }
            catch (Exception e) { Program.Log("Timers: " + e.Message); }
            loaded = true;
            if (s != null) Changed(); // what ended meanwhile must not ring again after the next restart
        }

        static void Restore(Saved s, DateTime now)
        {
            DateTime? ended = Restore(s.Timer, DeskArt.SharedTimer, now);
            if (ended != null && Recent(ended.Value, now)) Late.Enqueue(ended.Value.ToLocalTime());
            Restore(s.Watch, DeskArt.SharedWatch, now);
            DeskArt.ShowWatch = s.ShowWatch;
            foreach (SavedExtra x in s.Extras ?? new List<SavedExtra>())
            {
                var end = new DateTime(x.End, DateTimeKind.Utc);
                if (end > now) IslandForm.extraTimers.Add(new IslandForm.ExtraTimer { End = end.ToLocalTime(), Minutes = x.Minutes });
                else if (Recent(end, now)) Late.Enqueue(end.ToLocalTime());
            }
            var snooze = new DateTime(s.SnoozeAt, DateTimeKind.Utc);
            if (Recent(snooze, now)) { SnoozeAt = snooze.ToLocalTime(); SnoozeText = s.SnoozeText ?? "Alarm"; }
        }

        // Puts a clock back. Returns when it ran out while MacDock was closed, else null.
        internal static DateTime? Restore(SavedClock s, DeskArt.TimerState t, DateTime now)
        {
            if (s == null) return null;
            if (s.Length > 0) t.Length = s.Length;
            t.Held = Math.Max(0, s.Held); t.Done = s.Done;
            t.Laps.Clear();
            if (s.Laps != null) t.Laps.AddRange(s.Laps);
            if (!s.Running) return null;
            var since = new DateTime(s.Since, DateTimeKind.Utc);
            if (since > now) since = now; // the PC's clock was set back
            DateTime end = since.AddSeconds(t.Length - t.Held);
            if (!t.Watch && end <= now) { t.Held = t.Length; t.Done = true; return end; }
            t.Since = since; t.Running = true;
            return null;
        }

        internal static SavedClock Keep(DeskArt.TimerState t)
        {
            return new SavedClock { Length = t.Length, Held = t.Held, Since = t.Since.Ticks, Running = t.Running, Done = t.Done, Laps = new List<double>(t.Laps) };
        }

        static Saved Snapshot()
        {
            return new Saved
            {
                Timer = Keep(DeskArt.SharedTimer), Watch = Keep(DeskArt.SharedWatch), ShowWatch = DeskArt.ShowWatch,
                Extras = IslandForm.extraTimers.ConvertAll(x => new SavedExtra { End = x.End.ToUniversalTime().Ticks, Minutes = x.Minutes }),
                SnoozeAt = SnoozeAt == DateTime.MinValue ? 0 : SnoozeAt.ToUniversalTime().Ticks, SnoozeText = SnoozeText
            };
        }

        internal static string ToJson(Saved s) { return new JavaScriptSerializer().Serialize(s); }
        internal static Saved Parse(string json) { return new JavaScriptSerializer().Deserialize<Saved>(json); }
    }
}
