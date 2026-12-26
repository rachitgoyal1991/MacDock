// Auto delete: moves old MacDock screenshots and recordings to the Recycle Bin (setting capture-autodelete, in hours;
// absent or 0: never). Only files with MacDock's own names, directly in the screenshot and recording folders, on
// fixed drives. Runs a minute after startup, then hourly, off the UI thread; Windows' own captures never match.

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
                            if (Ours.IsMatch(f.Name) && f.LastWriteTimeUtc < limit && f.CreationTimeUtc < limit && Recycle(f.FullName)) moved++;
                    }
                    catch (Exception e) { Program.Log("Auto delete in " + dir + ": " + e.Message); }
                }
                if (moved > 0) Program.Log("Auto delete: " + moved + " old capture(s) moved to the Recycle Bin");
            }
            catch (Exception e) { Program.Log("Auto delete: " + e.Message); }
            finally { Interlocked.Exchange(ref running, 0); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileOp { public IntPtr Window; public uint Func; public string From, To; public ushort Flags; public bool Aborted; public IntPtr Names; public string Title; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref FileOp op);

        // Silent move to the Recycle Bin. If Windows could only delete for good, it asks instead (FOF_WANTNUKEWARNING).
        internal static bool Recycle(string path)
        {
            // delete; ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI | WANTNUKEWARNING
            var op = new FileOp { Func = 3, From = path + "\0\0", Flags = 0x40 | 0x10 | 0x4 | 0x400 | 0x4000 };
            return SHFileOperation(ref op) == 0 && !op.Aborted;
        }

        internal enum Sent { Done, Cancelled, Failed }

        // A move to the Recycle Bin the person asked for. Where there is no bin (network, some USB sticks) Windows asks before it
        // deletes for good, above the popup it was chosen in. NOCONFIRMATION must stay out: with it Windows deletes there without
        // asking, WANTNUKEWARNING or not (tried on a network path, Windows 11 26300). Call it on an STA thread.
        internal static Sent ToBin(string path, System.Drawing.Point at)
        {
            var owner = new System.Windows.Forms.NativeWindow(); // never shown; topmost, so that the question is too
            owner.CreateHandle(new System.Windows.Forms.CreateParams { Style = unchecked((int)0x80000000), ExStyle = 0x8 | 0x80, X = at.X, Y = at.Y });
            try
            {
                // delete; ALLOWUNDO | SILENT | NOERRORUI | WANTNUKEWARNING
                var op = new FileOp { Window = owner.Handle, Func = 3, From = path + "\0\0", Flags = 0x40 | 0x4 | 0x400 | 0x4000 };
                int code = SHFileOperation(ref op);
                Sent sent = Outcome(code, op.Aborted);
                if (sent == Sent.Failed) Program.Log("To the Recycle Bin: error 0x" + code.ToString("X") + " for " + path);
                return sent;
            }
            finally { owner.DestroyHandle(); }
        }

        internal static Sent Outcome(int code, bool aborted)
        {
            if (code == 1223 || code == 0x75 || (code == 0 && aborted)) return Sent.Cancelled; // ERROR_CANCELLED, DE_OPCANCELLED
            return code == 0 ? Sent.Done : Sent.Failed;
        }
    }
}
