// Per-app island styles: a glow colour while an app is playing media or is the active window.
// Setting (dock.txt): island-style-apps, "process=RRGGBB" separated by '|'.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace MacDock
{
    static class AppStyles
    {
        public static readonly string[] Names = { "Green", "Blue", "Purple", "Pink", "Red", "Orange", "Yellow", "Teal" };
        public static readonly string[] Colors = { "30D158", "0A84FF", "BF5AF2", "FF375F", "FF453A", "FF9F0A", "FFD60A", "64D2FF" };

        static volatile object current; // boxed Color, or null
        public static Color? Current { get { object c = current; return c == null ? (Color?)null : (Color)c; } }

        public static List<KeyValuePair<string, string>> List()
        {
            var list = new List<KeyValuePair<string, string>>();
            string v = SetCfg.Get("island-style-apps") ?? "spotify=30D158";
            foreach (string part in v.Split('|'))
            {
                int eq = part.LastIndexOf('=');
                if (eq > 0) list.Add(new KeyValuePair<string, string>(part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim()));
            }
            return list;
        }

        public static void Save(List<KeyValuePair<string, string>> list)
        {
            var parts = new List<string>();
            foreach (var kv in list) parts.Add(kv.Key + "=" + kv.Value);
            SetCfg.Set("island-style-apps", string.Join("|", parts.ToArray()), false);
        }


        // Process.ProcessName reads a snapshot of every process and thread on the PC (~15 ms of CPU and a lot of garbage);
        // this runs every second, so the name comes from the image path and is kept while the same process is in front.
        static uint frontPid; static string frontName;
        static string FrontName(uint pid)
        {
            if (pid == 0) return null;
            if (pid == frontPid) return frontName;
            string exe = DockForm.ProcessPath(pid);
            if (exe == null) return null; // not kept: asked again next time
            frontPid = pid; frontName = System.IO.Path.GetFileNameWithoutExtension(exe);
            return frontName;
        }

        // Playing media wins over the active window.
        public static void Poll(bool on)
        {
            if (!on) { current = null; return; }
            var list = List();
            string source = Feed.Media != null && Feed.Media.Playing ? MediaFeed.SourceId : null;
            string match = null;
            if (source != null)
                foreach (var kv in list)
                    if (source.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0) { match = kv.Value; break; }
            if (match == null)
            {
                uint pid;
                Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
                string name = FrontName(pid);
                if (name != null)
                    foreach (var kv in list)
                        if (string.Equals(name, kv.Key, StringComparison.OrdinalIgnoreCase)) { match = kv.Value; break; }
            }
            int rgb;
            if (match != null && int.TryParse(match, System.Globalization.NumberStyles.HexNumber, null, out rgb))
                current = Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
            else current = null;
        }
    }
}
