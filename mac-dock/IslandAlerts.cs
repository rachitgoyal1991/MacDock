// The one place that announces due reminders, calendar alerts and timers that ended while MacDock was closed. It runs
// whether the Island is on or off: the Island shows them as pop-ups, and with the Island off a banner at the top right does.
// One at a time; an alert counts as given only once it is shown.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        const double BannerSeconds = 7; // a banner stays for six
        const int MostBanners = 3;      // more overdue reminders than this share one banner
        System.Windows.Forms.Timer alertTimer;
        DateTime bannerUntil, lastEventCheck;
        bool eventWaiting;
        readonly Queue<DateTime> rang = new Queue<DateTime>(); // timers that ended with the Island off: they made their sound, the banner is still to come

        void StartAlerts()
        {
            alertTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            alertTimer.Tick += (s, e) => CheckAlerts();
            alertTimer.Start();
        }

        void CheckAlerts()
        {
            if (closing) return;
            DeskArt.TimerCheck(); // also rings a timer that no widget or Island is watching
            CheckExtraTimers();
            if (Enabled) rang.Clear(); // no old pop-ups when the Island is turned on again
            else
            {
                if (Tm.Finished) { Tm.Finished = false; rang.Enqueue(DateTime.Now); }
                for (; extraDone.Count > 0; extraDone.Dequeue()) rang.Enqueue(DateTime.Now);
            }
            TimerStore.Flush(false);
            CheckReminders();
            CheckEventAlerts();
            CheckLateTimers();
        }

        // With the Island on, alerts wait while it is busy or out of sight; a banner waits for Do Not Disturb, full screen
        // and the banner before it.
        internal static bool MayAlert(bool allowed, bool island, bool ready, bool quiet, bool bannerUp)
        {
            return allowed && (island ? ready : !quiet && !bannerUp);
        }

        bool CanAlert()
        {
            bool ready = Visible && mode != Mode.Panel && mode != Mode.Notif && mode != Mode.Toast && !IslandEntry.IsOpen && !IslandSheet.IsOpen;
            return MayAlert(IslandRules.Allows("reminder"), Enabled, ready, !Enabled && (Fullscreen.Active || DoNotDisturb.IsOn()), DateTime.Now < bannerUntil);
        }

        // "icon" and "open" belong to the banner: the app it comes from (null: MacDock's logo).
        void Announce(string title, string sub, Color color, double seconds, Action click, Func<int, Bitmap> icon, Action open)
        {
            if (Enabled) { ShowToast(title.Length > 22 ? title.Substring(0, 21) + "…" : title, sub, color, 5, -1, seconds, null, click); return; }
            bannerUntil = DateTime.Now.AddSeconds(BannerSeconds);
            using (Bitmap b = icon == null ? null : icon(96)) UpdateToast.Mirror(new NotificationInfo { Title = title, Body = sub }, b, open);
        }

        internal static List<IslandNote> DueReminders(List<IslandNote> open, DateTime now)
        {
            return open.FindAll(n => !n.Alerted && n.Due != DateTime.MinValue && n.Due <= now);
        }

        void CheckReminders()
        {
            if (!IslandNotes.On) return;
            List<IslandNote> due = DueReminders(IslandNotes.Items, DateTime.Now);
            if (due.Count == 0 || !CanAlert()) return;
            bool together = !Enabled && due.Count > MostBanners;
            foreach (IslandNote n in together ? due : due.GetRange(0, 1)) n.Alerted = true;
            IslandNotes.Save();
            AlertSounds.Reminder();
            if (together) Announce(due.Count + " reminders are due", "Open Reminders to see them.", SysBlue, 6, null, RemindersApp.AppIcon, RemindersApp.OpenWindow);
            else Announce(due[0].Text, Enabled ? TimeText.Of(due[0].Due, "h:mm tt") : due[0].When, SysBlue, 6, () => ExpandCard("reminders"), RemindersApp.AppIcon, RemindersApp.OpenWindow);
        }

        void CheckEventAlerts()
        {
            DateTime now = DateTime.Now, start;
            if (!eventWaiting && Math.Abs((now - lastEventCheck).TotalSeconds) < 15) return;
            lastEventCheck = now;
            LocalEvent ev = LocalEvents.NextDue(now, out start);
            eventWaiting = ev != null;
            if (ev == null || !CanAlert()) return;
            LocalEvents.Announced(ev.Id, start);
            AlertSounds.Reminder();
            Announce(string.IsNullOrEmpty(ev.Title) ? "Event" : ev.Title, ev.AllDay ? start.ToString("ddd d MMM") : TimeText.Of(start, start.Date == DateTime.Today ? "h:mm tt" : "ddd h:mm tt"), LocalEvents.Colours[Math.Abs(ev.Colour) % LocalEvents.Colours.Length], 12, null, CalendarApp.AppIcon, CalendarApp.OpenWindow);
        }

        void CheckLateTimers()
        {
            if (TimerStore.Late.Count + rang.Count == 0 || !CanAlert()) return;
            bool late = rang.Count == 0;
            DateTime at = late ? TimerStore.Late.Dequeue() : rang.Dequeue();
            if (late) AlertSounds.Timer();
            Announce("Timer ended", "at " + TimeText.Of(at, "h:mm tt"), SysOrange, 8, null, null, () => { });
        }
    }
}
