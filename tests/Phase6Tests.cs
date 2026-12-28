using System;
using System.Windows.Forms;
namespace MacDock.Tests
{
    static class BadgeTests
    {
        [Test]
        public static void ReadsWindowsBadges()
        {
            Assert.Equal(216, DockBadges.FromPayload("<badge value=\"216\"/>"), "number");
            Assert.Equal(0, DockBadges.FromPayload("<badge value=\"0\"/>"), "zero");
            Assert.Equal(DockBadges.Dot, DockBadges.FromPayload("<badge version='1' value='newMessage'/>"), "word that asks for attention");
            Assert.Equal(0, DockBadges.FromPayload("<badge value=\"available\"/>"), "status word");
            Assert.Equal(0, DockBadges.FromPayload(null), "nothing");
        }

        [Test]
        public static void ReadsCountsInTitles()
        {
            Assert.Equal(3, DockBadges.FromTitle("(3) WhatsApp"), "count");
            Assert.Equal(99, DockBadges.FromTitle("(99+) Messenger"), "count with plus");
            Assert.Equal(0, DockBadges.FromTitle("Report (2)"), "a copy of a file");
            Assert.False(DockBadges.TitleCounts(@"C:\\Windows\\notepad.exe".Replace(@"\\", @"\")), "an editor's title is not a count");
            Assert.False(DockBadges.TitleCounts(@"shell:AppsFolder\Chrome.UserData.Profile1"), "a second browser profile is still a browser");
            Assert.True(DockBadges.TitleCounts(@"shell:AppsFolder\Chrome._crx_hnpfjngllnobng"), "a web app");
            Assert.True(DockBadges.TitleCounts(@"C:\Apps\Telegram.exe"), "a chat app's is");
        }

        [Test]
        public static void MatchesPackagedApps()
        {
            const string exe = @"C:\Program Files\WindowsApps\5319275A.WhatsAppDesktop_2.2.0_x64__cv1g1gvanyjgm\WhatsApp.exe";
            Assert.True(DockBadges.InPackage(exe, "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App"), "same package");
            Assert.False(DockBadges.InPackage(exe, "MSTeams_8wekyb3d8bbwe!MSTeams"), "another package");
        }

        [Test]
        public static void AppSwitcherSteps()
        {
            Assert.Equal(1, AppSwitcher.Next(0, 4, 1, false), "next");
            Assert.Equal(0, AppSwitcher.Next(3, 4, 1, false), "a fresh press goes round");
            Assert.Equal(3, AppSwitcher.Next(3, 4, 1, true), "a held key stops at the end");
            Assert.Equal(3, AppSwitcher.Next(0, 4, -1, false), "back from the first");
            Assert.Equal(0, AppSwitcher.Next(-1, 4, 1, false), "from the desktop");
        }

        [Test]
        public static void HotCornersOnlyWhereThePointerStops()
        {
            var one = new[] { new System.Drawing.Rectangle(0, 0, 2560, 1440) };
            Assert.Equal(0, HotCorners.CornerAt(new System.Drawing.Point(0, 0), one), "top left");
            Assert.Equal(1, HotCorners.CornerAt(new System.Drawing.Point(2559, 0), one), "top right");
            Assert.Equal(2, HotCorners.CornerAt(new System.Drawing.Point(0, 1439), one), "bottom left");
            Assert.Equal(3, HotCorners.CornerAt(new System.Drawing.Point(2559, 1439), one), "bottom right");
            Assert.Equal(-1, HotCorners.CornerAt(new System.Drawing.Point(1200, 0), one), "an edge is no corner");
            var two = new[] { one[0], new System.Drawing.Rectangle(2560, -272, 2880, 1800) };
            Assert.Equal(-1, HotCorners.CornerAt(new System.Drawing.Point(2559, 1439), two), "the pointer goes on to the next display");
            Assert.Equal(2, HotCorners.CornerAt(new System.Drawing.Point(2560, 1527), two), "below the neighbour the pointer stops");
            Assert.Equal(3, HotCorners.CornerAt(new System.Drawing.Point(5439, 1527), two), "outer corner of the second display");
        }

        [Test]
        public static void FanTakesItsScreensScale()
        {
            Assert.Equal(1f, DownloadsFan.ScaleFor(1f, new System.Drawing.Rectangle(0, 30, 2560, 1410), 1260), "100 %");
            Assert.Equal(2f, DownloadsFan.ScaleFor(2f, new System.Drawing.Rectangle(2560, -212, 2880, 1740), 1240), "200 %");
            float tight = DownloadsFan.ScaleFor(2f, new System.Drawing.Rectangle(0, 0, 1920, 1200), 1083);
            Assert.True(tight > 1.45f && tight <= 1.5f, "a low screen: as large as fits");
            for (int room = 729; room <= 1500; room++) // whatever the height, the arrow button above ten items fits
            {
                float s = DownloadsFan.ScaleFor(2f, new System.Drawing.Rectangle(0, 0, 2880, 1800), room);
                Assert.True(room - Dpi.S(60, s) / 2 - Dpi.S(6, s) - 10 * Dpi.S(66, s) >= Dpi.S(26, s), "arrow button at " + room + " px");
            }
            Assert.Equal(1f, DownloadsFan.ScaleFor(1.5f, new System.Drawing.Rectangle(0, 0, 1366, 768), 600), "never under 100 %");
        }

        [Test]
        public static void AFullDockShrinksToFit()
        {
            Assert.Equal(48, DockForm.FitIcons(48, 16, 20, 3, 8, 16, 1.75, 2520), "room to spare: the chosen size");
            int last = 48;
            for (int n = 20; n <= 90; n++)
            {
                int s = DockForm.FitIcons(48, 16, n, 3, 8, 16, 1.75, 1400);
                Assert.True(s <= last && s >= 16, n + " icons: never larger than with fewer");
                if (s > 16) Assert.True(n * s <= 1400, n + " icons of " + s + " fit");
                last = s;
            }
            Assert.Equal(16, last, "down to the smallest");
        }

        [Test]
        public static void HalvesOfAWidePictureMeet()
        {
            for (int w = 2561; w <= 3840; w++)
            {
                int half = ScreenLens.HalfWidth(w, 4);
                Assert.True(half % 4 == 0 && 2 * (half / 4) >= w / 4, w + ": no gap between the halves");
                Assert.True(half <= w / 2 + 4, w + ": hardly wider than half");
            }
            Assert.Equal(1920, ScreenLens.HalfWidth(3840, 4), "a display twice as wide as the main one");
        }

        // A monitor that was just plugged in answers after seconds: animations keep the old rate until then.
        [Test]
        public static void ASlowMonitorNeverHoldsUpDrawing()
        {
            Func<string, float> real = VsyncDriver.Ask;
            var answer = new System.Threading.ManualResetEvent(true); float hz = 100; int asked = 0;
            try
            {
                VsyncDriver.Ask = dev => { System.Threading.Interlocked.Increment(ref asked); answer.WaitOne(10000); return 1f / hz; };
                Assert.Equal(1f / 100, VsyncDriver.DisplayDt("test"), "asked and waited for");
                answer.Reset(); hz = 144; asked = 0;
                VsyncDriver.DisplaysChanged();
                var w = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 100; i++) Assert.Equal(1f / 100, VsyncDriver.KnownDt("test"), "the old rate meanwhile");
                Assert.True(w.ElapsedMilliseconds < 1000, "without waiting");
                w.Restart(); while (asked == 0 && w.ElapsedMilliseconds < 5000) System.Threading.Thread.Sleep(5);
                Assert.Equal(1, asked, "one worker asks");
                hz = 60; VsyncDriver.DisplaysChanged(); // again, before the answer
                answer.Set();
                w.Restart(); while (VsyncDriver.KnownDt("test") != 1f / 60 && w.ElapsedMilliseconds < 5000) System.Threading.Thread.Sleep(5);
                Assert.Equal(1f / 60, VsyncDriver.KnownDt("test"), "then the new one");
            }
            finally { answer.Set(); VsyncDriver.Ask = real; }
        }

        [Test]
        public static void MacCursorFilesFitWindows()
        {
            foreach (int cell in new[] { 32, 48, 64, 96, 144, 192, 256 })
            {
                byte[] step = MacCursor.Still(MacCursor.Wait, cell, 0, MacCursor.BallScales(cell));
                Assert.True(step.Length < 128 * 1024, cell + ": a step of the ball stays under 128 KB");
                byte[] f = MacCursor.Still(MacCursor.Arrow, cell, 0, new[] { 1f, 2f });
                int n = BitConverter.ToInt16(f, 4);
                Assert.Equal(cell * 2 <= 256 ? 2 : 1, n, cell + ": sizes up to 256");
                int last = 6 + 16 * (n - 1);
                Assert.Equal(f.Length, BitConverter.ToInt32(f, last + 12) + BitConverter.ToInt32(f, last + 8), cell + ": the pictures end where the file does");
            }
            System.Drawing.Point hot;
            using (var b = MacCursor.Render(MacCursor.Arrow, 96, 48, 0, out hot))
            {
                Assert.True(b.GetPixel(hot.X, hot.Y).A > 100, "the arrow's click point is on its tip");
                Assert.True(b.GetPixel(hot.X - 4, hot.Y).A < 60, "and only the shadow is left of it");
            }
        }

        [Test]
        public static void FanNamesAreHitWhereTheyAreDrawn()
        {
            // A name 150 x 28 ending at (300, 100), its far end raised by 17 degrees.
            var pivot = new System.Drawing.Point(300, 100);
            Assert.True(DownloadsFan.InLabel(new System.Drawing.Point(228, 78), pivot, true, 150, 28, 14, 17, 0), "its middle");
            Assert.True(DownloadsFan.InLabel(new System.Drawing.Point(308, 102), pivot, true, 150, 28, 14, 17, 0), "the gap to the icon");
            Assert.False(DownloadsFan.InLabel(new System.Drawing.Point(228, 100), pivot, true, 150, 28, 14, 17, 0), "straight left of the icon, below the name");
            Assert.False(DownloadsFan.InLabel(new System.Drawing.Point(140, 50), pivot, true, 150, 28, 14, 17, 0), "past its far end");
        }

        [Test]
        public static void FolderGridFitsItsItems()
        {
            int cols, view;
            FolderGrid.Fit(2, 728, 600, 104, 112, out cols, out view);
            Assert.Equal(3, cols, "a few items: a small panel"); Assert.Equal(112, view, "one row");
            FolderGrid.Fit(12, 728, 600, 104, 112, out cols, out view);
            Assert.Equal(5, cols, "a dozen"); Assert.Equal(3 * 112, view, "all rows in view");
            FolderGrid.Fit(5000, 728, 600, 104, 112, out cols, out view);
            Assert.Equal(7, cols, "a large folder"); Assert.Equal(492, view, "part of the next row shows that it scrolls");
            FolderGrid.Fit(5000, 420, 300, 104, 112, out cols, out view);
            Assert.Equal(4, cols, "a narrow screen"); Assert.Equal(300, view, "a low screen");
        }

        [Test]
        public static void FolderGridReadsEverythingNewestFirst()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "macdock-grid-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(dir, "sub"));
            try
            {
                for (int i = 0; i < 25; i++)
                {
                    string f = System.IO.Path.Combine(dir, "f" + i + ".txt"); System.IO.File.WriteAllText(f, "x");
                    System.IO.File.SetLastWriteTimeUtc(f, new System.DateTime(2090, 1, 1).AddDays(i));
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "half.crdownload"), "x");
                string hid = System.IO.Path.Combine(dir, "hidden.txt"); System.IO.File.WriteAllText(hid, "x"); System.IO.File.SetAttributes(hid, System.IO.FileAttributes.Hidden);
                var list = FolderGrid.Read(dir, null);
                Assert.Equal(26, list.Count, "every file and folder, no hidden or unfinished ones");
                Assert.Equal("f24.txt", list[0].Name, "newest first");
                Assert.True(list[25].IsDir, "the folder is the oldest");
                Assert.True(object.ReferenceEquals(list, FolderGrid.Read(dir, list)), "nothing changed: the same list");
                System.IO.File.Delete(System.IO.Path.Combine(dir, "f3.txt"));
                var next = FolderGrid.Read(dir, list);
                Assert.Equal(25, next.Count, "one deleted");
                Assert.True(object.ReferenceEquals(list[0], next[0]), "the others keep their pictures");
                Assert.True(FolderGrid.Read(System.IO.Path.Combine(dir, "missing"), null) == null, "a folder that can't be read");
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }

        [Test]
        public static void RecycleBinTakesOnlyWhatSurelyFits()
        {
            const long MB = 1048576;
            Assert.True(RecycleBin.Room(0, 100), "an empty file");
            Assert.True(RecycleBin.Room(90 * MB, 100), "under the limit");
            Assert.True(!RecycleBin.Room(91 * MB, 100), "too close to it");
            Assert.True(!RecycleBin.Room(60L * 1024 * MB, 35242), "60 GB in a bin of 35 GB");
            Assert.True(RecycleBin.Room(20L * 1024 * MB, 35242), "20 GB in it");
            Assert.True(!RecycleBin.Room(1, 0), "no room at all");
            Assert.True(!RecycleBin.Room(-1, 100), "an unknown size");
            Assert.True(!RecycleBin.Fits(@"\\no-such-server\share\file.txt"), "a network path");
            Assert.True(!RecycleBin.Fits(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "no-such-" + System.Guid.NewGuid())), "nothing there");
        }

