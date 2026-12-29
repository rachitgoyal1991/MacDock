using System;
using System.Collections.Generic;
namespace MacDock.Tests
{
    static class Round1WidgetsTests
    {
        static readonly DateTime Noon = new DateTime(2026, 6, 10, 12, 0, 0);
        static readonly DateTime NoonUtc = new DateTime(2026, 6, 10, 12, 0, 0, DateTimeKind.Utc);

        static LocalEvent Event(DateTime start, double hours, int alert, int repeat = 0)
        {
            return new LocalEvent { Id = "e", Title = "E", Start = LocalEvents.Text(start), End = LocalEvents.Text(start.AddHours(hours)), Alert = alert, Repeat = repeat };
        }
        static bool Due(LocalEvent e, DateTime now) { DateTime s; return LocalEvents.FirstDue(new List<LocalEvent> { e }, now, out s) != null; }

        // ---------- 25: a removed sticky ----------

        [Test]
        public static void ARemovedStickyGoesToRecentlyDeleted()
        {
            string before = QuickNotes.Folder;
            using (var dir = new TempDir())
                try
                {
                    QuickNotes.Folder = dir.Path;
                    int trash = QuickNotes.Trash.Count, notes = QuickNotes.All.Count;
                    NoteItem current = QuickNotes.Current;
                    var sticky = new DeskItem { Type = "stickies" };
                    DeskArt.StickyStore(sticky, "2", "Milk\nEggs", "f", false);
                    Assert.True(DeskWidgets.KeepSticky(sticky), "text is kept");
                    Assert.Equal(trash + 1, QuickNotes.Trash.Count, "one more deleted note");
                    NoteItem kept = QuickNotes.Trash[trash];
                    Assert.Equal("Milk\r\nEggs", kept.Text, "with the notes' line ends");
                    Assert.Equal("f", kept.Format, "and its formatting");
                    Assert.Equal(notes, QuickNotes.All.Count, "no new note");
                    Assert.True(QuickNotes.Current == current, "the current note stays");
                    Assert.True(System.IO.File.ReadAllText(dir.File("quick-notes.json")).Contains("Eggs"), "saved");

                    DeskArt.StickyStore(sticky, "2", " \n ", "", false);
                    Assert.False(DeskWidgets.KeepSticky(sticky), "a blank one just goes");
                    Assert.False(DeskWidgets.KeepSticky(new DeskItem { Type = "clock", Data = "0|x" }), "not a sticky");
                    Assert.False(DeskWidgets.KeepSticky(new DeskItem { Type = "stickies" }), "never written in");
                    Assert.Equal(trash + 1, QuickNotes.Trash.Count, "nothing else was added");
                    QuickNotes.Purge(kept.Id);
                }
                finally { QuickNotes.Folder = before; }
        }

        // ---------- 26: alerts ----------

        [Test]
        public static void ALateAlertStaysUntilTheEventHasEnded()
        {
            LocalEvent e = Event(Noon.AddDays(1), 1, 1440);
            Assert.False(Due(e, Noon.AddMinutes(-1)), "not yet");
            Assert.True(Due(e, Noon), "on time");
            Assert.True(Due(e, Noon.AddHours(10)), "the PC was off, the event is still ahead");
            Assert.True(Due(e, Noon.AddDays(1).AddMinutes(30)), "still going on");
            Assert.False(Due(e, Noon.AddDays(1).AddHours(2)), "over");
            LocalEvent moment = Event(Noon, 0, 0);
            Assert.True(Due(moment, Noon.AddMinutes(50)), "an event without a length: within the hour");
            Assert.False(Due(moment, Noon.AddMinutes(70)), "then it is too late");
            Assert.False(Due(Event(Noon, 1, -1), Noon.AddMinutes(5)), "no alert set");
        }

        [Test]
        public static void EachOccurrenceAlertsOnce()
        {
            LocalEvent e = Event(Noon.AddDays(-30), 1, 15, 1);
            DateTime start;
            Assert.True(LocalEvents.FirstDue(new List<LocalEvent> { e }, Noon, out start) == e, "today's is due");
            Assert.Equal(Noon, start, "and it is today's");
            e.Alerted = LocalEvents.Text(start);
            Assert.False(Due(e, Noon.AddMinutes(1)), "announced");
            Assert.True(Due(e, Noon.AddDays(1).AddMinutes(-15)), "tomorrow's comes on its own");
        }

