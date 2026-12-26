// Every move to the Recycle Bin goes through here. Some places have no bin (network, some USB sticks), some files are too big
// for it, and it can be switched off: Windows then deletes for good. Never without asking: SHFileOperation does so when it is
// given NOCONFIRMATION, WANTNUKEWARNING or not (tried on a network path, Windows 11 26300), and so does VisualBasic's
// FileSystem.DeleteFile.

using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    static partial class RecycleBin
    {
        internal enum Sent { Done, ForGood, Cancelled, Failed } // ForGood: the person agreed to delete what the bin can't take

        // Something the person asked for: to the bin, or asks first, in front of everything, near "at". A failure is shown. Waits,
        // so not on the UI thread.
        public static Sent Delete(string[] paths, Point at)
        {
            Sent sent;
            try { sent = Send(paths, at); } catch (Exception ex) { Program.Log(ex); sent = Sent.Failed; }
            if (sent == Sent.Failed)
                UpdateToast.Notify("Recycle Bin", (paths.Length == 1 ? "Couldn't move “" + Path.GetFileName(paths[0].TrimEnd('\\')) + "” to the Recycle Bin." : "Some items couldn't be moved to the Recycle Bin.") + " It may be open in another app.", 6);
            return sent;
        }

        internal static Sent Send(string[] paths, Point at)
        {
            if (Quiet(paths)) return Sent.Done;
            string[] rest = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray();
            if (rest.Length == 0) return Sent.Failed; // there was nothing there
            var sent = Sent.Failed;
            OnSta(() =>
            {
                var owner = new NativeWindow(); // never shown; topmost, so that the question is too
                owner.CreateHandle(new CreateParams { Style = unchecked((int)0x80000000), ExStyle = 0x8 | 0x80, X = at.X, Y = at.Y });
                try
                {
                    // delete; ALLOWUNDO | SILENT | NOERRORUI | WANTNUKEWARNING, and no NOCONFIRMATION (see the top)
                    var op = new FileOp { Window = owner.Handle, Func = 3, From = string.Join("\0", rest) + "\0\0", Flags = 0x40 | 0x4 | 0x400 | 0x4000 };
                    int code = SHFileOperation(ref op);
                    sent = Outcome(code, op.Aborted);
                    if (sent == Sent.Failed) Program.Log("To the Recycle Bin: error 0x" + code.ToString("X") + " for " + rest[0]);
                }
                finally { owner.DestroyHandle(); }
            });
            return sent;
        }

        internal static Sent Outcome(int code, bool aborted)
        {
            if (code == 1223 || code == 0x75 || (code == 0 && aborted)) return Sent.Cancelled; // ERROR_CANCELLED, DE_OPCANCELLED
            return code == 0 ? Sent.ForGood : Sent.Failed;
        }

        // For automatic and bulk clean-up: to the bin, or left where it is. Never asks. True when everything is in the bin.
        internal static bool Quiet(params string[] paths)
        {
            bool all = false;
            OnSta(() =>
            {
                var op = (IFileOperation)new FileOperation();
                try
                {
                    var sink = new OnlyToBin();
                    // ALLOWUNDO | no UI at all | EARLYFAILURE | RECYCLEONDELETE
                    op.SetOperationFlags(0x40 | 0x4 | 0x10 | 0x200 | 0x400 | 0x100000 | 0x80000);
                    Guid iid = typeof(IShellItem).GUID;
                    int n = 0;
                    foreach (string p in paths)
                    {
                        IShellItem item;
                        if (SHCreateItemFromParsingName(p, IntPtr.Zero, ref iid, out item) == 0 && op.DeleteItem(item, sink) == 0) n++;
                    }
                    bool aborted;
                    all = n > 0 && op.PerformOperations() == 0 && op.GetAnyOperationsAborted(out aborted) == 0 && !aborted && sink.Binned == paths.Length;
                }
                catch (Exception ex) { DockLog.Swallowed(ex); }
                finally { Marshal.FinalReleaseComObject(op); }
            });
            return all;
        }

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

        // Windows tells before each item whether it can go to the bin (TSF_DELETE_RECYCLE_IF_POSSIBLE); if not, this stops it.
        sealed class OnlyToBin : ISink
        {
            const int Abort = unchecked((int)0x80004004);
            public int Binned;
            public int PreDeleteItem(uint f, IntPtr item) { return (f & 0x80) != 0 ? 0 : Abort; }
            public int PostDeleteItem(uint f, IntPtr item, int hr, IntPtr inBin) { if (hr >= 0 && inBin != IntPtr.Zero) Binned++; return 0; }
            public int StartOperations() { return 0; } public int FinishOperations(int hr) { return 0; }
            public int PreRenameItem(uint f, IntPtr a, IntPtr b) { return 0; } public int PostRenameItem(uint f, IntPtr a, IntPtr b, int hr, IntPtr c) { return 0; }
            public int PreMoveItem(uint f, IntPtr a, IntPtr b, IntPtr c) { return 0; } public int PostMoveItem(uint f, IntPtr a, IntPtr b, IntPtr c, int hr, IntPtr d) { return 0; }
            public int PreCopyItem(uint f, IntPtr a, IntPtr b, IntPtr c) { return 0; } public int PostCopyItem(uint f, IntPtr a, IntPtr b, IntPtr c, int hr, IntPtr d) { return 0; }
            public int PreNewItem(uint f, IntPtr a, IntPtr b) { return 0; } public int PostNewItem(uint f, IntPtr a, IntPtr b, IntPtr c, uint d, int hr, IntPtr e) { return 0; }
            public int UpdateProgress(uint a, uint b) { return 0; } public int ResetTimer() { return 0; } public int PauseTimer() { return 0; } public int ResumeTimer() { return 0; }
        }
    }
}
