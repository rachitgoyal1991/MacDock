using System;
using System.Collections.Generic;
namespace MacDock.Tests
{
    static class DockMenuTests
    {
        const string Brave = @"C:\Program Files\BraveSoftware\brave.exe", Music = @"shell:AppsFolder\Brave._crx_abc";
        static IntPtr[] H(params int[] n) { return Array.ConvertAll(n, x => new IntPtr(x)); }

        [Test]
        public static void AWindowGroupIsInFrontOnlyWhenOneOfItsWindowsIs()
        {
            Assert.Equal(new IntPtr(2), DockMenu.InFront(H(1, 2), new IntPtr(2), new IntPtr(2)), "a member");
            Assert.Equal(new IntPtr(1), DockMenu.InFront(H(1, 2), new IntPtr(9), new IntPtr(1)), "a member's dialog");
            Assert.Equal(IntPtr.Zero, DockMenu.InFront(H(1, 2), new IntPtr(9), new IntPtr(9)), "covered by another window");
            Assert.Equal(IntPtr.Zero, DockMenu.InFront(H(1, 2), IntPtr.Zero, IntPtr.Zero), "nothing in front");
        }

        [Test]
        public static void CloseWindowPicksTheOneOnTop()
        {
            var order = H(9, 3, 1, 2);
            Assert.Equal(new IntPtr(1), DockMenu.Topmost(order, H(1, 2, 3), h => h == new IntPtr(3)), "not the minimized one");
            Assert.Equal(new IntPtr(3), DockMenu.Topmost(order, H(1, 2, 3), h => true), "all minimized: still one");
            Assert.Equal(IntPtr.Zero, DockMenu.Topmost(order, H(7), h => false), "already gone");
        }

        [Test]
        public static void LabelsSayWhatHappens()
        {
            Assert.Equal("Close Both Windows", DockMenu.CloseAllText(true, 2), "a snapped pair");
            Assert.Equal("Close All 3 Windows", DockMenu.CloseAllText(true, 3), "three snapped");
            Assert.Equal("Close All 2 Windows", DockMenu.CloseAllText(false, 2), "an app's two");
            Assert.Equal("Word", DockMenu.WindowTitle(" ", "Word"), "no title");
            Assert.Equal("Letter", DockMenu.WindowTitle("Letter", "Word"), "a short title");
            Assert.Equal(46, DockMenu.WindowTitle(new string('a', 80), "Word").Length, "a long title");
            Assert.Equal(45, DockMenu.WindowTitle(new string('a', 44) + "\uD83D\uDE00 and more", "Word").Length, "never half an emoji");
            Assert.Equal("Microsoft Edge", DockMenu.WindowTitle("Microsoft\u200B Edge", "Edge"), "no invisible characters");
        }

        [Test]
        public static void NewWindowOnlyWhereItOpensOne()
        {
            Assert.True(DockMenu.HasNewWindow(@"C:\Windows\explorer.exe", @"C:\Windows\explorer.exe"), "File Explorer");
            Assert.True(DockMenu.HasNewWindow(@"D:\Links\Brave.lnk", Brave), "a shortcut to a browser");
            Assert.True(DockMenu.HasNewWindow(Music, Music), "a web app");
            Assert.False(DockMenu.HasNewWindow(@"C:\Apps\Slack.exe", @"C:\Apps\Slack.exe"), "only comes to the front");
            Assert.False(DockMenu.HasNewWindow(@"shell:AppsFolder\macdock:notes", @"shell:AppsFolder\macdock:notes"), "MacDock's own");
            Assert.False(DockMenu.HasNewWindow("elevated:Notepad", "elevated:Notepad"), "unknown program");
            const string store = @"C:\Program Files\WindowsApps\Microsoft.WindowsNotepad_1_x64__8wekyb3d8bbwe\Notepad.exe";
            Assert.False(DockMenu.HasNewWindow(store, store), "a Store app by its file");
            Assert.True(DockMenu.HasNewWindow(@"shell:AppsFolder\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", store), "a Store app by its id");
        }