        [Test]
        public static void AnEventAddedAfterItsAlertTimeDoesNotRing()
        {
            LocalEvent e = Event(Noon.AddHours(3), 1, 1440);
            e.Alerted = LocalEvents.AlreadyPassed(e, Noon);
            Assert.False(Due(e, Noon), "its alert was yesterday");
            LocalEvent later = Event(Noon.AddHours(3), 1, 30);
            Assert.True(LocalEvents.AlreadyPassed(later, Noon) == null, "still to come");
            Assert.True(Due(later, Noon.AddHours(2.5)), "so it alerts");
            LocalEvent daily = Event(Noon.AddHours(-1), 0.5, 0, 1);
            daily.Alerted = LocalEvents.AlreadyPassed(daily, Noon);
            Assert.False(Due(daily, Noon), "today's is behind");
            Assert.True(Due(daily, Noon.AddHours(23)), "tomorrow's is not");
        }

        [Test]
        public static void EditingAnEventNeitherRepeatsNorDropsItsAlert()
        {
            // weekly, announced on Monday; made daily two days later, after that day's alert time
            LocalEvent old = Event(Noon.AddDays(-2), 1, 1440, 2), e = Event(Noon.AddDays(-2), 1, 1440, 1);
            old.Alerted = e.Alerted = old.Start;
            e.Alerted = LocalEvents.AlertedAfter(old, e, Noon.AddMinutes(30));
            Assert.False(Due(e, Noon.AddMinutes(30)), "a new repeat does not ring at once");
            Assert.True(Due(e, Noon.AddDays(1)), "the next one does");

            // renamed while its alert waits
            old = Event(Noon.AddHours(1), 1, 60); e = Event(Noon.AddHours(1), 1, 60);
            e.Alerted = LocalEvents.AlertedAfter(old, e, Noon.AddMinutes(1));
            Assert.True(Due(e, Noon.AddMinutes(1)), "the waiting alert is kept");

            // announced while the editor was open
            old = Event(Noon.AddDays(-1), 1, 0, 1); e = Event(Noon.AddDays(-1), 1, 0, 1);
            old.Alerted = LocalEvents.Text(Noon); e.Alerted = old.Start;
            e.Alerted = LocalEvents.AlertedAfter(old, e, Noon.AddMinutes(1));
            Assert.False(Due(e, Noon.AddMinutes(1)), "it does not ring twice");
        }

        [Test]
        public static void AlertsShowWithTheIslandOff()
        {
            Assert.True(IslandForm.MayAlert(true, false, false, false, false), "island off: a banner");
            Assert.False(IslandForm.MayAlert(true, false, false, true, false), "it waits for Do Not Disturb and full screen");
            Assert.False(IslandForm.MayAlert(true, false, false, false, true), "one banner at a time");
            Assert.True(IslandForm.MayAlert(true, true, true, false, false), "island on and free");
            Assert.False(IslandForm.MayAlert(true, true, false, false, false), "island busy: it waits");
            Assert.False(IslandForm.MayAlert(false, true, true, false, false), "a Focus mode that hides reminders");
        }

        [Test]
        public static void OnlyUnannouncedRemindersAreDue()
        {
            var list = new List<IslandNote>
            {
                new IslandNote { Text = "due", Due = Noon }, new IslandNote { Text = "later", Due = Noon.AddMinutes(1) },
                new IslandNote { Text = "told", Due = Noon, Alerted = true }, new IslandNote { Text = "no time" }
            };
            List<IslandNote> due = IslandForm.DueReminders(list, Noon);
            Assert.Equal(1, due.Count, "one");
            Assert.Equal("due", due[0].Text, "the right one");
        }

        // ---------- 29: timers through a restart ----------

