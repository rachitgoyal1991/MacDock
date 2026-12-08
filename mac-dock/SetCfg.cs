// Settings storage: "@key value" lines in dock.txt (SetCfg), split out of Settings.cs.

// MacDock settings window: a dark, macOS "System Settings"-style page (sidebar + grouped rows).
//
// Launcher options are stored as "@key value" lines in dock.txt (the same file the dock reads), so changes made here
// are picked up by the running dock (the taskbar option applies at once) and by the next start (the rest).
// The last sidebar section holds Windows-level settings: links into the Settings app and a few registry toggles.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDock
{
    // ---------- dock.txt directives ----------

    static class SetCfg
    {
        static readonly object gate = new object();

        static bool IsKey(string line, string key)
        {
            string t = line.Trim();
            if (!t.StartsWith("@")) return false;
            t = t.Substring(1);
            if (!t.StartsWith(key, StringComparison.OrdinalIgnoreCase)) return false;
            if (t.Length == key.Length) return true;
            char c = t[key.Length];
            return c == ' ' || c == '=' || c == '\t';
        }

        // The bar, dock and panels ask for settings many times a second. Answers are remembered until dock.txt's
        // timestamp or size changes (one cheap stat per call instead of reading and parsing the file).
        static readonly object memoGate = new object();
        static readonly Dictionary<string, string> memo = new Dictionary<string, string>();
        static long memoTicks = -1, memoLen = -1; static int memoAt;
        public static volatile int Version; // bumped by every save made here
        static void ForgetMemo() { lock (memoGate) { memo.Clear(); memoTicks = -1; memoLen = -1; Version++; } }

        // The last value read for each key: a save replaces dock.txt, and a read in that moment must not look like "not set"
        // (the weather widget would fall back to another city and show "Loading").
        static readonly Dictionary<string, string> last = new Dictionary<string, string>();
        static string Last(string key) { lock (memoGate) { string v; return last.TryGetValue(key, out v) ? v : null; } }

        public static string Get(string key)
        {
            try
            {
                int now = Environment.TickCount;
                long ticks, len;
                lock (memoGate)
                {
                    string hit;
                    if (memoTicks >= 0 && unchecked(now - memoAt) < 500 && memo.TryGetValue(key, out hit)) return hit; // stat at most ~2x a second (saves made here clear the memo at once)
                }
                var fi = new FileInfo(AppPaths.Config);
                if (!fi.Exists) return Last(key);
                ticks = fi.LastWriteTimeUtc.Ticks; len = fi.Length;
                lock (memoGate)
                {
                    if (ticks != memoTicks || len != memoLen) { memo.Clear(); memoTicks = ticks; memoLen = len; }
                    memoAt = now;
                    string hit;
                    if (memo.TryGetValue(key, out hit)) return hit;
                }
                string found = null;
                foreach (string raw in File.ReadAllLines(AppPaths.Config))
                {
                    if (!IsKey(raw, key)) continue;
                    string t = raw.Trim().Substring(1 + key.Length);
                    int eq = t.IndexOf('=');
                    found = (eq >= 0 ? t.Substring(eq + 1) : t).Trim();
                }
                lock (memoGate) { if (ticks == memoTicks && len == memoLen) memo[key] = found; last[key] = found; }
                return found;
            }
            catch { return Last(key); }
        }

        public static bool GetBool(string key, bool def)
        {
            string v = Get(key);
            if (v == null) return def;
            v = v.ToLowerInvariant();
            return !(v == "off" || v == "false" || v == "no" || v == "0");
        }

        public static event Action<string> Saved;
        public static void SetBool(string key, bool on) { Set(key, on ? "on" : "off", false); var saved = Saved; if (saved != null) saved(key); }

        // value == null removes the line. useEquals writes "@key = value", otherwise "@key value".
        public static void Set(string key, string value, bool useEquals)
        {
            lock (gate)
            {
                // Readers (this dock's other threads, scanners) can hold dock.txt for a moment: try again before telling the user.
                for (int attempt = 1; ; attempt++)
                try
                {
                    lock (SettingsStore.Gate) // read and write as one step, so no other save lands in between
                    {
                    string[] have = SettingsStore.ReadSettled(AppPaths.Config);
                    if (have == null && File.Exists(AppPaths.Config)) { Program.Log("dock.txt is blank: not saving " + key + " over it"); return; }
                    List<string> lines = have == null ? new List<string>() : have.ToList();
                    string newLine = value == null ? null : (useEquals ? "@" + key + " = " + value : "@" + key + " " + value);

                    int first = -1;
                    for (int i = lines.Count - 1; i >= 0; i--)
                    {
                        if (!IsKey(lines[i], key)) continue;
                        lines.RemoveAt(i);
                        first = i;
                    }
                    if (newLine != null)
                    {
                        if (first < 0)
                        {
                            // Before the first pin, after the leading comments and options.
                            first = lines.Count;
                            for (int i = 0; i < lines.Count; i++)
                            {
                                string t = lines[i].Trim();
                                if (t.Length == 0 || t.StartsWith("#") || t.StartsWith("@")) continue;
                                first = i;
                                break;
                            }
                        }
                        lines.Insert(first, newLine);
                    }
                    SettingsStore.WriteLines(AppPaths.Config, lines, new UTF8Encoding(true));
                    ForgetMemo();
                    return;
                    }
                }
                catch (Exception ex)
                {
                    if (ex is IOException && attempt < 40) { System.Threading.Thread.Sleep(50); continue; }
                    MacBox.Show("Could not save settings:\n" + ex.Message, "MacDock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }
        }
    }

    // ---------- colours and small helpers ----------

}
