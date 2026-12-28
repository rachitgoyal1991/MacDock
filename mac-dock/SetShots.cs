// Settings page "Screenshots & Recording": where screenshots and screen recordings are saved.

using System;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class SettingsForm
    {
        void CapturePage()
        {
            Head("Screenshots");
            SetCard c = NewCard();
            FolderRows(c, "screenshots", ShotFolder.Current, ShotFolder.Default, ShotFolder.Choose, ShotFolder.Reset, ShotFolder.Open);
            Note("Used by every MacDock screenshot tool.");

            Head("Screen recording");
            SubPageCard("capture-recording");

            Head("Keyboard shortcuts");
            c = NewCard();
            foreach (string[] s in CaptureKeys.Slots) HotkeyRow(c, s[1], s[0], "None", true);
            Note("Click, then press keys. Esc cancels; the x or a right-click clears.");

            CaptureAfterRows();
        }

        void RecordingPage()
        {
            Head("Sound");
            SetCard c = NewCard();
            Toggle(c, "Record system audio", RecCfg.System, v => RecCfg.System = v);
            Toggle(c, "Record microphone", RecCfg.Mic, v => RecCfg.Mic = v);
            var mics = RecMixer.Microphones();
            int at = mics.FindIndex(m => m.Key == RecCfg.MicId);
            Link(c, "Microphone", at < 0 ? "System default" : mics[at].Value, () =>
            {
                RecCfg.MicId = at + 1 < mics.Count ? mics[at + 1].Key : null;
                BuildPage(current);
            });
            Head("Video");
            c = NewCard();
            Toggle(c, "Show mouse pointer", RecCfg.Cursor, v => RecCfg.Cursor = v);
            Toggle(c, "Show mouse clicks", RecCfg.Clicks, v => RecCfg.Clicks = v);
            CycleRow(c, "Countdown before recording", "rec-timer", new[] { 0, 5, 10 }, 0, " s");
            string[] q = { "Low", "Medium", "High" };
            Link(c, "Video quality", q[RecCfg.Quality], () => { RecCfg.Quality = (RecCfg.Quality + 1) % 3; BuildPage(current); });
            CycleRow(c, "Frame rate (up to)", "rec-fps", new[] { 60, 30 }, 60, " fps");
            Toggle(c, "Remember last selection", RecCfg.Remember, v => RecCfg.Remember = v);
            Toggle(c, "Esc cancels recording", RecCfg.Esc, v => RecCfg.Esc = v);
            Link(c, "Open recording toolbar", null, ScreenCapture.ToggleRecord);
            Note("Esc stops recording and moves the video to the Recycle Bin; other apps don't get Esc while recording. Window recordings don't show click rings.");
            Head("Save recordings");
            c = NewCard();
            FolderRows(c, "recordings", RecordFolder.Current, RecordFolder.Default, RecordFolder.Choose, RecordFolder.Reset, RecordFolder.Open);
            Note("Falls back to %LOCALAPPDATA%\\MacDock\\Recordings.");
        }

        void CaptureAfterRows()
        {
            Head("After capture");
            SetCard c = NewCard();
            string after = CaptureAfter.Choice;
            Link(c, "Show thumbnail in", after == "island" ? "Dynamic Island" : after == "both" ? "Both" : "Floating thumbnail", () =>
            {
                CaptureAfter.Choice = after == "island" ? "floating" : after == "floating" ? "both" : "island";
                BuildPage(current);
            });
            Toggle(c, "Open captures in Quick Look", CaptureOpen.On, v => CaptureOpen.On = v);
            Toggle(c, "Also from Dock stacks and search", CaptureOpen.Everywhere, v => CaptureOpen.Everywhere = v);
            Toggle(c, "Show thumbnail after recording", RecCfg.Thumb, v => RecCfg.Thumb = v);
            Toggle(c, "Copy recording to clipboard", RecCfg.Clipboard, v => RecCfg.Clipboard = v);
            Note("Windows file associations are not changed.");

            Head("Auto delete");
            c = NewCard();
            Link(c, "Delete old screenshots and recordings", CaptureCleanup.Label, () => { CaptureCleanup.Cycle(); BuildPage(current); });
            Note("Older MacDock captures go to the Recycle Bin.");
        }

        void FolderRows(SetCard c, string what, string folder, string standard, Func<string, string> choose, Action reset, Action open)
        {
            Info(c, "Save to", folder);
            Link(c, "Choose " + what + " folder...", null, () =>
            {
                using (var d = new MacFolderDialog { Description = "Choose where MacDock saves " + what + " (any drive)", ShowNewFolderButton = true })
                {
                    if (System.IO.Directory.Exists(folder)) d.SelectedPath = folder;
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    string why = choose(d.SelectedPath);
                    if (why != null) MacBox.Show(this, "MacDock can't save " + what + " there:\n\n" + why + "\n\nThe previous folder is unchanged.", "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    else BeginInvoke((Action)(() => BuildPage(current)));
                }
            });
            Link(c, "Open " + what + " folder", null, open);
            Link(c, "Reset " + what + " folder to default", standard, () => { reset(); BeginInvoke((Action)(() => BuildPage(current))); });
        }

        // Pointer left on the pages that used to hold the folder setting.
        void CaptureLink()
        {
            Head("Screenshots");
            SetCard c = NewCard();
            Link(c, "Screenshot and recording folders", null, () => BeginInvoke((Action)(() => GoTo("capture", true))));
        }
    }
}
