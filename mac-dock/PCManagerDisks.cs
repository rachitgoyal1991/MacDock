// Storage cleaner for every fixed drive, on the Storage page. A scan only reads. What it offers goes to that drive's
// Recycle Bin (only emptying the bin is for good), nothing is ticked for you, and Boost never touches any of it.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace MacDock
{
    sealed class PcGroup { public string Name, Note; public bool Bin, Picked; public long Bytes; public volatile List<PcFile> Files = new List<PcFile>(); }
    sealed class PcScan
    {
        public string Root;
        public volatile bool Cancel, Done, Partial;
        public volatile int Seen;
        public List<PcGroup> Groups = new List<PcGroup>();
        public List<PcFile> Large = new List<PcFile>();
        public readonly long[] Kinds = new long[4]; // media, documents, apps, archives
    }

    static partial class PcData
    {
        // Fixed drives only: removable and network drives have no Recycle Bin to fall back on.
        public static bool Cleanable(string root)
        {
            try { var d = new DriveInfo(root); // not the small system partition, and not a cloud drive that poses as a local one (those aren't NTFS)
                return d.IsReady && d.DriveType == DriveType.Fixed && d.TotalSize > 1L << 30 && (d.DriveFormat == "NTFS" || d.DriveFormat == "ReFS"); }
            catch (ArgumentException) { return false; }
            catch (IOException) { return false; }
        }

        static bool Under(string path, string dir)
        {
            return !string.IsNullOrEmpty(dir) && (path.TrimEnd((char)92) + (char)92).StartsWith(dir.TrimEnd((char)92) + (char)92, StringComparison.OrdinalIgnoreCase);
        }

        // Folders a drive scan never enters.
        static bool OffLimits(DirectoryInfo d)
        {
            if ((d.Attributes & FileAttributes.ReparsePoint) != 0) return true;
            if ((d.Attributes & (FileAttributes.System | FileAttributes.Hidden)) != 0) return true;
            if (d.Name.StartsWith(".")) return true; // tools keep their own data in these
            if (new[] { "$Recycle.Bin", "System Volume Information", "Recovery", "Config.Msi", "Windows.old", "ProgramData", "AppData", "SteamLibrary", "node_modules" }.Contains(d.Name, StringComparer.OrdinalIgnoreCase)) return true;
            var no = new[] { Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), AppPaths.DataDir, AppDomain.CurrentDomain.BaseDirectory };
            return no.Any(n => Under(d.FullName, n));
        }

        static int Kind(string e)
        {
            string[] groups = { ".jpg .jpeg .png .heic .gif .raw .psd .mp4 .mov .mkv .avi .webm .mp3 .wav .flac .m4a", ".pdf .doc .docx .xls .xlsx .ppt .pptx .txt .md", ".exe .dll .msi .sys .msix .appx", ".zip .rar .7z .iso .tar .gz" };
            if (e.Length < 2) return -1;
            for (int i = 0; i < groups.Length; i++) if ((groups[i] + " ").Contains(e + " ")) return i;
            return -1;
        }

        public static void ScanDrive(PcScan s)
        {
            var temp = new PcGroup { Name = "Temp folders", Note = "In Temp or tmp at the top of the drive, over a week old" };
            var left = new PcGroup { Name = "Leftover temporary files", Note = ".tmp, .dmp and .chk files over a week old" };
            var setups = new PcGroup { Name = "Old installers in Downloads", Note = "Setup files and disc images over 30 days old. Check before ticking" };
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            var large = new List<PcFile>();
            var clock = Stopwatch.StartNew();
            var todo = new Stack<DirectoryInfo>();
            todo.Push(new DirectoryInfo(s.Root));
            while (todo.Count > 0 && !s.Cancel)
            {
                if (clock.Elapsed.TotalSeconds > 180) { s.Partial = true; break; }
                DirectoryInfo d = todo.Pop();
                FileInfo[] files = null; DirectoryInfo[] subs = null;
                try { files = d.GetFiles(); subs = d.GetDirectories(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (files == null || subs == null) continue;
                // a source project is left alone altogether
                if (subs.Any(x => x.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))) continue;
                foreach (DirectoryInfo sub in subs)
                    try { if (!OffLimits(sub)) todo.Push(sub); }
                    catch (IOException) { }
                string rel = d.FullName.Substring(Path.GetPathRoot(d.FullName).Length);
                string top = rel.Split((char)92)[0];
                bool inTemp = top.Equals("Temp", StringComparison.OrdinalIgnoreCase) || top.Equals("tmp", StringComparison.OrdinalIgnoreCase);
                bool inDownloads = Under(d.FullName, downloads) || top.Equals("Downloads", StringComparison.OrdinalIgnoreCase);
                foreach (FileInfo f in files)
                    try
                    {
                        s.Seen++;
                        if ((f.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Offline)) != 0) continue;
                        long n = f.Length;
                        int kind = Kind(f.Extension.ToLowerInvariant()); if (kind >= 0) s.Kinds[kind] += n;
                        var file = new PcFile { Path = f.FullName, Size = n };
                        if (n >= 100L << 20) large.Add(file);
                        string ext = f.Extension.ToLowerInvariant();
                        PcGroup into = null;
                        if (inTemp && Old(f, 168) && !Personal(f.FullName)) into = temp;
                        else if ((ext == ".tmp" || ext == ".dmp" || ext == ".chk") && Old(f, 168)) into = left;
                        else if (inDownloads && (ext == ".exe" || ext == ".msi" || ext == ".iso") && Old(f, 720)) into = setups;
                        if (into != null) { into.Files.Add(file); into.Bytes += n; }
                    }
                    catch (IOException) { }
            }
            var bin = new PcGroup { Name = "Recycle Bin", Note = "Deleted for good. This can't be undone", Bin = true };
            var info = new BinInfo { cbSize = Marshal.SizeOf(typeof(BinInfo)) };
            if (SHQueryRecycleBinW(s.Root, ref info) == 0) bin.Bytes = info.bytes;
            s.Groups = new[] { temp, left, setups, bin }.Where(g => g.Bytes > 0).ToList();
            s.Large = large.OrderByDescending(f => f.Size).Take(15).ToList();
            s.Done = true;
        }

        public static long CleanGroup(string root, PcGroup g, Action<long> each)
        {
            if (!Cleanable(root)) return 0;
            if (g.Bin) { long had = g.Bytes; if (SHEmptyRecycleBinW(IntPtr.Zero, root, 7) != 0) return 0; g.Bytes = 0; return had; }
            long moved = 0;
            var gone = new HashSet<PcFile>();
            foreach (PcFile f in g.Files)
                try
                {
                    if (!File.Exists(f.Path) || Protected(f.Path)) continue;
                    // not one that is open elsewhere
                    using (File.Open(f.Path, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                    Current = Path.GetFileName(f.Path);
                    if (!RecycleBin.Quiet(f.Path)) continue; // too big for the bin: stays
                    gone.Add(f); moved += f.Size; each(f.Size);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            // What stayed (in use, too big) stays listed.
            List<PcFile> left = g.Files.Where(f => !gone.Contains(f) && File.Exists(f.Path)).ToList();
            g.Bytes = left.Sum(f => f.Size); g.Files = left;
            return moved;
        }
    }

    sealed partial class PCManagerApp
    {
        PcScan disk;
        readonly List<Rectangle> freshRows = new List<Rectangle>();

        // asked once per drive, off the UI thread: a cloud drive can take long to answer
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> cleanable = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        bool CanClean(string root)
        {
            bool yes;
            if (cleanable.TryGetValue(root, out yes)) return yes;
            cleanable[root] = false;
            Work(null, () => cleanable[root] = PcData.Cleanable(root));
            return false;
        }

        void AddDrives(List<Item> l)
        {
            foreach (VolumeRow each in Volumes.Rows)
            {
                VolumeRow v = each;
                bool mine = disk != null && disk.Root == v.Root, scanning = mine && !disk.Done && !disk.Cancel, can = CanClean(v.Root);
                l.Add(new Item
                {
                    Key = "d" + v.Root, Sweep = scanning, Title = v.Title, Bar = v.Fraction, Warn = v.Fraction > 0.9,
                    Sub = scanning ? "Scanning…  " + SeenText() + " files" : Size_(v.Free) + " free of " + Size_(v.Total) + (can ? "" : "  ·  not cleaned here"),
                    Button = !can ? null : scanning ? "Cancel" : "Scan",
                    Run = !can ? (Action)null : () => { if (scanning) { disk.Cancel = true; disk = null; Invalidate(); } else ScanDisk(v.Root); }
                });
                if (mine && disk.Done) { int from = l.Count; AddFound(l, disk); for (int i = from; i < l.Count; i++) l[i].Fresh = true; }
            }
        }

        void AddFound(List<Item> l, PcScan s)
        {
            if (s.Partial) l.Add(new Item { Title = "Stopped after 3 minutes", Sub = "These are the results so far" });
            VolumeRow vol = Volumes.Rows.FirstOrDefault(r => r.Root == s.Root);
            if (vol != null)
            {
                string[] names = { "Media", "Documents", "Apps", "Archives" };
                var parts = new List<Tuple<string, long>>(); long counted = 0;
                for (int i = 0; i < names.Length; i++) { long n = Math.Max(0, Math.Min(s.Kinds[i], vol.Used - counted)); parts.Add(Tuple.Create(names[i], n)); counted += n; }
                parts.Add(Tuple.Create("Not sorted", Math.Max(0, vol.Used - counted)));
                l.Add(new Item { Donut = true, Drive = vol, Parts = parts });
            }
            // safest first, then the biggest
            var best = s.Groups.OrderBy(g => g.Bin ? 2 : g.Name.StartsWith("Old installers") ? 1 : 0).ThenByDescending(g => g.Bytes).Take(3).ToList();
            if (best.Count > 0) l.Add(Head("Recommended for " + s.Root));
            foreach (PcGroup each in best)
            {
                PcGroup g = each;
                string risk = g.Bin ? "Permanent: can't be undone" : g.Name.StartsWith("Old installers") ? "Check first" : "Low risk";
                l.Add(new Item { Key = "rec" + s.Root + g.Name, Title = g.Name, Sub = risk, Warn = g.Bin, Value = Size_(g.Bytes), Button = "Clean", Run = () => { foreach (PcGroup x in s.Groups) x.Picked = x == g; CleanDisk(s); } });
            }
            if (s.Groups.Count > 0) l.Add(Head("Everything found"));
            if (s.Groups.Count == 0) l.Add(new Item { Title = "Nothing to clean on " + s.Root });
            else
            {
                l.Add(new Item { Title = "Selected: " + Size_(s.Groups.Where(g => g.Picked).Sum(g => g.Bytes)), Button = "Clean", Run = () => CleanDisk(s) });
                foreach (PcGroup each in s.Groups)
                {
                    PcGroup g = each;
                    l.Add(new Item { Key = s.Root + g.Name, Title = g.Name, Sub = g.Note, Value = Size_(g.Bytes), Check = g.Picked, Flip = () => { if (Busy) return; g.Picked = !g.Picked; Invalidate(); } });
                }
            }
            if (s.Large.Count > 0) l.Add(Head("Largest files on " + s.Root));
            foreach (PcFile each in s.Large)
            {
                PcFile f = each;
                l.Add(new Item { Key = "L" + f.Path, Title = Path.GetFileName(f.Path), Sub = Path.GetDirectoryName(f.Path), Value = Size_(f.Size), Button = "Show", Run = () => Reveal(f.Path), Second = "Delete", Run2 = () => TrashFound(s, f) });
            }
        }

        // What is worth doing, from what is already known. Each one only leads to a button that asks first or opens a page.
        void AddRecommendations(List<Item> l)
        {
            var tips = new List<Item>();
            foreach (VolumeRow each in Volumes.Rows)
            {
                VolumeRow v = each;
                if (v.Fraction > 0.85 && CanClean(v.Root) && (disk == null || disk.Root != v.Root))
                    tips.Add(new Item { Key = "t" + v.Root, Title = v.Title + " is almost full", Sub = "Only " + Size_(v.Free) + " free. Scan it to see what takes the room", Button = "Scan", Run = () => ScanDisk(v.Root) });
            }
            long safe = junk == null ? 0 : junk.Where(j => j.Recommended).Sum(j => j.Bytes);
            if (safe > 50L << 20) tips.Add(new Item { Title = "Clear " + Size_(safe) + " of temporary files and caches", Sub = "Safe to remove; they are rebuilt when needed", Button = "Review", Run = () => Go(2) });
            if (disk != null && disk.Done)
            {
                PcScan s = disk;
                List<PcFile> stale = s.Large.Where(f => File.Exists(f.Path) && File.GetLastWriteTimeUtc(f.Path) < DateTime.UtcNow.AddDays(-180)).ToList();
                if (stale.Count > 0) tips.Add(new Item { Title = "Review " + stale.Count + " large files unchanged for 6 months", Sub = Size_(stale.Sum(f => f.Size)) + ". Listed under " + s.Root + " above; move them or delete ones you don't need" });
            }
            if (!PcData.StorageSenseOn) tips.Add(new Item { Title = "Turn on Storage Sense", Sub = "Windows then cleans temporary files by itself", Button = "Settings", Run = () => Settings_("ms-settings:storagesense") });
            l.Add(Head("Recommendations"));
            if (tips.Count == 0) l.Add(new Item { Title = "Nothing to suggest right now", Sub = "Scan a drive for more" });
            else l.AddRange(tips);
        }

        void ScanDisk(string root)
        {
            if (Busy || !PcData.Cleanable(root)) return;
            if (disk != null) disk.Cancel = true;
            PcScan s = disk = new PcScan { Root = root };
            var worker = new Thread(() =>
            {
                try { PcData.ScanDrive(s); }
                catch (Exception ex) { Program.Log(ex); s.Done = true; }
                try { BeginInvoke((Action)(() => { donut.Restart(); Animate(); Invalidate(); })); }
                catch (InvalidOperationException) { } // the window has gone
            }) { IsBackground = true, Priority = ThreadPriority.Lowest };
            worker.Start();
            seenShown = 0; Animate();
            Invalidate();
        }

        void CleanDisk(PcScan s)
        {
            if (Busy) return;
            List<PcGroup> picked = s.Groups.Where(g => g.Picked).ToList();
            if (picked.Count == 0) { status = "Nothing selected to clean."; Invalidate(); return; }
            string text = string.Join(", ", picked.Select(g => g.Name + " (" + Size_(g.Bytes) + ")").ToArray()) + " on " + s.Root + ".";
            if (picked.Any(g => !g.Bin)) text += " Files go to the Recycle Bin; any too big for it stay where they are.";
            if (picked.Any(g => g.Bin)) text += " The Recycle Bin on this drive is emptied: this can't be undone.";
            if (!Sure("Clean " + s.Root + "?", text, "Clean")) return;
            // emptying the bin goes first, so what this run moves there stays recoverable
            Start("Cleaning…", total => "Cleared " + Size_(total) + ". Files in use or too big for the Recycle Bin were left.", picked.OrderByDescending(g => g.Bin).Select(g => new Step
            {
                Name = g.Name,
                Work = step => { int n = 0; return PcData.CleanGroup(s.Root, g, size => { n++; step.Part = (double)n / Math.Max(1, g.Files.Count); step.Bytes += size; }); }
            }).ToList(), () => { s.Groups.RemoveAll(g => g.Picked && g.Bytes <= 0); junk = null; Invalidate(); });
        }

        void TrashFound(PcScan s, PcFile f)
        {
            if (Busy || !Sure("Move to Recycle Bin?", Path.GetFileName(f.Path) + " (" + Size_(f.Size) + "). If it is too big for the Recycle Bin, you are asked before it is deleted for good.", "Move to Bin")) return;
            ToBin(f, () => s.Large.Remove(f));
        }
    }
}
