// `MacDock.exe --workspace-test <folder> <log file>`: saves and reopens a workspace made only of the small test programs and the test
// folder in <folder>. No other window is touched, and nothing is written to the settings.
#if SELFTEST
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacDock
{
    static partial class Workspaces
    {
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);

        static string testDir;
        static readonly List<string> testLog = new List<string>();
        static bool Ours(Live w) { return (w.Folder ?? w.Target).StartsWith(testDir, StringComparison.OrdinalIgnoreCase); }
        static List<Live> OurWindows() { return Running(true).Where(Ours).ToList(); }
        static void Log(string t) { testLog.Add(t); }

        static void CloseOurs()
        {
            foreach (Live w in OurWindows()) PostMessage(w.Handle, 0x10, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
            for (int i = 0; i < 40 && OurWindows().Count > 0; i++) Thread.Sleep(100);
        }

        static string Reopen(Workspace w)
        {
            var end = new ManualResetEvent(false); string missing = null;
            var t = Stopwatch.StartNew();
            Open(w, m => { missing = m; end.Set(); });
            Thread.Sleep(400); Open(w, null); // a double click
            bool ok = end.WaitOne(60000);
            Log("   took " + t.ElapsedMilliseconds + " ms" + (ok ? "" : " (did not end)") + ", missing: '" + missing + "'");
            return missing;
        }

        static void Compare(string what, List<SavedWindow> want)
        {
            Thread.Sleep(700);
            int skipped; var got = Capture(out skipped, null).Where(s => (s.Folder ?? s.Target).StartsWith(testDir, StringComparison.OrdinalIgnoreCase)).ToList();
            Func<SavedWindow, string> say = s => Path.GetFileName(s.Folder ?? s.Target) + " " + s.State + (s.Zoomed ? "+max " : " ") + s.X + "," + s.Y + " " + (s.Title != null && s.Target.EndsWith("wstwo.exe") ? s.Title : "") + " " + s.W + "x" + s.H;
            var a = want.Select(say).OrderBy(x => x).ToList(); var b = got.Select(say).OrderBy(x => x).ToList();
            Log((a.SequenceEqual(b) ? "OK   " : "FAIL ") + what);
            if (!a.SequenceEqual(b)) { Log("   want " + string.Join(" | ", a)); Log("   got  " + string.Join(" | ", b)); }
            // Now and then Windows ignores "always on top" from a program in the background, and from then on every change of that window's order.
            Func<SavedWindow, bool> ranked = s => s.State != "min" && (lifted || !s.Target.EndsWith("wsone.exe"));
            bool order = want.Where(ranked).Select(s => s.Folder ?? s.Target).SequenceEqual(got.Where(ranked).Select(s => s.Folder ?? s.Target));
            var onTop = OurWindows().Where(w => Topmost(w.Handle)).Select(w => Path.GetFileName(w.Target)).ToList();
            Log((onTop.All(x => x == "wsone.exe") && (onTop.Count == 1 || !lifted) ? "OK   " : "FAIL ") + what + ": always on top is only " + string.Join(", ", onTop));
            Log((order ? "OK   " : "FAIL ") + what + ": front to back order");
            if (!order) { Log("   want " + string.Join(", ", want.Select(say))); Log("   got  " + string.Join(", ", got.Select(say))); }
        }

        internal static int Test(string dir, string log)
        {
            testDir = dir.TrimEnd('\\');
            var t = new Thread(() => { try { Steps(); } catch (Exception ex) { Log("FAIL " + ex); } finally { try { CloseOurs(); } catch (Exception ex) { Log("FAIL closing: " + ex.Message); } } });
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
            File.WriteAllLines(log, testLog);
            return testLog.Any(l => l.StartsWith("FAIL")) ? 1 : 0;
        }

        static bool lifted;
        static void Steps()
        {
            DeskWidgets.ReadIdsAhead();
            int before = Running(false).Count;
            foreach (string n in new[] { "wsone", "wstwo", "wstwo", "wsfix", "wsmax", "wsmin" }) Process.Start(Path.Combine(testDir, n + ".exe"));
            Process.Start(Path.Combine(testDir, "wsslow.exe")); Process.Start(Path.Combine(testDir, "Test Folder One"));
            for (int i = 0; i < 60 && (OurWindows().Count < 8 || OurWindows().Exists(w => w.Title.EndsWith("splash"))); i++) Thread.Sleep(150);
            Thread.Sleep(1500);
            List<Live> all = OurWindows();
            Log((all.Count == 8 ? "OK   " : "FAIL ") + "test windows open: " + string.Join(", ", all.Select(w => Path.GetFileName(w.Folder ?? w.Target))));
            int k = 0;
            foreach (Live w in all.OrderBy(x => x.Folder ?? x.Target))
            {
                bool fix = w.Target.EndsWith("wsfix.exe");
                Native.SetWindowPos(w.Handle, IntPtr.Zero, 150 + 130 * k, 120 + 70 * k, 900 + 40 * k, 620 + 30 * k, 0x14 | (fix ? 1u : 0)); k++;
                if (w.Target.EndsWith("wsmax.exe")) NativeMethods.ShowWindowAsync(w.Handle, 3);
                if (w.Target.EndsWith("wsone.exe")) Native.SetWindowPos(w.Handle, new IntPtr(-1), 0, 0, 0, 0, 0x13); // always on top
                if (w.Target.EndsWith("wsmin.exe")) { NativeMethods.ShowWindowAsync(w.Handle, 3); Thread.Sleep(300); }
                if (w.Target.EndsWith("wsmin.exe")) NativeMethods.ShowWindowAsync(w.Handle, 7);
            }
            Thread.Sleep(1200);
            lifted = OurWindows().Exists(w => w.Target.EndsWith("wsone.exe") && Topmost(w.Handle));
            if (!lifted) Log("NOTE Windows did not allow always on top this time");
            int skipped;
            var saved = Capture(out skipped).Where(s => (s.Folder ?? s.Target).StartsWith(testDir, StringComparison.OrdinalIgnoreCase)).ToList();
            saved = Parse(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new[] { new Workspace { Id = "t", Name = "t", Windows = saved } }))[0].Windows; // as the file keeps it
            Log((saved.Count == 8 ? "OK   " : "FAIL ") + "saved " + saved.Count + ", in " + (saved.All(s => !string.IsNullOrEmpty(s.Monitor)) ? "" : "un") + "known monitors");
            var ws = new Workspace { Id = "t", Name = "Test", Windows = saved };

            CloseOurs(); Log("closed all, then opened the workspace"); Reopen(ws); Compare("everything closed", saved);
            var ids = OurWindows().Select(w => w.Handle).OrderBy(h => h.ToInt64()).ToList();

            foreach (Live w in OurWindows()) { NativeMethods.ShowWindowAsync(w.Handle, 4); Native.SetWindowPos(w.Handle, IntPtr.Zero, 40, 60, 700, 500, 0x4014 | (w.Target.EndsWith("wsfix.exe") ? 1u : 0)); }
            Thread.Sleep(800); Log("moved all, then opened the workspace"); Reopen(ws); Compare("everything moved", saved);
            Log((OurWindows().Count == 8 ? "OK   " : "FAIL ") + "no app opened twice");
            Log((OurWindows().Select(w => w.Handle).OrderBy(h => h.ToInt64()).SequenceEqual(ids) ? "OK   " : "FAIL ") + "the open windows were used again");

            foreach (Live w in OurWindows().Where(w => w.Target.EndsWith("wstwo.exe")).Take(1).Concat(OurWindows().Where(w => w.Folder != null))) PostMessage(w.Handle, 0x10, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(1000); Log("closed one of two windows, and the folder"); Reopen(ws); Compare("some closed", saved);

            var gone = new SavedWindow { Target = testDir + "\\wsgone.exe", W = 500, H = 400, ScreenW = 1, ScreenH = 1 };
            Log("with an app that is not installed any more");
            string m2 = Reopen(new Workspace { Id = "u", Name = "Gone", Windows = saved.Concat(new[] { gone }).ToList() });
            Log((m2 == "wsgone" ? "OK   " : "FAIL ") + "it is named: " + m2); Compare("the others", saved);
            CloseOurs();
            Log((Math.Abs(Running(false).Count - before) <= 0 ? "OK   " : "NOTE ") + "windows of other apps before and after: " + before + ", " + Running(false).Count);
        }
    }
}
#endif
