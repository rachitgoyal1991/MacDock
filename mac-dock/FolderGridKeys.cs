// The folder grid's keyboard, and the order of its items.
// The grid takes the keyboard when it is clicked open, or clicked into; one that only opened under the pointer leaves it with
// the app in front. Arrows, Home, End and Page Up/Down choose, Enter opens, Space is Quick Look, Backspace goes back, Esc closes.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MacDock
{
    // How each folder in the Dock is sorted, in foldersort.txt ("path=Name"). A folder inside it follows the one in the Dock.
    static class FolderSort
    {
        public const string Name = "Name", Date = "Date", Kind = "Kind"; // Date: newest first, the default
        static volatile Dictionary<string, string> all; // replaced, never changed: background threads read it

        static string FilePath { get { return AppPaths.Setting("foldersort.txt"); } }

        static Dictionary<string, string> All()
        {
            if (all != null) return all;
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(FilePath))
                    foreach (string l in File.ReadAllLines(FilePath)) { int i = l.LastIndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1).Trim(); }
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
            return all = d;
        }

        public static string Of(string folder)
        {
            string v; return All().TryGetValue(folder.TrimEnd('\\'), out v) && (v == Name || v == Kind) ? v : Date;
        }

        public static void Set(string folder, string sort)
        {
            var d = new Dictionary<string, string>(All(), StringComparer.OrdinalIgnoreCase);
            if (sort == Date) d.Remove(folder.TrimEnd('\\')); else d[folder.TrimEnd('\\')] = sort;
            all = d;
            try { SettingsStore.WriteLines(FilePath, d.Select(kv => kv.Key + "=" + kv.Value).ToArray()); } catch (Exception ex) { DockLog.Swallowed(ex); }
        }

        // An open grid sees the change by itself.
        public static List<MenuEntry> Menu(string folder)
        {
            string now = Of(folder);
            return new[] { Name, Date, Kind }.Select(s => { var m = MenuEntry.Item(s, null, () => Set(folder, s)); m.Checked = s == now; return m; }).ToList();
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b); // Explorer's: 2 before 10

        internal static int Compare(FolderGrid.Entry p, FolderGrid.Entry q, string sort)
        {
            int c = 0;
            if (sort == Date) c = q.Time.CompareTo(p.Time);
            else if (sort == Kind) c = p.IsDir != q.IsDir ? (p.IsDir ? -1 : 1) : p.IsDir ? 0 : string.Compare(Path.GetExtension(p.Name), Path.GetExtension(q.Name), StringComparison.OrdinalIgnoreCase);
            if (c == 0) c = StrCmpLogicalW(p.Name, q.Name);
            return c != 0 ? c : string.CompareOrdinal(p.Name, q.Name);
        }
    }

    sealed partial class FolderGrid
    {
        string sort;
        bool keyed;      // the highlighted item was chosen with the keyboard; the pointer takes over when it moves
        Point mouseAt;
        string pick;     // the item to highlight once the page has been read; null: the first
        public bool Closing { get { return closing; } }

        // ---------- the order ----------

        void SortMenu()
        {
            menuOpen = true;
            var list = new List<MenuEntry> { MenuEntry.Item("Sort By", null, null), MenuEntry.Sep() };
            list.AddRange(FolderSort.Menu(path[0].Folder));
            DownloadsFan.PopMenu(this, list, Cursor.Position, () => { menuOpen = false; });
        }

        // The pages are replaced, so one that is still being read in the old order is not shown.
        void Resort()
        {
            slide.Snap(0); Gone();
            sort = FolderSort.Of(path[0].Folder);
            for (int i = 0; i < path.Count; i++)
            {
                Page old = path[i];
                path[i] = new Page { Folder = old.Folder, Title = old.Title, Items = old.Items == null ? null : new List<Entry>(old.Items) };
                if (old.Items != null) path[i].Items.Sort((p, q) => FolderSort.Compare(p, q, sort));
            }
            page = path[path.Count - 1]; hover = press = OnNothing; pick = null;
            Load(page);
            Arrange(false);
            if (keyed) Choose(IndexOf(null, 0));
            Render();
        }

        // ---------- the keyboard ----------

        IntPtr back; // the window that had the keyboard
        bool asked, looking, lookHad, left; // while Quick Look is open: it has the keyboard; the user has been in another app

        void TakeFocus()
        {
            IntPtr front = Win32.GetForegroundWindow();
            if (closing || front == Handle) return;
            Form look = QuickLook.Shown;
            if (!looking || (look != null && front != look.Handle)) back = front;
            WinUtil.FocusQuiet(Handle);
        }

        void GiveBack()
        {
            if (IsHandleCreated && Win32.GetForegroundWindow() == Handle && NativeMethods.IsWindow(back) && !NativeMethods.IsIconic(back)) NativeMethods.SetForegroundWindow(back);
        }

        void KeysPoll()
        {
            if (Pinned && !asked) { asked = true; TakeFocus(); }
            if (!looking) return;
            Form look = QuickLook.Shown;
            if (look != null)
            {
                IntPtr front = Win32.GetForegroundWindow(); uint pid; Native.GetWindowThreadProcessId(front, out pid);
                lookHad = front == look.Handle; left |= front != IntPtr.Zero && pid != Self;
                return;
            }
            looking = false;
            if (QuickLook.Opened) { Close(); return; } // as when it is opened from the grid
            // Quick Look was closed: above the other windows again, and the keyboard too unless the user went on to another app.
            Native.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x1 | 0x2 | 0x10);
            if (lookHad && !left) TakeFocus();
        }
        static readonly uint Self = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        void Look(int i)
        {
            Rectangle v = Inside(Panel, head, foot);
            var at = new Point(home.X + v.X + (v.Width - page.Cols * cellW) / 2 + i % page.Cols * cellW + cellW / 2, home.Y + v.Y + i / page.Cols * cellH - (int)page.Scroll + S(9) + icon / 2);
            QuickLook.ShowFrom(page.Items[i].Path, at);
            Form look = QuickLook.Shown;
            if (look == null) return;
            looking = lookHad = true; left = QuickLook.Opened = false;
            Pinned = asked = true; // still there afterwards, also when it was opened by hovering
            Native.SetWindowPos(Handle, look.Handle, 0, 0, 0, 0, 0x1 | 0x2 | 0x10); // just under it
        }

        // Where a key moves the highlight; -1: not such a key, or nothing to choose.
        internal static int Next(Keys k, int at, int n, int cols, int rows)
        {
            if (n == 0) return -1;
            int column = Math.Max(0, at) % cols, lastRow = (n - 1) / cols * cols, page = Math.Max(1, rows) * cols;
            switch (k)
            {
                case Keys.Home: return 0;
                case Keys.End: return n - 1;
                case Keys.Left: return Math.Max(0, at - 1);
                case Keys.Right: return at < 0 ? 0 : Math.Min(n - 1, at + 1);
                case Keys.Up: return at < 0 ? 0 : at >= cols ? at - cols : at;
                case Keys.Down: return at < 0 ? 0 : at >= lastRow ? at : Math.Min(n - 1, at + cols);
                case Keys.PageUp: return at < 0 ? 0 : Math.Max(column, at - page);
                case Keys.PageDown: return at < 0 ? 0 : Math.Min(n - 1, Math.Min(lastRow + column, at + page));
            }
            return -1;
        }

        int IndexOf(string file, int otherwise)
        {
            int n = page.Items == null ? 0 : page.Items.Count, i = file == null || n == 0 ? -1 : page.Items.FindIndex(e => string.Equals(e.Path, file, StringComparison.OrdinalIgnoreCase));
            return i >= 0 ? i : Math.Min(n - 1, Math.Max(0, otherwise));
        }

        void Choose(int i)
        {
            keyed = true;
            if (i < 0) return;
            hover = i;
            int top = i / page.Cols * cellH;
            scroll.To(Math.Min(top, Math.Max(scroll.Goal, top + cellH - page.View)));
            Run();
            if (!scroll.Active) Render();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            if (closing || menuOpen || dragging) return base.ProcessCmdKey(ref msg, k);
            bool held = ((long)msg.LParam & 0x40000000) != 0;
            if (k == Keys.Escape || k == Keys.Back || k == Keys.Enter || k == Keys.Space)
            {
                if (held) return true; // one step per press
                if (k == Keys.Escape) Close();
                else if (k == Keys.Back)
                {
                    if (path.Count < 2) return true;
                    pick = page.Folder; // the folder it came out of
                    Back(); Choose(IndexOf(pick, 0));
                }
                else if (hover < 0) return true;
                else if (k == Keys.Space) Look(hover);
                else
                {
                    Page was = page;
                    Click(hover);
                    if (page != was) { pick = null; Choose(IndexOf(null, 0)); }
                }
                return true;
            }
            int to = Next(k, hover, page.Items == null ? 0 : page.Items.Count, page.Cols, page.View / cellH);
            if (to < 0) return base.ProcessCmdKey(ref msg, k);
            Choose(to);
            return true;
        }
    }
}
