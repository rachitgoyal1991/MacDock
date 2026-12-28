// Focus and Do Not Disturb, clipboard pins, Launchpad names, opening files and what Siri takes a sentence to mean.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MacDock.Tests
{
    static class Round1SearchTests
    {
        [Test]
        public static void DoNotDisturbHoldsBackNotificationsButNotAlarms()
        {
            Assert.True(IslandRules.Quiet(true, false, false), "a notification during Do Not Disturb");
            Assert.False(IslandRules.Quiet(false, false, false), "Do Not Disturb off");
            Assert.False(IslandRules.Quiet(true, true, false), "shown anyway, by choice");
            Assert.False(IslandRules.Quiet(true, false, true), "an alarm");
        }

        [Test]
        public static void OnlyRingingToastsAreAlarms()
        {
            Assert.True(ToastMirror.IsAlarm("<toast launch=\"x\" scenario=\"alarm\"><visual/></toast>"), "an alarm");
            Assert.True(ToastMirror.IsAlarm("<toast scenario='Alarm'>"), "other quotes and case");
            Assert.False(ToastMirror.IsAlarm("<toast scenario=\"reminder\"/>"), "a reminder from an app");
            Assert.False(ToastMirror.IsAlarm("<toast><text>scenario=\"alarm\"</text></toast>"), "the words of a message");
            Assert.False(ToastMirror.IsAlarm(null), "nothing");
        }

        [Test]
        public static void ATimedFocusEndsOnceAndNeverEndsALaterOne()
        {
            var end = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
            Assert.False(CcFocus.Over(null, end, true), "no end time");
            Assert.False(CcFocus.Over(end, end.AddMinutes(-1), true), "still running");
            Assert.True(CcFocus.Over(end, end, true), "its time has come");
            Assert.True(CcFocus.Over(end, end.AddHours(-1), false), "switched off elsewhere: the time is dropped");
        }

        [Test]
        public static void TheIslandsOldEndTimeMovesOverOnce()
        {
            string a = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc).Ticks.ToString(), b = new DateTime(2026, 12, 29, 11, 0, 0, DateTimeKind.Utc).Ticks.ToString();
            Assert.Equal(a, CcFocus.Carry(null, a), "moved");
            Assert.Equal(null, CcFocus.Carry(b, a), "Control Center's own time wins");
            Assert.Equal(a, CcFocus.Carry("junk", a), "an unreadable one doesn't");
            Assert.Equal(null, CcFocus.Carry(null, "junk"), "nothing to move");
            Assert.Equal(null, CcFocus.ParseEnd(long.MaxValue.ToString()), "out of range");
            DateTime end = CcFocus.ParseEnd(a).Value;
            Assert.Equal(DateTimeKind.Utc, end.Kind, "kept in UTC");
            Assert.Equal(end, end.ToLocalTime().ToUniversalTime(), "the same moment in local time");
        }

        static IslandForm.ClipEntry Clip(string text, bool pinned) { return new IslandForm.ClipEntry { Text = text, Sub = "Text", Pinned = pinned }; }
        static string[] Saved(params IslandForm.ClipEntry[] clips) { return IslandForm.ClipPinLines(clips).Select(l => Encoding.UTF8.GetString(Convert.FromBase64String(l))).ToArray(); }

        [Test]
        public static void ADeletedPinIsNotSaved()
        {
            IslandForm.ClipEntry one = Clip("one", true), two = Clip("two", true), plain = Clip("plain", false);
            Assert.Equal("one,two", string.Join(",", Saved(one, two, plain)), "pinned texts only");
            one.Removing = true;
            Assert.Equal("two", string.Join(",", Saved(one, two, plain)), "the deleted one is gone, the other stays");
            two.Removing = true;
            Assert.Equal(0, Saved(one, two, plain).Length, "none left");
        }

        [Test]
        public static void ADamagedPinLineIsSkipped()
        {
            Assert.Equal("one", IslandForm.ClipPinText(Convert.ToBase64String(Encoding.UTF8.GetBytes("one"))), "a saved text");
            Assert.Equal(null, IslandForm.ClipPinText("not base64!"), "damaged");
            Assert.Equal(null, IslandForm.ClipPinText(""), "a blank line");
        }

        [Test]
        public static void APinThatIsNotSavedSaysSo()
        {
            IslandForm.ClipEntry fits = Clip(new string('a', 20000), true), big = Clip(new string('a', 20001), true);
            Assert.Equal("Text", IslandForm.ClipSub(fits), "saved");
            Assert.Equal("Text, pinned until restart", IslandForm.ClipSub(big), "too long to save");
            Assert.Equal(1, Saved(fits, big).Length, "only the one that says nothing");
            big.Pinned = false;
            Assert.Equal("Text", IslandForm.ClipSub(big), "not pinned");
        }

        [Test]
        public static void ARenamedFolderNeverTakesAnothersName()
        {
            var names = new List<string> { "Games", "Work", "Work 2", new string('x', 40) };
            Assert.Equal("Play", LaunchpadFolders.FreeName("Play", "Games", names), "free");
            Assert.Equal("Work 3", LaunchpadFolders.FreeName("work", "Games", names).Replace("work", "Work"), "taken, whatever the case");
            Assert.Equal("games", LaunchpadFolders.FreeName("games", "Games", names), "only the case changes");
            Assert.Equal("Work 2", LaunchpadFolders.FreeName("Work", "Work 2", names), "back to its own number");
            Assert.Equal(new string('x', 38) + " 2", LaunchpadFolders.FreeName(new string('x', 40), "Games", names), "never longer than can be typed");
        }

        [Test]
        public static void ARenamedPinIsNeverThereTwice()
        {
            var keys = new List<string> { "folder:Work", "app", "folder:Games" };
            Assert.True(LaunchpadPins.RenameIn(keys, "folder:Games", "folder:games"), "case only");
            Assert.Equal("folder:Work|app|folder:games", string.Join("|", keys), "kept in place");
            Assert.True(LaunchpadPins.RenameIn(keys, "folder:games", "folder:Work"), "to one that is pinned");
            Assert.Equal("folder:Work|app", string.Join("|", keys), "only once");
            Assert.False(LaunchpadPins.RenameIn(keys, "folder:None", "folder:X"), "not pinned");
        }

        [Test]
        public static void SearchRanksTheStartOfAWordFirst()
        {
            Assert.Equal(0, MissionControl.NameRank("Chrome", "chr"), "start");
            Assert.Equal(1, MissionControl.NameRank("Google Chrome", "chr"), "later word");
            Assert.Equal(2, MissionControl.NameRank("Synchro", "chr"), "inside");
            Assert.Equal(3, MissionControl.NameRank("Web", "chr"), "not there");
        }

        [Test]
        public static void OnlyFilesAreLookedForBeforeOpening()
        {
            Assert.True(OpenFile.IsPath(@"C:\a\data.xyz"), "a file");
            Assert.True(OpenFile.IsPath(@"\\server\share\a.txt"), "a network file");
            foreach (string s in new[] { "ms-settings:sound", "https://example.com", "explorer.exe", "", null }) Assert.False(OpenFile.IsPath(s), s ?? "null");
            Assert.Equal("data.xyz", OpenFile.NameOf(@"C:\a\data.xyz"), "a file's name");
            Assert.Equal("a", OpenFile.NameOf(@"C:\a\"), "a folder's name");
        }

        [Test]
        public static void AFailedOpenAsksOrTellsOrStaysQuiet()
        {
            Assert.Equal(OpenFile.Failed.NoApp, OpenFile.Why(1155), "no app for it");
            Assert.Equal(OpenFile.Failed.Quietly, OpenFile.Why(1223), "cancelled");
            Assert.Equal(OpenFile.Failed.Tell, OpenFile.Why(5), "access denied");
        }

        [Test]
        public static void SiriTellsRemindersFromTimers()
        {
            Assert.Equal("check the timer in 10 minutes", IslandForm.SiriReminder("Remind me to check the timer in 10 minutes"), "a reminder about a timer");
            Assert.Equal(null, IslandForm.SiriReminder("set a timer and remind me to eat"), "a timer first");
            Assert.Equal(null, IslandForm.SiriReminder("timer 5 minutes"), "a timer");
        }

        [Test]
        public static void SiriTimerNeedsATimerSentence()
        {
            Assert.Equal(300, IslandForm.SiriTimer("5 minute timer"), "5 minute timer");
            Assert.Equal(300, IslandForm.SiriTimer("timer 5"), "timer 5");
            Assert.Equal(600, IslandForm.SiriTimer("pizza timer 10 minutes"), "named");
            Assert.Equal(600, IslandForm.SiriTimer("pizza timer 10"), "named, bare number");
            Assert.Equal(5400, IslandForm.SiriTimer("set a timer for 1 hour 30 minutes"), "two parts");
            Assert.Equal(0, IslandForm.SiriTimer("set a timer"), "no length");
            Assert.Equal(0, IslandForm.SiriTimer("start the pizza timer"), "named, no length");
            Assert.Equal(-1, IslandForm.SiriTimer("open the timer app"), "an app");
            Assert.Equal(-1, IslandForm.SiriTimer("why did my 5 minute timer stop"), "a question");
            foreach (string s in new[] { "cancel my 5 minute timer", "stop the 10 minute timer", "pause the 5 minute timer", "did my 5 minute timer finish", "add 5 minutes to my timer" })
                Assert.Equal(-1, IslandForm.SiriTimer(s), s);
            Assert.Equal(300, IslandForm.SiriTimer("how about a 5 minute timer"), "a suggestion");
            Assert.Equal(-1, IslandForm.SiriTimer("volume 50"), "no timer at all");
        }

        [Test]
        public static void AReminderAboutATimerIsNotFollowedUpAsOne()
        {
            Assert.Equal(null, SiriTalk.TopicOf("remind me to check the timer in 10 minutes"), "a reminder");
            Assert.Equal("timer", SiriTalk.TopicOf("set a timer for 5 minutes"), "a timer");
            Assert.Equal("weather", SiriTalk.TopicOf("what's the weather tomorrow"), "the weather");
        }

        [Test]
        public static void SiriSaysHowLongIsLeft()
        {
            foreach (string s in new[] { "how long is left on my timer", "how much time is left", "time left", "timer status", "how long is left", "check my timer", "when does the timer end" })
                Assert.True(IslandForm.SiriAsksTimeLeft(s), s);
            foreach (string s in new[] { "set a timer for 5 minutes", "timer 5", "5 minute timer", "how much battery is left", "set a timer" })
                Assert.False(IslandForm.SiriAsksTimeLeft(s), s);
            Assert.Equal("No timer is running.", IslandForm.SiriTimeLeft(false, false, 60), "none");
            Assert.Equal("1 minute 30 seconds left.", IslandForm.SiriTimeLeft(true, false, 89.2), "running");
            Assert.Equal("5 minutes left, paused.", IslandForm.SiriTimeLeft(true, true, 300), "paused");
            Assert.Equal("The timer is done.", IslandForm.SiriTimeLeft(true, false, 0), "done");
        }

        [Test]
        public static void SiriWeatherKnowsTheDay()
        {
            var tuesday = new DateTime(2026, 12, 29);
            Assert.Equal(-1, IslandForm.SiriWeatherDay("what's the weather", tuesday), "now");
            Assert.Equal(-1, IslandForm.SiriWeatherDay("weather today", tuesday), "today");
            Assert.Equal(1, IslandForm.SiriWeatherDay("what's the weather tomorrow", tuesday), "tomorrow");
            Assert.Equal(1, IslandForm.SiriWeatherDay("what will the weather be like tomorrow", tuesday), "in more words");
            Assert.Equal(2, IslandForm.SiriWeatherDay("forecast for the day after tomorrow", tuesday), "the day after");
            Assert.Equal(3, IslandForm.SiriWeatherDay("weather on friday", tuesday), "a weekday");
            Assert.Equal(-2, IslandForm.SiriWeatherDay("weather in paris", tuesday), "a place");
            Assert.Equal(-2, IslandForm.SiriWeatherDay("remind me to check the weather", tuesday), "something else");
            Assert.Equal(-1, SiriTalk.DayAhead("5", tuesday), "a number is no day");
        }
    }
}
