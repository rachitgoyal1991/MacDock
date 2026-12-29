using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace MacDock.Tests
{
    static class Round1SettingsTests
    {
        static void Put(TempDir d, string name, string text) { string f = d.File(name); Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, text); }
        static string[] Entries(string zip) { using (ZipArchive z = ZipFile.OpenRead(zip)) return z.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal).ToArray(); }
        static void Zip(string path, params string[] nameAndText)
        {
            using (ZipArchive z = ZipFile.Open(path, ZipArchiveMode.Create))
                for (int i = 0; i < nameAndText.Length; i += 2)
                    using (var w = new StreamWriter(z.CreateEntry(nameAndText[i]).Open())) w.Write(nameAndText[i + 1]);
        }

        // As at a start, with its log lines kept out of the real log.
        static System.Collections.Generic.List<string> Apply(string dir)
        {
            DockLog.Flush();
            DockLog.DirOverride = Path.Combine(dir, "log");
            try { return SettingsBackup.Apply(dir); }
            finally { DockLog.Flush(); DockLog.DirOverride = null; }
        }

        // ---- backup ----

        [Test]
        public static void BackupHoldsSettingsAndNoSecretsCachesOrLogs()
        {
            using (var d = new TempDir()) using (var o = new TempDir())
            {
                foreach (string f in new[] { "iconmap.txt", "docksize.txt", "launchpad-order.txt", "widget-tasks.txt", "profile-photo.png", @"icons\a.png", @"custom-pack\Chrome.png", @"lang\hi.txt" }) Put(d, f, "x");
                foreach (string f in new[] { "workspaces.json", "reminders.json", "quick-notes.json" }) Put(d, f, "[]");
                foreach (string f in new[] { "localsend.pfx", "localsend.pfx.dpapi", "weather.cache", "appinfo.tsv", "avatar.png", "ls-test.log", "fx-rates.json", "desktop-widget-1.json", "island-live.txt", "pcmanager-gamednd.txt", "dismissed.txt",
                    @"avatars\friend.png", @"iconcache\a.png", @"backups\good\dock.txt", @"lyrics\a.txt" }) Put(d, f, "{}");
                Put(d, "dock.txt", "@theme dark\r\n@theme-auto-last = 2026-06-10 dark\r\n@macosicons-key = abc123\r\n@island-ics = https://calendar.example/private-1/basic.ics\r\nNotes|notepad.exe\r\n");
                string zip = o.File("b.zip");
                Assert.Equal(0, SettingsBackup.Write(zip, d.Path, false).Count, "nothing too big");
                Assert.Equal("custom-pack/Chrome.png data/docksize.txt data/launchpad-order.txt data/profile-photo.png data/quick-notes.json data/reminders.json data/widget-tasks.txt data/workspaces.json dock.txt iconmap.txt icons/a.png lang/hi.txt",
                    string.Join(" ", Entries(zip)), "entries");
                using (ZipArchive z = ZipFile.OpenRead(zip)) using (var r = new StreamReader(z.GetEntry("dock.txt").Open()))
                    Assert.Equal("@theme dark\r\nNotes|notepad.exe\r\n", r.ReadToEnd(), "dock.txt without the key and the calendar address");
                Assert.False(File.Exists(zip + ".tmp"), "no leftover");
            }
        }

        [Test]
        public static void BackupLeavesOutHugeFilesAndNamesThem()
        {
            using (var d = new TempDir()) using (var o = new TempDir())
            {
                Put(d, "dock.txt", "@theme dark"); Put(d, @"fonts\big.ttf", "");
                using (var f = new FileStream(d.File(@"fonts\big.ttf"), FileMode.Open)) f.SetLength(SettingsBackup.Largest + 1);
                Assert.Equal("big.ttf", string.Join(",", SettingsBackup.Write(o.File("b.zip"), d.Path, false)), "named");
                Assert.Equal("dock.txt", string.Join(" ", Entries(o.File("b.zip"))), "left out");
                SettingsBackup.Write(o.File("safety.zip"), d.Path, true);
                Assert.Equal(2, SettingsBackup.Stage(o.File("safety.zip"), o.File("new"), o.File("s.zip")), "a safety copy has them, and they come back");
            }
        }

        [Test]
        public static void OnlySettingsNamesInsideTheFolderAreRestored()
        {
            Assert.Equal("dock.txt", SettingsBackup.Destination("dock.txt"), "old zip");
            Assert.Equal(@"icons\sub\a.png", SettingsBackup.Destination("icons/sub/a.png"), "old zip, icons");
            Assert.Equal(@"icons\a.png", SettingsBackup.Destination(@"icons\a.png"), "backslash");
            Assert.Equal("reminders.json", SettingsBackup.Destination("data/reminders.json"), "new zip");
            foreach (string bad in new[] { "../dock.txt", "data/../dock.txt", "icons/../../x.txt", "icons/..", "/dock.txt", @"C:\x.txt", "icons/C:/x.png", "icons/a.png:ads", "data/a/b.txt", "data/notes.exe", "data/localsend.pfx.dpapi",
                "data/fx-rates.json", "data/pcmanager-gameboost.txt", "avatars/a.png", "backups/good/dock.txt", "docksize.txt", "icons/", "data/", "", "icons/... /x" })
                Assert.Equal(null, SettingsBackup.Destination(bad), bad);
        }

        [Test]
        public static void RestoreWaitsForTheNextStartAndKeepsACopy()
        {
            using (var d = new TempDir()) using (var o = new TempDir())
            {
                Put(d, "dock.txt", "@theme light\r\n@macosicons-key = mine\r\n"); Put(d, "docksize.txt", "size=40"); Put(d, "reminders.json", "[1]"); Put(d, "keep.txt", "untouched");
                string zip = o.File("b.zip"), safety = d.File(@"backups\before-restore-1.zip");
                Zip(zip, "dock.txt", "@theme dark\r\n", "data/docksize.txt", "size=60", "data/reminders.json", "[1", "data/workspaces.json", "[]", "../evil.txt", "x", "data/localsend-folder.txt", o.File("not here"));
                Assert.Equal(3, SettingsBackup.Stage(zip, d.Path, safety), "damaged, outside and other-PC entries are skipped");
                Assert.Equal("size=40", File.ReadAllText(d.File("docksize.txt")), "live files are left alone while MacDock runs");
                Assert.True(Entries(safety).SequenceEqual(new[] { "data/docksize.txt", "data/keep.txt", "data/reminders.json", "dock.txt" }), "safety copy");
                Assert.Equal(0, Apply(d.Path).Count, "none failed");
                Assert.Equal("size=60", File.ReadAllText(d.File("docksize.txt")), "restored");
                Assert.Equal("@macosicons-key = mine|@theme dark", string.Join("|", File.ReadAllLines(d.File("dock.txt"))), "this PC's key stays");
                Assert.Equal("[1]", File.ReadAllText(d.File("reminders.json")), "a damaged entry never replaces a good file");
                Assert.True(File.Exists(d.File("workspaces.json")), "a new file");
                Assert.Equal("untouched", File.ReadAllText(d.File("keep.txt")), "not in the backup");
                Assert.False(Directory.Exists(d.File("restore-pending")) || Directory.Exists(d.File("restore-pending.tmp")), "nothing left over");
                Assert.Equal(0, Apply(d.Path).Count, "a second start does nothing");
            }
        }

        [Test]
        public static void AStopHalfWayIsFinishedAtTheNextStart()
        {
            using (var d = new TempDir())
            {
                Put(d, "docksize.txt", "restored before the stop"); Put(d, "itemnames.txt", "old"); Put(d, @"restore-pending\itemnames.txt", "new"); Put(d, @"restore-pending\icons\sub\a.png", "p");
                Put(d, @"restore-pending.tmp\docksize.txt", "half unpacked");
                Apply(d.Path);
                Assert.Equal("new", File.ReadAllText(d.File("itemnames.txt")), "the rest");
                Assert.True(File.Exists(d.File(@"icons\sub\a.png")), "folders");
                Assert.Equal("restored before the stop", File.ReadAllText(d.File("docksize.txt")), "an incomplete set is never used");
            }
        }

        [Test]
        public static void AFileThatCannotBeRestoredIsNamedAndNotTriedAgain()
        {
            using (var d = new TempDir())
            {
                Put(d, "docksize.txt", "old"); Put(d, @"restore-pending\docksize.txt", "new");
                using (new FileStream(d.File("docksize.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
                    Assert.Equal("docksize.txt", string.Join(",", Apply(d.Path)), "in use");
                Apply(d.Path);
                Assert.Equal("old", File.ReadAllText(d.File("docksize.txt")), "a later start does not undo newer changes");
            }
        }

        [Test]
        public static void AZipWithoutSettingsChangesNothing()
        {
            using (var d = new TempDir()) using (var o = new TempDir())
            {
                Put(d, "dock.txt", "@theme light"); Zip(o.File("b.zip"), "readme.md", "hello");
                Assert.Equal(0, SettingsBackup.Stage(o.File("b.zip"), d.Path, d.File("s.zip")), "none");
                Assert.Equal(1, Directory.GetFileSystemEntries(d.Path).Length, "no safety copy, nothing pending");
            }
        }

        [Test]
        public static void ABackupComesBackAsItWas()
        {
            using (var d = new TempDir()) using (var n = new TempDir())
            {
                Put(d, "dock.txt", "@theme dark\r\n"); Put(d, "quick-notes.json", "{\"a\":1}"); Put(d, @"icons\x.png", "p"); Put(d, "profile-photo.png", "q");
                SettingsBackup.Write(d.File("b.zip"), d.Path, false);
                SettingsBackup.Stage(d.File("b.zip"), n.Path, n.File(@"backups\s.zip"));
                Apply(n.Path);
                foreach (string f in new[] { "dock.txt", "quick-notes.json", @"icons\x.png", "profile-photo.png" }) Assert.Equal(File.ReadAllText(d.File(f)), File.ReadAllText(n.File(f)), f);
            }
        }

        // ---- switch automatically ----

        static bool Dark(int day, int hour, int minute, int light, int dark) { return AutoTheme.ByTimes(new DateTime(2026, 6, day, hour, minute, 0), TimeSpan.FromHours(light), TimeSpan.FromHours(dark)).Dark; }

        [Test]
        public static void CustomTimesCoverTheWholeDay()
        {
            Assert.True(Dark(10, 6, 59, 7, 19), "before the morning"); Assert.False(Dark(10, 7, 0, 7, 19), "light starts");
            Assert.False(Dark(10, 18, 59, 7, 19), "still light"); Assert.True(Dark(10, 19, 0, 7, 19), "dark starts"); Assert.True(Dark(10, 0, 0, 7, 19), "midnight");
            Assert.False(Dark(10, 23, 0, 22, 6), "light by night"); Assert.False(Dark(10, 5, 0, 22, 6), "past midnight"); Assert.True(Dark(10, 12, 0, 22, 6), "dark by day");
        }

        [Test]
        public static void OneNightHasOneNameAcrossMidnight()
        {
            Func<int, int, string> id = (day, hour) => { AutoTheme.Span s = AutoTheme.ByTimes(new DateTime(2026, 6, day, hour, 0, 0), TimeSpan.FromHours(7), TimeSpan.FromHours(19)); return AutoTheme.Id(s.Dark, s.Since); };
            Assert.Equal("2026-06-10 dark", id(10, 20), "evening");
            Assert.Equal(id(10, 20), id(11, 3), "a switch by hand in the evening is kept until morning");
            Assert.False(id(10, 20) == id(11, 20), "the next night is another one, even when the PC was off in between");
        }

        [Test]
        public static void SunTimesWorkAcrossUtcDates()
        {
            // Local hours in standard time: Delhi UTC+5:30, Los Angeles UTC-8, Auckland UTC+12.
            foreach (var p in new[] { Tuple.Create("New Delhi", 5.5), Tuple.Create("Los Angeles", -8.0), Tuple.Create("Auckland", 12.0) })
                foreach (int month in new[] { 1, 3, 6, 9, 12 })
                {
                    DateTime noon = DateTime.SpecifyKind(new DateTime(2026, month, 15, 12, 0, 0).AddHours(-p.Item2), DateTimeKind.Utc);
                    Assert.False(AutoTheme.BySun(noon, WpSun.Find(p.Item1)).Dark, p.Item1 + " noon, month " + month);
                    Assert.True(AutoTheme.BySun(noon.AddHours(10), WpSun.Find(p.Item1)).Dark, p.Item1 + " 22:00, month " + month);
                    Assert.True(AutoTheme.BySun(noon.AddHours(-9), WpSun.Find(p.Item1)).Dark, p.Item1 + " 03:00, month " + month);
                }
        }

        [Test]
        public static void PlacesWithoutSunriseOrSunsetStayOneWay()
        {
            var tromso = new WpSun.Place("Tromso", 69.65, 18.96);
            for (int h = 0; h < 72; h++)
            {
                Assert.False(AutoTheme.BySun(new DateTime(2026, 6, 20, 0, 0, 0, DateTimeKind.Utc).AddHours(h), tromso).Dark, "midnight sun, hour " + h);
                Assert.True(AutoTheme.BySun(new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc).AddHours(h), tromso).Dark, "polar night, hour " + h);
            }
        }

        [Test]
        public static void SavedTimesReadTheSameInEveryRegion()
        {
            var was = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("fi-FI"); // writes 19.05
                Assert.Equal("19:05", AutoTheme.TimeText(new TimeSpan(19, 5, 0)), "saved");
                Assert.Equal((TimeSpan?)new TimeSpan(19, 5, 0), AutoTheme.ParseTime("19:05"), "read");
            }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = was; }
        }

        [Test]
        public static void ReadsTypedTimes()
        {
            Assert.Equal((TimeSpan?)new TimeSpan(19, 0, 0), AutoTheme.ParseTime("19:00"), "24 hours");
            Assert.Equal((TimeSpan?)new TimeSpan(7, 5, 0), AutoTheme.ParseTime(" 7:05 "), "one digit");
            Assert.Equal((TimeSpan?)new TimeSpan(19, 30, 0), AutoTheme.ParseTime("7:30 pm"), "pm");
            Assert.Equal((TimeSpan?)new TimeSpan(19, 0, 0), AutoTheme.ParseTime("7pm"), "hour only");
            foreach (string bad in new[] { null, "", "25:00", "noon", "7" }) Assert.Equal((TimeSpan?)null, AutoTheme.ParseTime(bad), "not a time: " + bad);
        }
    }
}
