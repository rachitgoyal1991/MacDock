// Translations. Text is written in English in the code and passed through Loc.T; a plain text file per language maps it:
//   %LOCALAPPDATA%\MacDock\lang\de.txt  (or de-DE.txt, or lang\ next to MacDock.exe)
//   # comment
//   Open MacDock at login = MacDock bei der Anmeldung öffnen
// The language is "@language de" in dock.txt, else Windows' display language. Without a file nothing changes.
// Settings rows, section heads and notes go through Loc.T today; other surfaces can adopt it one string at a time.
// Scripts the UI font lacks (CJK, Devanagari...) also need Typography.FontFor where the text is drawn.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MacDock
{
    static class Loc
    {
        static Dictionary<string, string> table;
        static readonly object gate = new object();

        public static string T(string english)
        {
            if (string.IsNullOrEmpty(english)) return english;
            Dictionary<string, string> t = Table;
            string s;
            return t.Count > 0 && t.TryGetValue(english, out s) ? Typography.Safe(s) : english;
        }

        // For tests and a language change: read the files again next time.
        internal static void Reset(Dictionary<string, string> with = null) { lock (gate) table = with; }

        static Dictionary<string, string> Table
        {
            get
            {
                lock (gate)
                {
                    if (table == null) table = Load();
                    return table;
                }
            }
        }

        static Dictionary<string, string> Load()
        {
            var t = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                string lang = (SetCfg.Get("language") ?? CultureInfo.CurrentUICulture.Name).Trim();
                if (lang.Length == 0 || lang.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return t;
                string two = lang.Split('-')[0];
                foreach (string dir in new[] { Path.Combine(AppPaths.DataDir, "lang"), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "lang") })
                    foreach (string name in new[] { lang, two })
                    {
                        string f = Path.Combine(dir, name + ".txt");
                        if (!File.Exists(f)) continue;
                        Parse(File.ReadAllLines(f), t);
                        Program.Log("language: " + t.Count + " strings from " + f);
                        return t;
                    }
            }
            catch (Exception ex) { Program.Log("language: " + ex.Message); }
            return t;
        }

        // "English = Translation" per line; '#' starts a comment line; the last " = " splits, so English text may contain '='.
        internal static void Parse(IEnumerable<string> lines, Dictionary<string, string> into)
        {
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int at = line.LastIndexOf(" = ", StringComparison.Ordinal);
                if (at <= 0) continue;
                string en = line.Substring(0, at).Trim(), tr = line.Substring(at + 3).Trim();
                if (en.Length > 0 && tr.Length > 0) into[en] = tr;
            }
        }
    }
}