        // Saves a clock, reads it back as a new start does.
        static DateTime? Reload(DeskArt.TimerState was, DeskArt.TimerState now, DateTime at)
        {
            string json = TimerStore.ToJson(new TimerStore.Saved { Timer = TimerStore.Keep(was) });
            return TimerStore.Restore(TimerStore.Parse(json).Timer, now, at);
        }

        [Test]
        public static void ARunningTimerGoesOnAfterARestart()
        {
            var was = new DeskArt.TimerState { Length = 1800, Held = 60, Since = NoonUtc, Running = true };
            var now = new DeskArt.TimerState();
            Assert.True(Reload(was, now, NoonUtc.AddMinutes(10)) == null, "not over");
            Assert.True(now.Running, "running");
            Assert.Equal(NoonUtc, now.Since, "from the same moment");
            Assert.Equal(1800.0, now.Length, "length"); Assert.Equal(60.0, now.Held, "what ran before a pause");
        }

        [Test]
        public static void ATimerThatEndedMeanwhileIsFinished()
        {
            var was = new DeskArt.TimerState { Length = 1800, Held = 60, Since = NoonUtc, Running = true };
            var now = new DeskArt.TimerState();
            DateTime? ended = Reload(was, now, NoonUtc.AddHours(8));
            Assert.Equal<DateTime?>(NoonUtc.AddMinutes(29), ended, "when it ended");
            Assert.False(now.Running, "stopped"); Assert.True(now.Done, "time is up"); Assert.Equal(0.0, now.Value, "nothing left");
            Assert.True(Reload(now, new DeskArt.TimerState(), NoonUtc.AddHours(9)) == null, "the next restart does not report it again");
            Assert.True(TimerStore.Recent(ended.Value, NoonUtc.AddMinutes(40)), "rings shortly after");
            Assert.False(TimerStore.Recent(ended.Value, NoonUtc.AddHours(8)), "not after a night");
        }

        [Test]
        public static void PausedTimersAndLapsComeBack()
        {
            var paused = new DeskArt.TimerState { Length = 600, Held = 100 };
            var now = new DeskArt.TimerState();
            Assert.True(Reload(paused, now, NoonUtc.AddDays(3)) == null, "a paused timer does not run out");
            Assert.True(now.Active && !now.Running, "still paused"); Assert.Equal(500.0, now.Value, "with the same time left");

            var watch = new DeskArt.TimerState { Watch = true, Since = NoonUtc, Running = true };
            watch.Laps.Add(12.5); watch.Laps.Add(30);
            var back = new DeskArt.TimerState { Watch = true };
            Assert.True(Reload(watch, back, NoonUtc.AddHours(2)) == null, "a stopwatch has no end");
            Assert.True(back.Running, "running"); Assert.Equal(2, back.Laps.Count, "laps"); Assert.Equal(12.5, back.Laps[0], "first lap");
        }

        [Test]
        public static void AnEmptyTimersFileIsFine()
        {
            TimerStore.Saved s = TimerStore.Parse("{}");
            Assert.True(s.Timer == null && s.Extras == null && s.SnoozeAt == 0, "missing fields");
            var t = new DeskArt.TimerState();
            Assert.True(TimerStore.Restore(s.Timer, t, NoonUtc) == null, "nothing to put back");
            Assert.Equal(300.0, t.Length, "the usual five minutes");
        }

        [Test]
        public static void LapsOnlyCountWhileRunning()
        {
            var t = new DeskArt.TimerState { Watch = true };
            t.Lap(); Assert.Equal(0, t.Laps.Count, "stopped");
            t.Since = DateTime.UtcNow; t.Running = true;
            for (int i = 0; i < 120; i++) t.Lap();
            Assert.Equal(99, t.Laps.Count, "at most 99");
        }

        // ---------- 32: all-day events ----------

        [Test]
        public static void TheAllDayRowCountsWhatItHides()
        {
            Assert.True(CalendarApp.MoreAllDay(1, false) == null, "one event shows");
            Assert.Equal("+1", CalendarApp.MoreAllDay(1, true), "a holiday behind it counts");
            Assert.Equal("+1", CalendarApp.MoreAllDay(2, false), "two events");
            Assert.Equal("+3", CalendarApp.MoreAllDay(3, true), "three and a holiday");
        }
    }
}