        [Test]
        public static void RecycleBinNeverDeletesForGoodUnasked()
        {
            string file = System.IO.Path.GetTempFileName(); int asked = 0; bool answer = false;
            System.Func<string[], bool> before = RecycleBin.Agree;
            RecycleBin.Agree = p => { asked += p.Length; return answer; };
            try
            {
                using (System.IO.File.Open(file, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.None))
                    Assert.True(!RecycleBin.Quiet(file), "a locked file is not in the bin");
                Assert.True(System.IO.File.Exists(file), "it is still there");
                Assert.Equal(RecycleBin.Sent.Failed, RecycleBin.Send(file + ".none"), "nothing there"); Assert.Equal(0, asked, "nor asked about");
                string net = @"\\localhost\" + file[0] + "$" + file.Substring(2); // no bin there
                if (!System.IO.File.Exists(net)) return; // this PC doesn't share its drive
                Assert.True(!RecycleBin.Quiet(net), "clean-up leaves it"); Assert.Equal(0, asked, "without asking");
                Assert.Equal(RecycleBin.Sent.Cancelled, RecycleBin.Send(net), "asked, and cancelled"); Assert.Equal(1, asked, "once");
                Assert.True(System.IO.File.Exists(file), "so it stays");
                answer = true;
                Assert.Equal(RecycleBin.Sent.ForGood, RecycleBin.Send(net), "agreed to"); Assert.True(!System.IO.File.Exists(file), "and gone");
            }
            finally { RecycleBin.Agree = before; System.IO.File.Delete(file); }
        }

