// The backup .zip made in Settings > General, and putting one back.
//
// In the zip: dock.txt, iconmap.txt and icons/ (all that older versions wrote), data/<file> for every other settings file, and the
// folders below. Left out: the LocalSend key, the icon site key and web calendar addresses, caches, logs and anything over 20 MB.
// A restore is only unpacked while MacDock runs, because the running code would write its own copies back; SettingsStore.Start
// puts the files in place at the next start.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace MacDock
{
    static class SettingsBackup
    {
        internal const long Largest = 20L << 20, LargestBack = 10 * Largest; // back: a safety copy holds bigger files too
        const string Photo = "profile-photo.png", Pending = "restore-pending", ReceiveFolder = "localsend-folder.txt";
        static readonly string[] Folders = { "icons", "custom-pack", "fonts", "lang" };
        // What MacDock is in the middle of on this PC; put back later or elsewhere it would undo a change that was never made.
        // dismissed.txt has this PC's notification numbers; elsewhere they would hide new notifications.
        static readonly string[] State = { "pcmanager-auto.txt", "pcmanager-gameboost.txt", "pcmanager-gamednd.txt", "dismissed.txt" };
        static readonly object staging = new object();

        static bool Saved(string name)
        {
            return name.Equals(Photo, StringComparison.OrdinalIgnoreCase) || (SettingsStore.IsSetting(name) && !State.Contains(name, StringComparer.OrdinalIgnoreCase));
        }

        // ---- secrets in dock.txt ----

        // The name of the secret on this line, or null.
        static string Secret(string line)
        {
            string t = line.Trim();
            if (t.StartsWith("@macosicons-key", StringComparison.OrdinalIgnoreCase)) return "key";
            return t.StartsWith("@island-ics", StringComparison.OrdinalIgnoreCase) && t.Contains("://") ? "calendar" : null; // a file path is not one
        }

        // What this PC is in the middle of: a running Focus and its end, and a battery level to put back.
        static readonly string[] Now = { "@focus-until", "@focus-mode", "@island-dnd-until", "@" + BatterySaver.LevelKey, "@" + BatterySaver.OwedKey };
        static bool Current(string line) { return Now.Any(k => line.Trim().StartsWith(k, StringComparison.OrdinalIgnoreCase)); }

        // Also without what Switch automatically did last on this PC: after a restore it looks afresh.
        internal static string[] WithoutSecrets(IEnumerable<string> lines) { return lines.Where(l => Secret(l) == null && !Current(l) && !l.Trim().StartsWith("@" + AutoTheme.LastKey, StringComparison.OrdinalIgnoreCase)).ToArray(); }

        // The restored dock.txt with this PC's own secrets where the backup has none, and always with this PC's current state.
        internal static string[] KeepSecrets(string[] restored, IEnumerable<string> current)
        {
            var have = new HashSet<string>(restored.Select(Secret));
            if (restored.Any(l => l.Trim().StartsWith("@island-ics", StringComparison.OrdinalIgnoreCase))) have.Add("calendar"); // the backup has a file there
            return current.Where(l => Current(l) || (Secret(l) != null && !have.Contains(Secret(l)))).Concat(restored.Where(l => !Current(l))).ToArray();
        }

        // ---- making one ----

        // Entry name and file, for everything a backup holds.
        internal static List<KeyValuePair<string, string>> Files(string dataDir)
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (string f in Directory.GetFiles(dataDir))
            {
                string name = Path.GetFileName(f), low = name.ToLowerInvariant();
                if (Saved(name)) list.Add(new KeyValuePair<string, string>(low == "dock.txt" || low == "iconmap.txt" ? low : "data/" + name, f));
            }
            foreach (string folder in Folders)
            {
                string dir = Path.Combine(dataDir, folder);
                if (!Directory.Exists(dir)) continue;
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    list.Add(new KeyValuePair<string, string>(folder + f.Substring(dir.Length).Replace('\\', '/'), f));
            }
            return list;
        }

        // Returns the names of files left out because of their size. everything: a safety copy that stays on this PC, secrets included.
        internal static List<string> Write(string zipPath, string dataDir, bool everything)
        {
            var big = new List<string>();
            string tmp = zipPath + ".tmp"; // a failed backup never costs an earlier one its place
            try
            {
                using (var z = new ZipArchive(new FileStream(tmp, FileMode.Create), ZipArchiveMode.Create))
                    foreach (var f in Files(dataDir))
                    {
                        if (!everything && new FileInfo(f.Value).Length > Largest) { big.Add(Path.GetFileName(f.Value)); continue; }
                        if (f.Key == "dock.txt" && !everything)
                        {
                            string[] lines = SettingsStore.ReadSettled(f.Value) ?? new string[0];
                            using (var w = new StreamWriter(z.CreateEntry(f.Key).Open(), new UTF8Encoding(true)))
                                foreach (string l in WithoutSecrets(lines)) w.WriteLine(l);
                        }
                        else Add(z, f.Key, f.Value);
                    }
                if (File.Exists(zipPath)) File.Delete(zipPath);
                File.Move(tmp, zipPath);
            }
            catch { try { File.Delete(tmp); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); } throw; }
            return big;
        }

        static void Add(ZipArchive z, string entry, string file)
        {
            // Only settings are saved under the gate: packing a big font must not keep a save on the UI thread waiting.
            object gate = entry.IndexOf('/') < 0 || entry.StartsWith("data/") ? SettingsStore.Gate : z;
            for (int attempt = 1; ; attempt++)
            {
                try { lock (gate) { z.CreateEntryFromFile(file, entry); return; } }
                catch (IOException) { if (attempt >= 20) { if (!File.Exists(file)) return; throw; } } // being written, or gone; the file is opened before the entry is made
                System.Threading.Thread.Sleep(50);
            }
        }

        // ---- putting one back ----

        // Where an entry goes inside the data folder, or null for anything that is not a settings file.
        internal static string Destination(string entry)
        {
            string[] parts = (entry ?? "").Replace('\\', '/').Split('/');
            char[] bad = Path.GetInvalidFileNameChars();
            if (parts.Any(p => p.Length == 0 || p.EndsWith(".") || p.EndsWith(" ") || p.IndexOfAny(bad) >= 0)) return null; // also "..", "C:" and folders
            if (parts.Length == 1) return parts[0] == "dock.txt" || parts[0] == "iconmap.txt" ? parts[0] : null;
            if (parts[0] == "data") return parts.Length == 2 && Saved(parts[1]) ? parts[1] : null;
            return Folders.Contains(parts[0], StringComparer.OrdinalIgnoreCase) ? string.Join("\\", parts) : null;
        }

        // Unpacks a backup beside the live files and saves those as they are now to "safety". Returns how many files the next start will
        // put in place; 0 when the zip has none, and then nothing is changed.
        internal static int Stage(string zipPath, string dataDir, string safety)
        {
            lock (staging) return StageOne(zipPath, dataDir, safety); // two at once would mix their files
        }

        static int StageOne(string zipPath, string dataDir, string safety)
        {
            string ready = Path.Combine(dataDir, Pending), tmp = ready + ".tmp", root = Path.GetFullPath(tmp) + "\\";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            try
            {
                using (ZipArchive z = ZipFile.OpenRead(zipPath))
                    foreach (ZipArchiveEntry en in z.Entries)
                    {
                        string name = Destination(en.FullName);
                        if (name == null || en.Length > LargestBack) continue;
                        string to = Path.GetFullPath(root + name);
                        if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // never outside the folder
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        en.ExtractToFile(to, true);
                        if (SettingsStore.IsSetting(name) && name.IndexOf('\\') < 0 && !SettingsStore.Readable(to)) File.Delete(to);
                    }
                // Received files must not go to a folder that only the other PC has.
                string receive = Path.Combine(tmp, ReceiveFolder);
                if (File.Exists(receive) && !Directory.Exists(File.ReadAllText(receive).Trim())) File.Delete(receive);

                int n = Directory.Exists(tmp) ? Directory.GetFiles(tmp, "*", SearchOption.AllDirectories).Length : 0;
                if (n == 0) return 0;
                string dock = Path.Combine(tmp, "dock.txt"), live = Path.Combine(dataDir, "dock.txt");
                if (File.Exists(dock) && File.Exists(live))
                    File.WriteAllLines(dock, KeepSecrets(File.ReadAllLines(dock), SettingsStore.ReadSettled(live) ?? new string[0]), new UTF8Encoding(true));

                Directory.CreateDirectory(Path.GetDirectoryName(safety));
                Write(safety, dataDir, true);
                if (Directory.Exists(ready)) Directory.Delete(ready, true);
                Directory.Move(tmp, ready); // only a complete set ever has this name
                return n;
            }
            finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); }
        }

        // At start, before anything reads a setting. Each file leaves the folder as it goes in place, so a stop half-way carries on at the
        // next start. Returns the files that could not be put back; they are dropped, or they would undo later changes at some other start.
        internal static List<string> Apply(string dataDir)
        {
            var failed = new List<string>();
            string from = Path.Combine(dataDir, Pending);
            if (!Directory.Exists(from)) return failed;
            foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string name = f.Substring(from.Length + 1), to = Path.Combine(dataDir, name);
                for (int attempt = 1; ; attempt++)
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        if (File.Exists(to)) File.Replace(f, to, null); else File.Move(f, to);
                        break;
                    }
                    catch (Exception e)
                    {
                        if (e is IOException && attempt < 10) { System.Threading.Thread.Sleep(50); continue; }
                        Program.Log("Restore " + name + ": " + e.Message);
                        failed.Add(name);
                        break;
                    }
            }
            Directory.Delete(from, true);
            Program.Log("Restored settings from a backup, " + failed.Count + " failed");
            return failed;
        }
    }
}
