// Auto delete: moves old MacDock screenshots and recordings to the Recycle Bin (setting capture-autodelete, in hours;
// absent or 0: never). Only files with MacDock's own names, directly in the screenshot and recording folders, on
// fixed drives. Runs a minute after startup, then hourly, off the UI thread; Windows' own captures never match.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace MacDock
{
    static class CaptureCleanup
    {
        static readonly int[] Choices = { 0, 1, 24, 168, 720 };
        static readonly string[] Names = { "Never", "After 1 hour", "After 1 day", "After 7 days", "After 30 days" };
        static readonly Regex Ours = new Regex(@"^(Screenshot|Screen Recording) \d{4}-\d\d-\d\d \d\d\.\d\d\.\d\d[^\\]*\.(png|mp4|gif)$", RegexOptions.IgnoreCase);
        static Timer timer;
        static int running;

        static int Hours { get { int h; return int.TryParse(SetCfg.Get("capture-autodelete"), out h) && Choices.Contains(h) ? h : 0; } }
        public static string Label { get { return Names[Array.IndexOf(Choices, Hours)]; } }

        public static void Start() { if (timer == null) timer = new Timer(_ => Sweep(), null, 60000, 3600000); }

        // The next choice. The sweep waits a minute, so clicking through the choices deletes nothing on the way.
        public static void Cycle()
        {
            SetCfg.Set("capture-autodelete", Choices[(Array.IndexOf(Choices, Hours) + 1) % Choices.Length].ToString(), false);
            Start();
            timer.Change(60000, 3600000);
        }

        static void Sweep()
        {
            if (Interlocked.Exchange(ref running, 1) != 0) return;
            try
            {
                int hours = Hours;
                if (hours == 0) return;
                DateTime limit = DateTime.UtcNow.AddHours(-hours);
                int moved = 0;
                foreach (string dir in new[] { ShotFolder.Current, ShotFolder.Fallback, RecordFolder.Current, RecordFolder.Fallback }.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        // Elsewhere (USB, network) there may be no Recycle Bin.
                        if (!Directory.Exists(dir) || new DriveInfo(Path.GetPathRoot(dir)).DriveType != DriveType.Fixed) continue;
                        foreach (var f in new DirectoryInfo(dir).GetFiles())
                            if (Ours.IsMatch(f.Name) && f.LastWriteTimeUtc < limit && f.CreationTimeUtc < limit && RecycleBin.Quiet(f.FullName)) moved++;
                    }
                    catch (Exception e) { Program.Log("Auto delete in " + dir + ": " + e.Message); }
                }
                if (moved > 0) Program.Log("Auto delete: " + moved + " old capture(s) moved to the Recycle Bin");
            }
            catch (Exception e) { Program.Log("Auto delete: " + e.Message); }
            finally { Interlocked.Exchange(ref running, 0); }
        }
    }
}