        [Test]
        public static void ShowInExplorerNeedsAFile()
        {
            Assert.Equal(@"D:\Links\Brave.lnk", DockMenu.FileToShow(@"D:\Links\Brave.lnk", Brave), "the pinned file");
            Assert.Equal(Brave, DockMenu.FileToShow(@"shell:AppsFolder\Brave", Brave), "the running program");
            Assert.Equal(Environment.GetEnvironmentVariable("SystemRoot") + @"\notepad.exe", DockMenu.FileToShow(@"%SystemRoot%\notepad.exe", null), "variables");
            Assert.Equal<string>(null, DockMenu.FileToShow(Music, Music), "a web app");
            Assert.Equal<string>(null, DockMenu.FileToShow("https://example.com/a", null), "a link");
            Assert.Equal<string>(null, DockMenu.FileToShow(@"C:\Program Files\WindowsApps\A\a.exe", null), "a Store app");
        }

        [Test]
        public static void ForceQuitIsLeftOutWhereItCannotWork()
        {
            foreach (string t in new[] { @"C:\Windows\explorer.exe", @"C:\Windows\System32\ApplicationFrameHost.exe", @"C:\Apps\MacDock.exe", "uac:pending", "macdock:activity", @"shell:AppsFolder\macdock:notes" })
                Assert.False(DockMenu.CanForceQuit(t), t);
            foreach (string t in new[] { Brave, Music, "elevated:Notepad", null })
                Assert.True(DockMenu.CanForceQuit(t), t ?? "unknown");
        }

        [Test]
        public static void AWebAppNeverTakesItsBrowserDown()
        {
            Assert.True(DockMenu.OnlyCloseWindows(Music, Music, 1), "shares the browser's process");
            Assert.False(DockMenu.OnlyCloseWindows(Music, Music, 0), "alone in its process");
            Assert.True(DockMenu.OnlyCloseWindows(@"shell:AppsFolder\Microsoft.AutoGenerated.{1}", null, 0), "a web shortcut");
            Assert.False(DockMenu.OnlyCloseWindows(Brave, Brave, 3), "the browser itself asks instead");
            Assert.False(DockMenu.OnlyCloseWindows(@"C:\Apps\a.exe", null, 0), "an ordinary app");
        }

        [Test]
        public static void AStoreWebAppIsNotItsBrowser()
        {
            const string edge = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", app = @"shell:AppsFolder\example.com-1A2B3C4D_abcdefghijklm!App";
            Assert.True(DockMenu.InsideBrowser(app, edge), "a web app from the Store");
            Assert.True(DockMenu.OnlyCloseWindows(app, edge, 0), "the browser stays");
            Assert.Equal<string>(null, DockMenu.FileToShow(app, edge), "not the browser's file");
            Assert.False(DockMenu.InsideBrowser(@"shell:AppsFolder\MSEdge", edge), "the browser");
            Assert.False(DockMenu.OnlyCloseWindows(edge, edge, 0), "the browser by its file");
            Assert.False(DockMenu.InsideBrowser(@"shell:AppsFolder\Notes_abc!App", @"C:\Program Files\WindowsApps\Notes_1_x64__abc\Notes.exe"), "an ordinary Store app");
            Assert.False(DockMenu.InsideBrowser(app, null), "not running");
        }

        [Test]
        public static void ForceQuitNamesWhatElseCloses()
        {
            const string start = "It closes at once. Unsaved work in it is lost.";
            Assert.Equal(start, DockMenu.ForceQuitText(new List<string>()), "nothing else");
            Assert.Equal(start + " Music also closes.", DockMenu.ForceQuitText(new[] { "Music" }), "one");
            Assert.Equal(start + " Music and Mail also close.", DockMenu.ForceQuitText(new[] { "Music", "Mail" }), "two");
            Assert.Equal(start + " Music, Mail and Maps also close.", DockMenu.ForceQuitText(new[] { "Music", "Mail", "Maps" }), "three");
            Assert.Equal(start + " Music, Mail and 2 others also close.", DockMenu.ForceQuitText(new[] { "Music", "Mail", "Maps", "Chat" }), "more");
        }
    }
}
