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
    }
}
