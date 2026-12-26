// Every move to the Recycle Bin goes through here. Some places have no bin (network, some USB sticks), some files are too big
// for it, and it can be switched off: Windows then deletes for good, and can't be relied on to ask first. Tried on Windows 11
// 26300 with a file over the bin's limit and with one on a network path:
//  - SHFileOperation with NOCONFIRMATION deletes without asking, WANTNUKEWARNING or not; so does VisualBasic's DeleteFile;
//  - without NOCONFIRMATION it asks about the network file and about a folder, but not about a single file that is too big;
//  - IFileOperation tells beforehand that an item can't be recycled on the network, but not that it is too big.
// So MacDock works out itself whether an item fits (Fits), asks itself, and only then deletes for good.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MacDock
{
    static partial class RecycleBin
    {
        internal enum Sent { Done, ForGood, Cancelled, Failed } // ForGood: the person agreed to delete what the bin can't take
        internal enum Bin { In, NoRoom, Failed, Lost } // NoRoom: untouched, the bin can't take it. Lost: Windows deleted it all the same

        // Something the person asked for: to the bin; asks before anything is deleted for good. A failure is shown. Waits, so not
        // on the UI thread.
        public static Sent Delete(params string[] paths)
        {
            Sent sent;
            try { sent = Send(paths); } catch (Exception ex) { Program.Log(ex); sent = Sent.Failed; }
            if (sent == Sent.Failed)
                UpdateToast.Notify("Recycle Bin", (paths.Length == 1 ? "Couldn't move “" + Name(paths[0]) + "” to the Recycle Bin." : "Some items couldn't be moved to the Recycle Bin.") + " It may be open in another app.", 6);
            return sent;
        }

        static string Name(string path) { string n = Path.GetFileName(path.TrimEnd('\\')); return n.Length > 0 ? n : path; }
        static bool There(string path) { return File.Exists(path) || Directory.Exists(path); }

        internal static Func<string[], bool> Agree = AskForGood; // tests answer it themselves

        internal static Sent Send(params string[] paths)
        {
            var sent = Sent.Done;
            OnSta(() =>
            {
                // Each on its own: one that can't be recycled must not take the others along.
                var got = paths.Select(p => new KeyValuePair<string, Bin>(p, There(p) ? ToBin(p) : Bin.Failed)).ToList();
                string[] big = got.Where(g => g.Value == Bin.NoRoom).Select(g => g.Key).ToArray();
                bool agreed = big.Length > 0 && Agree(big);
                bool failed = got.Any(g => g.Value == Bin.Failed);
                if (agreed) foreach (string p in big) failed |= !DeleteForGood(p);
                sent = failed ? Sent.Failed : big.Length > 0 && !agreed ? Sent.Cancelled : agreed || got.Any(g => g.Value == Bin.Lost) ? Sent.ForGood : Sent.Done;
            });
            return sent;
        }

        // For automatic and bulk clean-up: to the bin, or left where it is. Never asks. True when it is in the bin.
        internal static bool Quiet(string path)
        {
            var got = Bin.Failed;
            OnSta(() => { if (There(path)) got = ToBin(path); });
            return got == Bin.In;
        }

        static bool AskForGood(string[] paths)
        {
            const string yes = "Delete for Good";
            string what = paths.Length == 1 ? "“" + Name(paths[0]) + "”" : paths.Length + " items";
            using (Bitmap logo = DockForm.Logo())
            using (var ask = new MacAlert("Delete " + what + " for good?",
                (paths.Length == 1 ? "It is" : "They are") + " too big for the Recycle Bin, or there isn't one there. This can't be undone.", logo, new[] { yes, "Cancel" }, 1, 0)) // Cancel is the default
            {
                var owner = new NativeWindow(); // of its own: left to itself WinForms picks the active window, which may be closing
                owner.CreateHandle(new CreateParams());
                try { ask.ShowDialog(owner); } finally { owner.DestroyHandle(); }
                return ask.Answer == yes;
            }
        }

        // Only after AskForGood. Without ALLOWUNDO: NOCONFIRMATION | SILENT | NOERRORUI
        static bool DeleteForGood(string path)
        {
            var op = new FileOp { Func = 3, From = path + "\0\0", Flags = 0x10 | 0x4 | 0x400 };
            int code = SHFileOperation(ref op);
            if (code != 0) Program.Log("Delete for good: error 0x" + code.ToString("X") + " for " + path);
            return code == 0 && !op.Aborted;
        }

        static Bin ToBin(string path)
        {
            if (!Fits(path)) return Bin.NoRoom;
            var op = (IFileOperation)new FileOperation();
            var sink = new OnlyToBin();
            try
            {
                // ALLOWUNDO | no UI at all | EARLYFAILURE | RECYCLEONDELETE
                op.SetOperationFlags(0x40 | 0x4 | 0x10 | 0x200 | 0x400 | 0x100000 | 0x80000);
                Guid iid = typeof(IShellItem).GUID;
                IShellItem item;
                if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item) != 0 || op.DeleteItem(item, sink) != 0) return Bin.Failed;
                int hr = op.PerformOperations();
                if (sink.Binned) return Bin.In;
                if (sink.Refused) return Bin.NoRoom;
                if (There(path)) return Bin.Failed;
                Program.Log("To the Recycle Bin: Windows deleted it for good, 0x" + hr.ToString("X") + ": " + path);
                return Bin.Lost;
            }
            catch (COMException ex) { DockLog.Swallowed(ex); return sink.Binned ? Bin.In : Bin.Failed; }
            finally { Marshal.FinalReleaseComObject(op); }
        }

        // ---------- does it fit ----------

        const string Shell = @"Software\Microsoft\Windows\CurrentVersion\";
        static readonly Dictionary<string, long> least = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase); // by volume, MB

        // Whether the bin of the item's drive takes it for certain. Anything unknown is a no.
        internal static bool Fits(string path)
        {
            try { long mb = Limit(path); return mb > 0 && Room(SizeOf(path, Environment.TickCount), mb); }
            catch (Exception ex) { DockLog.Swallowed(ex); return false; }
        }

        // In MB, for the drive the path is on; -1 when it has no bin or its limit isn't known.
        static long Limit(string path)
        {
            var root = new StringBuilder(261); var volume = new StringBuilder(60);
            if (!GetVolumePathName(Path.GetFullPath(path), root, root.Capacity) || !GetVolumeNameForVolumeMountPoint(root.ToString(), volume, volume.Capacity)) return -1; // network
            string id = volume.ToString(); id = id.Substring(id.IndexOf('{')).TrimEnd('\\');
            object limit, off;
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Shell + @"Explorer\BitBucket\Volume\" + id))
            {
                if (k == null) return -1;
                limit = k.GetValue("MaxCapacity"); off = k.GetValue("NukeOnDelete");
            }
            bool policy = Policy("NoRecycleFiles") || Policy("RecycleBinSize"); // a size set by policy is a share of the drive: not worked out here
            if (!(limit is int) || policy || (off is int && (int)off != 0)) return -1;
            long mb;
            lock (least)
            {
                // Windows keeps the limit it read first for as long as this process runs. After a change the smaller one is safe.
                if (!least.TryGetValue(id, out mb) || (uint)(int)limit < mb) least[id] = mb = (uint)(int)limit;
            }
            return mb;
        }

        // A tenth is kept free: how exactly Windows counts isn't documented.
        internal static bool Room(long bytes, long limitMb) { return bytes >= 0 && bytes <= limitMb * 1048576 / 10 * 9; }

        static bool Policy(string name)
        {
            foreach (RegistryKey hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                using (RegistryKey k = hive.OpenSubKey(Shell + @"Policies\Explorer"))
                    if (k != null) { object v = k.GetValue(name); if (v != null && !0.Equals(v)) return true; }
            return false;
        }

        // Throws where something can't be read, or it takes over 20 seconds: the size is not known then. Links count as nothing.
        static long SizeOf(string path, int since)
        {
            var file = new FileInfo(path);
            if ((file.Attributes & FileAttributes.Directory) == 0) return file.Length;
            long sum = 0;
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0 && !Cloud(file.Attributes)) return 0;
            foreach (FileSystemInfo f in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                if (unchecked(Environment.TickCount - since) > 20000) throw new TimeoutException("size of " + path);
                sum += f is FileInfo ? ((FileInfo)f).Length : SizeOf(f.FullName, since);
            }
            return sum;
        }
        static bool Cloud(FileAttributes a) { return ((int)a & 0x5C0000) != 0; } // OneDrive folders are reparse points too: pinned, unpinned, recall

        // The limits as they are now, before Windows reads them (see "least").
        internal static void Start() { ThreadPool.QueueUserWorkItem(_ => { try { foreach (DriveInfo d in DriveInfo.GetDrives()) if (d.DriveType == DriveType.Fixed) Limit(d.Name); } catch (Exception ex) { DockLog.Swallowed(ex); } }); }

        static void OnSta(Action work)
        {
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) { work(); return; }
            Exception failed = null;
            var t = new Thread(() => { try { work(); } catch (Exception ex) { failed = ex; } }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start(); t.Join();
            if (failed != null) throw new InvalidOperationException(failed.Message, failed);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FileOp { public IntPtr Window; public uint Func; public string From, To; public ushort Flags; public bool Aborted; public IntPtr Names; public string Title; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref FileOp op);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool GetVolumePathName(string path, StringBuilder root, int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool GetVolumeNameForVolumeMountPoint(string root, StringBuilder volume, int size);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IShellItem { }
        [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")] class FileOperation { }

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            void Advise(IntPtr sink, out uint cookie); void Unadvise(uint cookie);
            void SetOperationFlags(uint flags);
            void SetProgressMessage(IntPtr a); void SetProgressDialog(IntPtr a); void SetProperties(IntPtr a); void SetOwnerWindow(IntPtr a);
            void ApplyPropertiesToItem(IntPtr a); void ApplyPropertiesToItems(IntPtr a);
            void RenameItem(IntPtr a, IntPtr b, IntPtr c); void RenameItems(IntPtr a, IntPtr b);
            void MoveItem(IntPtr a, IntPtr b, IntPtr c, IntPtr d); void MoveItems(IntPtr a, IntPtr b);
            void CopyItem(IntPtr a, IntPtr b, IntPtr c, IntPtr d); void CopyItems(IntPtr a, IntPtr b);
            [PreserveSig] int DeleteItem(IShellItem item, ISink sink); void DeleteItems(IntPtr a);
            void NewItem(IntPtr a, uint b, IntPtr c, IntPtr d, IntPtr e);
            [PreserveSig] int PerformOperations();
            [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }

        [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISink
        {
            [PreserveSig] int StartOperations(); [PreserveSig] int FinishOperations(int hr);
            [PreserveSig] int PreRenameItem(uint f, IntPtr a, IntPtr b); [PreserveSig] int PostRenameItem(uint f, IntPtr a, IntPtr b, int hr, IntPtr c);
            [PreserveSig] int PreMoveItem(uint f, IntPtr a, IntPtr b, IntPtr c); [PreserveSig] int PostMoveItem(uint f, IntPtr a, IntPtr b, IntPtr c, int hr, IntPtr d);
            [PreserveSig] int PreCopyItem(uint f, IntPtr a, IntPtr b, IntPtr c); [PreserveSig] int PostCopyItem(uint f, IntPtr a, IntPtr b, IntPtr c, int hr, IntPtr d);
            [PreserveSig] int PreDeleteItem(uint f, IntPtr item); [PreserveSig] int PostDeleteItem(uint f, IntPtr item, int hr, IntPtr inBin);
            [PreserveSig] int PreNewItem(uint f, IntPtr a, IntPtr b); [PreserveSig] int PostNewItem(uint f, IntPtr a, IntPtr b, IntPtr c, uint d, int hr, IntPtr e);
            [PreserveSig] int UpdateProgress(uint a, uint b); [PreserveSig] int ResetTimer(); [PreserveSig] int PauseTimer(); [PreserveSig] int ResumeTimer();
        }

        // Windows tells before each item whether there is a bin for it (TSF_DELETE_RECYCLE_IF_POSSIBLE); if not, this stops it.
        sealed class OnlyToBin : ISink
        {
            const int Abort = unchecked((int)0x80004004);
            public bool Binned, Refused;
            public int PreDeleteItem(uint f, IntPtr item) { if ((f & 0x80) != 0) return 0; Refused = true; return Abort; }
            public int PostDeleteItem(uint f, IntPtr item, int hr, IntPtr inBin) { if (hr >= 0 && inBin != IntPtr.Zero) Binned = true; return 0; }
            public int StartOperations() { return 0; } public int FinishOperations(int hr) { return 0; }
            public int PreRenameItem(uint f, IntPtr a, IntPtr b) { return 0; } public int PostRenameItem(uint f, IntPtr a, IntPtr b, int hr, IntPtr c) { return 0; }
            public int PreMoveItem(uint f, IntPtr a, IntPtr b, IntPtr c) { return 0; } public int PostMoveItem(uint f, IntPtr a, IntPtr b, IntPtr c, int hr, IntPtr d) { return 0; }
            public int PreCopyItem(uint f, IntPtr a, IntPtr b, IntPtr c) { return 0; } public int PostCopyItem(uint f, IntPtr a, IntPtr b, IntPtr c, int hr, IntPtr d) { return 0; }
            public int PreNewItem(uint f, IntPtr a, IntPtr b) { return 0; } public int PostNewItem(uint f, IntPtr a, IntPtr b, IntPtr c, uint d, int hr, IntPtr e) { return 0; }
            public int UpdateProgress(uint a, uint b) { return 0; } public int ResetTimer() { return 0; } public int PauseTimer() { return 0; } public int ResumeTimer() { return 0; }
        }
    }
}
