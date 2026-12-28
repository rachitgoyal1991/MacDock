using System;
using System.Collections.Generic;
using System.Drawing;
namespace MacDock.Tests
{
    static class WorkspaceTests
    {
        static SavedWindow Saved(string target, string title = null, string folder = null) { return new SavedWindow { Target = target, Title = title, Folder = folder }; }
        static Workspaces.Live Open(int h, string target, string title = "", string folder = null) { return new Workspaces.Live { Handle = new IntPtr(h), Target = target, Title = title, Folder = folder }; }

        [Test]
        public static void MatchesTitlesFirstAndUsesEachWindowOnce()
        {
            var saved = new[] { Saved(@"C:\a.exe", "One"), Saved(@"C:\a.exe", "Two"), Saved(@"C:\A.exe", "Three"), Saved(@"C:\b.exe") };
            var have = new IntPtr[4];
            Workspaces.Match(saved, have, new List<Workspaces.Live> { Open(1, @"C:\a.exe", "Two"), Open(2, @"C:\a.exe", "Other") });
            Assert.Equal(2, have[0].ToInt32(), "any window that is left");
            Assert.Equal(1, have[1].ToInt32(), "the same title");
            Assert.Equal(0, have[2].ToInt32(), "none left for the third");
            Assert.Equal(0, have[3].ToInt32(), "an app that isn't open");
        }

        [Test]
        public static void AFolderOnlyGetsAWindowThatShowsIt()
        {
            const string x = @"C:\Windows\explorer.exe";
            var saved = new[] { Saved(x, null, @"D:\Work") }; var have = new IntPtr[1];
            Workspaces.Match(saved, have, new List<Workspaces.Live> { Open(1, x, "Music", @"D:\Music") });
            Assert.Equal(0, have[0].ToInt32(), "another folder is left alone");
            Workspaces.Match(saved, have, new List<Workspaces.Live> { Open(1, x, "Music", @"D:\Music"), Open(2, x, "Work", @"d:\work") });
            Assert.Equal(2, have[0].ToInt32(), "its own folder");
        }

        [Test]
        public static void AnUpdatedAppIsStillTheSame()
        {
            Assert.Equal(Workspaces.AppKey(@"C:\Users\x\Discord\app-1.0.9\Discord.exe"), Workspaces.AppKey(@"C:\Users\x\Discord\app-1.0.10\Discord.exe"), "another version");
            Assert.False(Workspaces.AppKey(@"C:\app-one\a.exe") == Workspaces.AppKey(@"C:\app-two\a.exe"), "only version numbers");
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "macdock-ws-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (string v in new[] { "app-1.0.9", "app-1.0.10", "app-2.0.0" }) System.IO.Directory.CreateDirectory(System.IO.Path.Combine(dir, v));
                foreach (string v in new[] { "app-1.0.9", "app-1.0.10" }) System.IO.File.WriteAllText(System.IO.Path.Combine(dir, v, "D.exe"), "");
                Assert.Equal(System.IO.Path.Combine(dir, "app-1.0.10", "D.exe"), Workspaces.Current(System.IO.Path.Combine(dir, "app-1.0.8", "D.exe")), "the newest that has the exe");
            }
            finally { System.IO.Directory.Delete(dir, true); }
            Assert.Equal(@"C:\b.exe", Workspaces.Current(@"C:\b.exe"), "no version folder");
        }

        [Test]
        public static void PlacesOnTheSameAndOnAnotherDisplay()
        {
            var s = new SavedWindow { X = -8, Y = 20, W = 976, H = 1000, ScreenW = 1920, ScreenH = 1080 };
            Assert.Equal(new Rectangle(1912, 20, 976, 1000), Workspaces.PlaceOn(s, new Rectangle(1920, 0, 1920, 1080), new Rectangle(1920, 30, 1920, 1000)), "exactly where it was, even over the edge");
            Assert.Equal(new Rectangle(0, 30, 488, 500), Workspaces.PlaceOn(s, new Rectangle(0, 0, 960, 540), new Rectangle(0, 30, 960, 500)), "half the size, inside the working area");
        }

        [Test]
        public static void ReadsTheFileAndSkipsBrokenEntries()
        {
            var list = Workspaces.Parse("[{\"Id\":\"a\",\"Name\":\"Work\",\"Windows\":[{\"Target\":\"C:\\\\a.exe\",\"X\":5},{\"X\":1},null]},{\"Name\":\"no id\"},{\"Id\":\"b\"},null]");
            Assert.Equal(2, list.Count, "with an id");
            Assert.Equal(1, list[0].Windows.Count, "windows with a target");
            Assert.Equal(0, list[1].Windows.Count, "none is an empty list");
            Assert.Equal("Workspace", list[1].Name, "never without a name");
        }
    }
}
