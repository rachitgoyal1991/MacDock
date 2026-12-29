using System.Linq;

namespace MacDock.Tests
{
    // What the review of the combined round found.
    static class Round1ReviewTests
    {
        [Test]
        public static void ARunningFocusStaysWithThisPcOnBackupAndRestore()
        {
            string[] live = { "@focus-until = 5", "@focus-mode = work", "@theme = dark", "@saver-owed = 1", "a|b" };
            Assert.Equal("@theme = dark,a|b", string.Join(",", SettingsBackup.WithoutSecrets(live)), "not in a backup");
            string[] old = { "@focus-until = 1", "@island-dnd-until = 2", "@theme = light" };
            Assert.Equal("@focus-until = 5,@focus-mode = work,@saver-owed = 1,@theme = light", string.Join(",", SettingsBackup.KeepSecrets(old, live)), "an old backup's Focus is dropped, the running one kept");
            Assert.Equal("@theme = light", string.Join(",", SettingsBackup.KeepSecrets(old, new string[0])), "none running");
        }

        [Test]
        public static void ForceQuitChecksTheProgramBehindTheNumber()
        {
            Assert.True(DockMenu.SameProgram(@"C:\Apps\Notepad.exe", @"c:\apps\notepad.exe"), "same");
            Assert.False(DockMenu.SameProgram(@"C:\Apps\Notepad.exe", @"C:\Office\WINWORD.EXE"), "the number was given to another program");
            Assert.True(DockMenu.SameProgram(@"C:\Apps\Notepad.exe", null), "not readable: an administrator's app");
            Assert.True(DockMenu.SameProgram(@"shell:AppsFolder\Brave._crx_abc", @"C:\Brave\brave.exe"), "a web app is not listed by its file");
        }

        [Test]
        public static void TheBatterySaverLevelWaitsForTheCharger()
        {
            Assert.True(BatterySaver.MustWait(false, 15, 20), "would start again at once");
            Assert.True(BatterySaver.MustWait(false, 20, 20), "at the level");
            Assert.False(BatterySaver.MustWait(false, 60, 20), "above it");
            Assert.False(BatterySaver.MustWait(true, 15, 20), "plugged in");
        }
    }
}
