// Menu bar and Control Center: the app in front, 24-hour times, airplane mode and the hidden icons chevron.

using System;
using System.Collections.Generic;

namespace MacDock.Tests
{
    static class Round1MenubarTests
    {
        [Test]
        public static void FindsTheGroupOfAWindowOrItsOwner()
        {
            var running = new Dictionary<string, List<IntPtr>>
            {
                { @"C:\Windows\ImmersiveControlPanel\SystemSettings.exe", new List<IntPtr> { new IntPtr(1), new IntPtr(2) } },
                { @"shell:AppsFolder\Chrome._crx_abc", new List<IntPtr> { new IntPtr(3) } }
            };
            Assert.Equal(@"C:\Windows\ImmersiveControlPanel\SystemSettings.exe", TopBar.GroupOf(running, new IntPtr(2), new IntPtr(2)), "a Store app");
            Assert.Equal(@"shell:AppsFolder\Chrome._crx_abc", TopBar.GroupOf(running, new IntPtr(3), new IntPtr(1)), "the window comes before its owner");
            Assert.Equal(@"shell:AppsFolder\Chrome._crx_abc", TopBar.GroupOf(running, new IntPtr(9), new IntPtr(3)), "a dialog of a web app");
            Assert.Equal<string>(null, TopBar.GroupOf(running, new IntPtr(9), IntPtr.Zero), "not listed yet");
            running[@"C:\Windows\System32\ApplicationFrameHost.exe"] = new List<IntPtr> { new IntPtr(4), new IntPtr(5) };
            Assert.Equal<string>(null, TopBar.GroupOf(running, new IntPtr(4), new IntPtr(4)), "a Store app still starting is not grouped with others");
        }

        [Test]
        public static void OnlyFilesAreShownInTheirFolder()
        {
            Assert.Equal(@"C:\a.exe", TopBar.FileOf(@"C:\a.exe"), "a file");
            Assert.Equal(@"\\pc\share\a.exe", TopBar.FileOf(@"\\pc\share\a.exe"), "a network file");
            foreach (string key in new[] { null, "", @"shell:AppsFolder\x", "elevated:TaskManagerWindow", "uac:pending", "macdock:activity" })
                Assert.Equal<string>(null, TopBar.FileOf(key), "no file: " + key);
        }

        [Test]
        public static void AppNamesAreShortAndNeverEmpty()
        {
            Assert.Equal("App", TopBar.ShortName(null), "none");
            Assert.Equal("App", TopBar.ShortName("  "), "blank");
            Assert.Equal("Settings", TopBar.ShortName(" Settings "), "trimmed");
            Assert.Equal(28, TopBar.ShortName(new string('a', 60)).Length, "cut");
        }

        [Test]
        public static void QuitNeverClosesPartsOfWindows()
        {
            Assert.True(TopBar.MayClose("ApplicationFrameWindow", @"C:\Windows\System32\ApplicationFrameHost.exe"), "a Store app's window");
            Assert.True(TopBar.MayClose("Notepad", @"C:\Windows\notepad.exe"), "an ordinary window");
            Assert.False(TopBar.MayClose("Shell_SecondaryTrayWnd", @"C:\Windows\explorer.exe"), "the taskbar on a second display");
            Assert.False(TopBar.MayClose("Windows.UI.Core.CoreWindow", @"C:\Windows\SystemApps\x\StartMenuExperienceHost.exe"), "Start");
            Assert.False(TopBar.MayClose("x", null), "unknown process");
        }

        [Test]
        public static void TimesFollowThe24HourSetting()
        {
            Assert.True(TimeText.Uses24("HH:mm"), "HH:mm");
            Assert.True(TimeText.Uses24("H.mm"), "H.mm");
            Assert.False(TimeText.Uses24("h:mm tt"), "h:mm tt");
            Assert.Equal("HH:mm", TimeText.To24("h:mm"), "short");
            Assert.Equal("HH:mm:ss", TimeText.To24("h:mm:ss tt"), "with seconds");
            Assert.Equal("ddd d MMM  HH:mm", TimeText.To24("ddd d MMM  h:mm tt"), "the menu bar");
            Assert.Equal("HH", TimeText.To24("h tt"), "an hour");
            Assert.Equal("ddd, d MMM yyyy", TimeText.To24("ddd, d MMM yyyy"), "a date is left alone");
        }

        static string TurnOn(string saved, bool? wifi, bool? bt) { return string.Join(",", Radios.ToTurnOn(saved, wifi, bt).ToArray()); }

        [Test]
        public static void AirplaneModeRestoresOnlyWhatWasOn()
        {
            Assert.Equal("WiFi", Radios.Saved(true, false), "Bluetooth was off");
            Assert.Equal("WiFi,Bluetooth", Radios.Saved(true, true), "both on");
            Assert.Equal<string>(null, Radios.Saved(false, null), "none on");
            Assert.Equal("WiFi", TurnOn("WiFi", false, false), "Bluetooth stays off");
            Assert.Equal("WiFi,Bluetooth", TurnOn("WiFi,Bluetooth", false, false), "both");
            Assert.Equal("WiFi,Bluetooth", TurnOn(null, false, false), "nothing saved");
            Assert.Equal("Bluetooth", TurnOn("WiFi", null, false), "the saved radio is gone");
            Assert.Equal("", TurnOn("WiFi", true, false), "already back on");
        }

        [Test]
        public static void TheTrayChevronFollowsTheFlyout()
        {
            Assert.Equal(TopBar.TrayAct.Open, TopBar.TrayClick(false, false, false, 5000), "closed");
            Assert.Equal(TopBar.TrayAct.Close, TopBar.TrayClick(true, false, true, 5000), "open");
            Assert.Equal(TopBar.TrayAct.Wait, TopBar.TrayClick(false, true, true, 5000), "still coming up");
            Assert.Equal(TopBar.TrayAct.Closed, TopBar.TrayClick(false, false, true, 5000), "closed by this press");
            Assert.Equal(TopBar.TrayAct.Closed, TopBar.TrayClick(false, false, false, 100), "closed by this press, already noticed");
            Assert.False(TopBar.TrayGone(false, 900, 900), "still coming up");
            Assert.True(TopBar.TrayGone(false, 1600, 1600), "never came");
            Assert.False(TopBar.TrayGone(true, 30, 700), "a blink");
            Assert.True(TopBar.TrayGone(true, 300, 9000), "gone");
        }
    }
}