        [Test]
        public static void FolderGridSorts()
        {
            Func<string, bool, long, FolderGrid.Entry> make = (n, dir, time) => new FolderGrid.Entry { Path = n, Name = n, IsDir = dir, Time = time };
            var list = new System.Collections.Generic.List<FolderGrid.Entry> { make("photo 10.png", false, 3), make("Zebra", true, 1), make("photo 2.png", false, 2), make("Bill.pdf", false, 4) };
            Func<string, string> by = s => { list.Sort((p, q) => FolderSort.Compare(p, q, s)); return string.Join(",", list.ConvertAll(e => e.Name).ToArray()); };
            Assert.Equal("Bill.pdf,photo 2.png,photo 10.png,Zebra", by(FolderSort.Name), "by name, 2 before 10");
            Assert.Equal("Bill.pdf,photo 10.png,photo 2.png,Zebra", by(FolderSort.Date), "newest first");
            Assert.Equal("Zebra,Bill.pdf,photo 2.png,photo 10.png", by(FolderSort.Kind), "folders, then by type");
        }

        [Test]
        public static void FolderGridKeysMoveTheHighlight()
        {
            // 17 items in rows of 5: the last row has 2.
            Func<Keys, int, int> to = (k, at) => FolderGrid.Next(k, at, 17, 5, 2);
            Assert.Equal(0, to(Keys.Down, -1), "the first key chooses the first item");
            Assert.Equal(5, to(Keys.Right, 4), "on to the next row"); Assert.Equal(16, to(Keys.Right, 16), "the end"); Assert.Equal(0, to(Keys.Left, 0), "the start");
            Assert.Equal(7, to(Keys.Down, 2), "a row down"); Assert.Equal(16, to(Keys.Down, 13), "nothing right below: the last item"); Assert.Equal(15, to(Keys.Down, 15), "already in the last row");
            Assert.Equal(2, to(Keys.Up, 7), "a row up"); Assert.Equal(3, to(Keys.Up, 3), "already in the first row");
            Assert.Equal(12, to(Keys.PageDown, 2), "a page down"); Assert.Equal(16, to(Keys.PageDown, 12), "the last row"); Assert.Equal(2, to(Keys.PageUp, 7), "the first row, same column");
            Assert.Equal(-1, to(Keys.A, 3), "another key"); Assert.Equal(-1, FolderGrid.Next(Keys.Down, -1, 0, 5, 2), "an empty folder");
        }

