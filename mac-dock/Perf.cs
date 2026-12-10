// Responsiveness bookkeeping for the UI thread (spec: "MacDock responsiveness", Phase 0).
// - Every UI message names its target in Program.Mark, and Application.Idle resets it to "idle", so a stall is no longer
//   blamed on whatever last set the mark (it said "idle (after RebuildItems)" for 85% of stall time).
// - Perf.Tick / Perf.Run wrap timer handlers: they set the mark and time the work.
// - Ten minutes after start, then once an hour, a PERF line sums it up: stalls, slow moments, the costliest jobs, repaints per part and process CPU.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    static class Perf
    {
        sealed class Job { public int N, Over50; public long Us, Max; } // total in microseconds, max in ms

        static readonly object gate = new object();
        static Dictionary<string, Job> jobs = new Dictionary<string, Job>();
        static Dictionary<string, int> counts = new Dictionary<string, int>();
        static int stalls, slows; static long stallMs, slowMs;
        static System.Threading.Timer hourly; // held so it is not collected
        static TimeSpan cpu0; static DateTime at0; static readonly int[] gc0 = new int[3];

        // A timer handler that names itself and is timed: timer.Tick += Perf.Tick("bar.tick", Tick);
        public static EventHandler Tick(string name, Action work) { return (s, e) => Run(name, work); }

        public static void Run(string name, Action work)
        {
            string before = Program.Mark;
            Program.Mark = name;
            long t0 = Stopwatch.GetTimestamp();
            try { work(); }
            finally
            {
                Record(name, (Stopwatch.GetTimestamp() - t0) * 1000000 / Stopwatch.Frequency);
                if (Program.Mark == name) Program.Mark = before;
            }
        }

        // us: microseconds. Runs are summed exactly: most UI jobs take well under a millisecond, and rounding each run to
        // whole milliseconds counted them as nothing.
        static void Record(string name, long us)
        {
            long ms = us / 1000;
            lock (gate)
            {
                Job j;
                if (!jobs.TryGetValue(name, out j)) jobs[name] = j = new Job();
                j.N++; j.Us += us; if (ms > j.Max) j.Max = ms; if (ms > 50) j.Over50++;
            }
        }

        // Times parts of a job without wrapping each in a lambda: long t = Perf.Now(); ...; t = Perf.Lap("x:part", t);
        public static long Now() { return Stopwatch.GetTimestamp(); }
        public static long Lap(string name, long since)
        {
            long now = Stopwatch.GetTimestamp();
            Record(name, (now - since) * 1000000 / Stopwatch.Frequency);
            return now;
        }

        // Work off the UI thread, timed in CPU of the thread running it (Windows counts that in clock ticks of ~15.6 ms, so
        // single runs are coarse; the totals over many runs are what count). Listed in the PERF line under "background".
        // Work timed inside other timed work is counted in the outer one only.
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
        [ThreadStatic] static int bgDepth;
        public static void Bg(string name, Action work)
        {
            if (bgDepth > 0) { work(); return; }
            long c, e, k0, u0, k1, u1; IntPtr t = GetCurrentThread();
            GetThreadTimes(t, out c, out e, out k0, out u0);
            bgDepth++;
            try { work(); }
            finally { bgDepth--; GetThreadTimes(t, out c, out e, out k1, out u1); Record("bg." + name, (k1 - k0 + u1 - u0) / 10); }
        }

        public static void Count(string name)
        {
            lock (gate) { int n; counts.TryGetValue(name, out n); counts[name] = n + 1; }
        }

        // Long-lived threads name themselves so the PERF line can show where background CPU goes (Windows lists threads by id only).
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> threadNames = new System.Collections.Concurrent.ConcurrentDictionary<int, string>();
        static readonly Dictionary<int, double> threadCpu0 = new Dictionary<int, double>();
        public static void NameThread(string name) { threadNames[(int)GetCurrentThreadId()] = name; }


        // CPU seconds per named thread since the last report. Unnamed threads are summed by the module their thread starts in:
        // "other:clr" is managed code (thread pool, Task.Run, unnamed threads of ours), "other:ntdll" the Windows thread pool
        // (COM, WinRT and audio callbacks, timers), anything else that module's own threads.
        static string ThreadReport(Process p)
        {
            var sums = new Dictionary<string, double>();
            List<KeyValuePair<long, KeyValuePair<long, string>>> mods = null;
            var seen = new HashSet<int>();
            foreach (ProcessThread t in p.Threads)
            {
                seen.Add(t.Id);
                double ms;
                try { ms = t.TotalProcessorTime.TotalMilliseconds; } catch { continue; }
                double before; threadCpu0.TryGetValue(t.Id, out before); threadCpu0[t.Id] = ms;
                string name;
                if (!threadNames.TryGetValue(t.Id, out name))
                {
                    if (!startModule.TryGetValue(t.Id, out name))
                    {
                        if (mods == null) mods = Modules(p);
                        startModule[t.Id] = name = "other:" + StartModule(t.Id, mods);
                    }
                }
                double s; sums.TryGetValue(name, out s); sums[name] = s + (ms - before);
            }
            // Thread ids are reused: forget what was learnt about threads that have exited.
            foreach (int gone in startModule.Keys.Where(id => !seen.Contains(id)).ToList()) startModule.Remove(gone);
            foreach (int gone in threadCpu0.Keys.Where(id => !seen.Contains(id)).ToList()) threadCpu0.Remove(gone);
            foreach (int gone in threadNames.Keys.Where(id => !seen.Contains(id)).ToList()) { string n; threadNames.TryRemove(gone, out n); }
            return string.Join(", ", sums.OrderByDescending(kv => kv.Value).Where(kv => kv.Value >= 500).Select(kv => kv.Key + "=" + (kv.Value / 1000).ToString("0.0") + "s"));
        }

        static readonly Dictionary<int, string> startModule = new Dictionary<int, string>(); // report thread only

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr OpenThread(int access, bool inherit, int id);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [System.Runtime.InteropServices.DllImport("ntdll.dll")] static extern int NtQueryInformationThread(IntPtr thread, int cls, out IntPtr info, int size, IntPtr ret);

        static List<KeyValuePair<long, KeyValuePair<long, string>>> Modules(Process p)
        {
            var l = new List<KeyValuePair<long, KeyValuePair<long, string>>>();
            try
            {
                p.Refresh();
                foreach (ProcessModule m in p.Modules)
                    l.Add(new KeyValuePair<long, KeyValuePair<long, string>>(m.BaseAddress.ToInt64(), new KeyValuePair<long, string>(m.BaseAddress.ToInt64() + m.ModuleMemorySize, System.IO.Path.GetFileNameWithoutExtension(m.ModuleName).ToLowerInvariant())));
            }
            catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            return l;
        }

        static string StartModule(int id, List<KeyValuePair<long, KeyValuePair<long, string>>> mods)
        {
            IntPtr h = OpenThread(0x0040, false, id); // THREAD_QUERY_INFORMATION
            if (h == IntPtr.Zero) return "?";
            try
            {
                IntPtr start;
                if (NtQueryInformationThread(h, 9, out start, IntPtr.Size, IntPtr.Zero) != 0) return "?"; // ThreadQuerySetWin32StartAddress
                long a = start.ToInt64();
                foreach (var m in mods) if (a >= m.Key && a < m.Value.Key) return m.Value.Value;
                return "?";
            }
            finally { CloseHandle(h); }
        }

        public static void Stall(long ms) { lock (gate) { stalls++; stallMs += ms; } }
        public static void Slow(long ms) { lock (gate) { slows++; slowMs += ms; } }

        // Called once, on the UI thread, after the main windows exist.
        public static void Start()
        {
            Application.AddMessageFilter(new Labeler());
            Application.Idle += (s, e) => Program.Mark = "idle";
            try { var p = Process.GetCurrentProcess(); cpu0 = p.TotalProcessorTime; ThreadReport(p); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
            NameThread("UI");
            at0 = DateTime.UtcNow;
            hourly = new System.Threading.Timer(_ => Report(), null, TimeSpan.FromMinutes(10), TimeSpan.FromHours(1)); // the first after 10 minutes, for quick feedback after a start
        }

        static void Report()
        {
            try
            {
                Dictionary<string, Job> j; Dictionary<string, int> c; int st, sl; long stMs, slMs;
                lock (gate)
                {
                    j = jobs; c = counts; st = stalls; sl = slows; stMs = stallMs; slMs = slowMs;
                    jobs = new Dictionary<string, Job>(); counts = new Dictionary<string, int>(); stalls = slows = 0; stallMs = slowMs = 0;
                }
                Process proc = Process.GetCurrentProcess();
                TimeSpan cpu = proc.TotalProcessorTime; DateTime now = DateTime.UtcNow;
                string threads = ThreadReport(proc);
                int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
                string gc = "gc " + (g0 - gc0[0]) + "/" + (g1 - gc0[1]) + "/" + (g2 - gc0[2]) + " (gen0/1/2), managed heap " + (GC.GetTotalMemory(false) >> 20) + " MB";
                gc0[0] = g0; gc0[1] = g1; gc0[2] = g2;
                double wall = (now - at0).TotalMilliseconds, used = (cpu - cpu0).TotalMilliseconds;
                cpu0 = cpu; at0 = now;
                string top = string.Join("; ", j.Where(kv => !kv.Key.StartsWith("bg.")).OrderByDescending(kv => kv.Value.Us).Take(60)
                    .Select(kv => kv.Key + " n=" + kv.Value.N + " >50ms=" + kv.Value.Over50 + " total=" + kv.Value.Us / 1000 + "ms max=" + kv.Value.Max + "ms"));
                string bg = string.Join("; ", j.Where(kv => kv.Key.StartsWith("bg.")).OrderByDescending(kv => kv.Value.Us).Take(12)
                    .Select(kv => kv.Key.Substring(3) + " n=" + kv.Value.N + " cpu=" + kv.Value.Us / 1000 + "ms"));
                if (bg.Length > 0) top += "; background (cpu): " + bg;
                string cnt = string.Join(", ", c.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value));
                Program.Log(string.Format("PERF {0:0} min: stalls {1} ({2} ms), slow {3} ({4} ms), cpu {5:0.0}% of one core, working set {8} MB, {10}; threads: {9}; counts: {6}; jobs: {7}",
                    wall / 60000, st, stMs, sl, slMs, wall > 0 ? used / wall * 100 : 0, cnt, top, proc.WorkingSet64 >> 20, threads, gc));
            }
            catch (Exception ex) { Program.Log(ex); }
        }

        // Names the window and kind of each UI message as it is dispatched: "paint TopBar", "invoke DockForm", "timer".
        sealed class Labeler : IMessageFilter
        {
            readonly Dictionary<Type, string>[] names = { new Dictionary<Type, string>(), new Dictionary<Type, string>(), new Dictionary<Type, string>(), new Dictionary<Type, string>(), new Dictionary<Type, string>() };
            static readonly string[] kinds = { "timer", "paint", "mouse", "key", "invoke" };

            public bool PreFilterMessage(ref Message m)
            {
                int msg = m.Msg, k;
                if (msg == 0x113) k = 0;                          // WM_TIMER
                else if (msg == 0x0F) k = 1;                      // WM_PAINT
                else if (msg >= 0x200 && msg <= 0x20E) k = 2;     // mouse
                else if (msg >= 0x100 && msg <= 0x109) k = 3;     // keyboard
                else if (msg >= 0xC000 && msg <= 0xFFFF) k = 4;   // registered messages: BeginInvoke and friends
                else return false;
                Control c = Control.FromHandle(m.HWnd);
                if (c == null) { Program.Mark = kinds[k]; return false; }
                Type t = c.GetType(); string s;
                if (!names[k].TryGetValue(t, out s)) names[k][t] = s = kinds[k] + " " + t.Name;
                Program.Mark = s;
                return false;
            }
        }
    }
}
