// Quick Note's notes (quick-notes.json in the data folder). QuickNote.Text is the current note, which the dock widget
// and the island card show; the expanded view (QuickNotesView.cs) lists and edits all of them.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace MacDock
{
    sealed class NoteItem
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Text = "";            // "\r\n" line ends
        public DateTime Modified = DateTime.UtcNow;
        public bool Pinned;
        public string Format = "";          // the Notes app's formatting (RichText), for "\n" line ends
        public string Folder = "";          // the Notes app's folder, "" when in none
        public DateTime Deleted;            // when it went to Recently Deleted
    }

    static class QuickNotes
    {
        public static string Folder = AppPaths.DataDir;     // the picture test hook points this elsewhere
        static string FilePath { get { return Path.Combine(Folder, "quick-notes.json"); } }
        static List<NoteItem> items = new List<NoteItem>();
        static List<string> folders = new List<string>();
        public static List<string> Folders { get { Load(); return folders; } }
        static List<NoteItem> trash = new List<NoteItem>();
        public static List<NoteItem> Trash { get { Load(); return trash; } }
        public static void Recover(string id) { Load(); NoteItem n = trash.Find(x => x.Id == id); if (n == null) return; trash.Remove(n); items.Add(n); current = n.Id; Save(); }
        public static void Purge(string id) { Load(); trash.RemoveAll(x => x.Id == id); Save(); }
        public static void RenameFolder(string from, string to)
        {
            int at = Folders.IndexOf(from);
            if (at < 0 || folders.Contains(to)) return;
            folders[at] = to;
            foreach (NoteItem n in All) if (n.Folder == from) n.Folder = to;
            Save();
        }
        static string current;
        static DateTime stamp;
        static int checkedAt;
        static bool loaded;

        public static List<NoteItem> All { get { Load(); return items; } }
        public static NoteItem Find(string id) { return All.Find(n => n.Id == id); }

        // The note last opened or written; the newest when that one is gone.
        public static NoteItem Current
        {
            get
            {
                NoteItem n = Find(current);
                if (n == null) foreach (NoteItem i in items) if (n == null || i.Modified > n.Modified) n = i;
                return n;
            }
        }

        public static void Select(NoteItem n) { if (n != null && current != n.Id) { current = n.Id; Save(); } }

        public static NoteItem Create()
        {
            Load();
            var n = new NoteItem();
            items.Add(n); current = n.Id; Save();
            return n;
        }

        public static void Write(NoteItem n, string text)
        {
            // typed on the widget or the island: the unchanged parts keep their formatting
            if (n.Format.Length > 0 && n.Text != text)
            {
                RichText r = RichText.Load(n.Text.Replace("\r\n", "\n"), n.Format);
                r.SetPlain(text.Replace("\r\n", "\n"));
                n.Format = r.Format();
            }
            n.Text = text; n.Modified = DateTime.UtcNow; current = n.Id; Save();
        }
        public static void WriteRich(NoteItem n, string text, string format)
        {
            n.Text = text.Replace("\n", "\r\n"); n.Format = format; n.Modified = DateTime.UtcNow; current = n.Id; Save();
        }
        public static void AddFolder(string name) { if (!Folders.Contains(name)) { folders.Add(name); Save(); } }
        public static void RemoveFolder(string name) { foreach (NoteItem n in All) if (n.Folder == name) n.Folder = ""; folders.Remove(name); Save(); }
        public static void Move(NoteItem n, string folder) { n.Folder = folder; Save(); }
        public static void TogglePin(string id) { NoteItem n = Find(id); if (n != null) { n.Pinned = !n.Pinned; Save(); } }
        public static void Remove(NoteItem n)
        {
            NoteItem gone = All.Find(i => i.Id == n.Id);
            if (gone == null) return;
            items.Remove(gone);
            if (gone.Text.Trim().Length > 0) { gone.Deleted = DateTime.UtcNow; trash.Add(gone); } // an empty note just goes
            Save();
        }
        // Text from elsewhere (a removed sticky) straight into Recently Deleted; the current note stays. False when there is none.
        public static bool Bin(string text, string format)
        {
            if ((text ?? "").Trim().Length == 0) return false;
            Load();
            trash.Add(new NoteItem { Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n"), Format = format ?? "", Deleted = DateTime.UtcNow });
            Save();
            return true;
        }
        public static void Restore(NoteItem n) { Load(); trash.RemoveAll(i => i.Id == n.Id); items.Add(n); current = n.Id; Save(); }

        static void Load()
        {
            if (loaded && Environment.TickCount - checkedAt < 500) return;
            checkedAt = Environment.TickCount;
            try
            {
                string f = FilePath;
                if (!File.Exists(f)) { if (!loaded) Migrate(); loaded = true; return; }
                DateTime t = File.GetLastWriteTimeUtc(f);
                if (loaded && t == stamp) return;
                string json = File.ReadAllText(f, Encoding.UTF8);
                try { Parse(json); }
                catch (Exception e)
                {
                    // Keep the unreadable file aside rather than writing over it.
                    Program.Log("Quick notes file: " + e.Message);
                    File.Copy(f, Path.Combine(Folder, "quick-notes.bad-" + DateTime.Now.Ticks + ".json"));
                }
                stamp = t; loaded = true;
            }
            catch (Exception e) { Program.Log("Quick notes: " + e.Message); }
        }

        static void Parse(string json)
        {
            var root = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json);
            var list = new List<NoteItem>();
            var binned = new List<NoteItem>();
            var every = new List<object>((object[])root["notes"]);
            if (root.ContainsKey("trash")) every.AddRange((object[])root["trash"]);
            foreach (Dictionary<string, object> d in every)
                list.Add(new NoteItem { Id = (string)d["id"], Text = (string)d["text"], Modified = new DateTime(d.ContainsKey("modified") ? Convert.ToInt64(d["modified"]) : 0, DateTimeKind.Utc), Pinned = d.ContainsKey("pinned") && Convert.ToBoolean(d["pinned"]), Format = d.ContainsKey("format") ? d["format"] as string ?? "" : "", Folder = d.ContainsKey("folder") ? d["folder"] as string ?? "" : "", Deleted = d.ContainsKey("deleted") ? new DateTime(Convert.ToInt64(d["deleted"]), DateTimeKind.Utc) : DateTime.MinValue });
            binned = list.FindAll(n => n.Deleted != DateTime.MinValue && (DateTime.UtcNow - n.Deleted).TotalDays < 30);
            list.RemoveAll(n => n.Deleted != DateTime.MinValue);
            trash = binned;
            items = list;
            var names = new List<string>();
            if (root.ContainsKey("folders")) foreach (object o in (object[])root["folders"]) names.Add((string)o);
            folders = names;
            current = root.ContainsKey("current") ? root["current"] as string : null;
        }

        // The single note of earlier versions becomes the first note; its file stays where it is.
        static void Migrate()
        {
            string f = Path.Combine(Folder, "widget-note.txt");
            if (!File.Exists(f)) f = Path.Combine(Folder, "island-sticky.txt");
            if (!File.Exists(f)) return;
            string t = File.ReadAllText(f, Encoding.UTF8);
            if (t.Trim().Length == 0) return;
            var n = new NoteItem { Text = t, Modified = File.GetLastWriteTimeUtc(f) };
            items.Add(n); current = n.Id; loaded = true; Save();
        }

        static void Save()
        {
            if (!loaded) return; // never write over notes that could not be read
            checkedAt = Environment.TickCount;
            try
            {
                var notes = items.ConvertAll(n => new Dictionary<string, object> { { "id", n.Id }, { "text", n.Text }, { "modified", n.Modified.Ticks }, { "pinned", n.Pinned }, { "format", n.Format }, { "folder", n.Folder } });
                var binned = trash.ConvertAll(n => new Dictionary<string, object> { { "id", n.Id }, { "text", n.Text }, { "modified", n.Modified.Ticks }, { "pinned", n.Pinned }, { "format", n.Format }, { "folder", n.Folder }, { "deleted", n.Deleted.Ticks } });
                string json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(new Dictionary<string, object> { { "current", current }, { "notes", notes }, { "folders", folders }, { "trash", binned } });
                Directory.CreateDirectory(Folder);
                string f = FilePath, tmp = f + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
                stamp = File.GetLastWriteTimeUtc(f);
            }
            catch (Exception e) { Program.Log("Quick notes save: " + e.Message); }
        }
    }

    static class QuickNote
    {
        public static string Text
        {
            get { NoteItem n = QuickNotes.Current; return n == null ? "" : n.Text; }
            set
            {
                NoteItem n = QuickNotes.Current;
                if (n == null) { if (string.IsNullOrEmpty(value)) return; n = QuickNotes.Create(); }
                QuickNotes.Write(n, value);
            }
        }
    }
}