        [Test]
        public static void FolderGridIgnoresTheRestOfADoubleClick()
        {
            Assert.True(FolderGrid.SameClick(180, 3, -2, 500, 6), "the second click of a double-click");
            Assert.True(!FolderGrid.SameClick(180, 40, 0, 500, 6), "a quick click on something else");
            Assert.True(!FolderGrid.SameClick(700, 0, 0, 500, 6), "a later click at the same spot");
        }

        [Test]
        public static void FolderGridStaysWhenItShrinksFromThePointer()
        {
            var big = new System.Drawing.Rectangle(0, 0, 700, 500); var small = new System.Drawing.Rectangle(200, 350, 300, 150);
            var held = big; var p = new System.Drawing.Point(100, 100);
            Assert.True(FolderGrid.Near(big, false, ref held, p), "about to shrink");
            Assert.True(FolderGrid.Near(small, true, ref held, p), "the pointer has not moved");
            Assert.True(FolderGrid.Near(small, true, ref held, new System.Drawing.Point(180, 300)), "on its way to the panel");
            Assert.True(FolderGrid.Near(small, true, ref held, new System.Drawing.Point(300, 400)), "on the panel");
            Assert.True(!FolderGrid.Near(small, true, ref held, p), "and off it again: closes as usual");
            held = big;
            Assert.True(!FolderGrid.Near(small, true, ref held, new System.Drawing.Point(900, 100)), "moved away");
            Assert.True(!FolderGrid.Near(small, true, ref held, p), "and does not come back by passing over the old place");
        }

        [Test]
        public static void FolderGridNeverReadsOnlineOnlyFiles()
        {
            // The files don't exist, so an icon can only have come from the type.
            var a = new FolderGrid.Entry { Path = @"C:\no such folder\one.exe", Name = "one.exe", Cloud = true };
            var b = new FolderGrid.Entry { Path = @"C:\no such folder\two.exe", Name = "two.exe", Cloud = true };
            var icon = FolderGrid.IconOf(a, 60);
            Assert.True(!ShellIcons.IsBlank(icon), "an icon");
            Assert.True(object.ReferenceEquals(icon, FolderGrid.IconOf(b, 60)), "the same one for every online-only .exe");
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "macdock-grid-" + System.Guid.NewGuid().ToString("N")), exe = System.IO.Path.Combine(dir, "tool.exe");
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                System.IO.File.WriteAllText(exe, "x"); System.IO.File.SetAttributes(exe, System.IO.FileAttributes.Offline);
                var list = FolderGrid.Read(dir, null);
                Assert.True(list[0].Cloud, "online-only");
                System.IO.File.SetAttributes(exe, System.IO.FileAttributes.Normal);
                Assert.True(!FolderGrid.Read(dir, list)[0].Cloud, "downloaded since: gets its own icon");
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }
    }
}
