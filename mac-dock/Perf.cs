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
        sealed class Job { public int N, Over50; public long Ms, Max; }

        static readonly object gate = new object();
        static Dictionary<string, Job> jobs = new Dictionary<string, Job>();
        static Dictionary<string, int> counts = new Dictionary<string, int>();
        static int stalls, slows; static long stallMs, slowMs;
        static System.Threading.Timer hourly; // held so it is not collected
        static TimeSpan cpu0; static DateTime at0;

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
                Record(name, (Stopwatch.GetTimestamp() - t0) * 1000 / Stopwatch.Frequency);
                if (Program.Mark == name) Program.Mark = before;
            }
        }

        static void Record(string name, long ms)
        {
            lock (gate)
            {
                Job j;
                if (!jobs.TryGetValue(name, out j)) jobs[name] = j = new Job();
                j.N++; j.Ms += ms; if (ms > j.Max) j.Max = ms; if (ms > 50) j.Over50++;
            }
        }

        public static void Count(string name)
        {
            lock (gate) { int n; counts.TryGetValue(name, out n); counts[name] = n + 1; }
        }

        public static void Stall(long ms) { lock (gate) { stalls++; stallMs += ms; } }
        public static void Slow(long ms) { lock (gate) { slows++; slowMs += ms; } }

        // Called once, on the UI thread, after the main windows exist.
        public static void Start()
        {
            Application.AddMessageFilter(new Labeler());
            Application.Idle += (s, e) => Program.Mark = "idle";
            try { cpu0 = Process.GetCurrentProcess().TotalProcessorTime; } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); }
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
                TimeSpan cpu = Process.GetCurrentProcess().TotalProcessorTime; DateTime now = DateTime.UtcNow;
                double wall = (now - at0).TotalMilliseconds, used = (cpu - cpu0).TotalMilliseconds;
                cpu0 = cpu; at0 = now;
                string top = string.Join("; ", j.OrderByDescending(kv => kv.Value.Ms).Take(10)
                    .Select(kv => kv.Key + " n=" + kv.Value.N + " >50ms=" + kv.Value.Over50 + " total=" + kv.Value.Ms + "ms max=" + kv.Value.Max + "ms"));
                string cnt = string.Join(", ", c.OrderBy(kv => kv.Key).Select(kv => kv.Key + "=" + kv.Value));
                Program.Log(string.Format("PERF {0:0} min: stalls {1} ({2} ms), slow {3} ({4} ms), cpu {5:0.0}% of one core; counts: {6}; jobs: {7}",
                    wall / 60000, st, stMs, sl, slMs, wall > 0 ? used / wall * 100 : 0, cnt, top));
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
