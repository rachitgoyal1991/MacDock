// Dock app folders. One dock.txt line each: "Name | appfolder:Label>target<target<..." ('<' and '>' can't occur in paths).
// Drag an app onto another to make one; click it for the grid popover; Settings > Dock "App folders" turns creation off.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    sealed class FolderMember
    {
        public string Label;   // optional custom name
        public string Target;  // as written in dock.txt (may hold %vars%)
        public string Full { get { return Environment.ExpandEnvironmentVariables(Target); } }
        public string Line { get { return string.IsNullOrEmpty(Label) ? Target : Label + " | " + Target; } }
    }

    static class AppFolderLine
    {
        public const string Scheme = "appfolder:";

        public static List<FolderMember> Members(string target)
        {
            var list = new List<FolderMember>();
            if (target == null || !target.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) return list;
            foreach (string part in target.Substring(Scheme.Length).Split(new[] { '<' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int g = part.IndexOf('>');
                list.Add(g >= 0 ? new FolderMember { Label = part.Substring(0, g).Trim(), Target = part.Substring(g + 1).Trim() } : new FolderMember { Target = part.Trim() });
            }
            return list;
        }

        // A raw dock.txt line split into its name and unexpanded target.
        public static FolderMember Split(string raw)
        {
            string line = (raw ?? "").Trim();
            int bar = line.IndexOf('|');
            return bar > 0 ? new FolderMember { Label = line.Substring(0, bar).Trim(), Target = line.Substring(bar + 1).Trim().Trim('"') }
                           : new FolderMember { Target = line.Trim('"') };
        }

        public static string CleanName(string name)
        {
            string n = (name ?? "").Replace("|", " ").Replace("<", " ").Replace(">", " ").Replace("\r", " ").Replace("\n", " ").Trim().TrimStart('#', '@').Trim();
            return n.Length == 0 ? "Folder" : n;
        }

        public static string Build(string name, List<FolderMember> members)
        {
            return CleanName(name) + " | " + Scheme + string.Join("<", members.Select(m => string.IsNullOrEmpty(m.Label) ? m.Target : m.Label.Replace("<", " ").Replace(">", " ") + ">" + m.Target).ToArray());
        }
    }

    sealed partial class DockForm
    {
        const int CombineMs = 600;
        internal static bool FoldersOn { get { return SetCfg.GetBool("dock-folders", true); } }
        Item combineHot, combineCandidate; // dock item the dragged app would join; armed after resting on it
        DateTime combineSince;
        readonly Dictionary<string, KeyValuePair<string, Bitmap>> folderTiles = new Dictionary<string, KeyValuePair<string, Bitmap>>();

        IEnumerable<string> FolderTargets()
        {
            return entries.SelectMany(e => AppFolderLine.Members(e.Target)).Select(m => m.Full)
                .Concat(entries.Select(e => Workspaces.Find(e.Target)).Where(w => w != null).SelectMany(w => w.Windows).Where(s => string.IsNullOrEmpty(s.AppId)).Select(s => s.Target));
        }

        // ---------- tile ----------

        void BuildFolder(Item it)
        {
            it.Members = new List<Item>();
            foreach (FolderMember m in AppFolderLine.Members(it.Target))
            {
                string path = m.Full;
                var a = new Item { Kind = Kind.App, Target = path, Label = !string.IsNullOrEmpty(m.Label) ? m.Label : DefaultLabel(Kind.App, path) };
                a.Icon = GetIcon(a);
                it.Members.Add(a);
            }
            string sig = IconSource + ":" + string.Join(",", it.Members.Take(9).Select(a => a.Icon == null ? "0" : a.Icon.GetHashCode().ToString()).ToArray());
            KeyValuePair<string, Bitmap> hit;
            if (!folderTiles.TryGetValue(it.Target, out hit) || hit.Key != sig)
                folderTiles[it.Target] = hit = new KeyValuePair<string, Bitmap>(sig, ComposeFolder(it.Members));
            it.Icon = hit.Value;
        }

        static Bitmap ComposeFolder(List<Item> members)
        {
            int S = IconSource;
            var tile = new Bitmap(S, S, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(tile))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                var rect = new RectangleF(1.5f, 1.5f, S - 3, S - 3);
                using (GraphicsPath path = RoundedRect(rect, S * 0.225f))
                using (var fill = new LinearGradientBrush(rect, Color.FromArgb(215, 226, 231, 242), Color.FromArgb(200, 158, 167, 188), 90f))
                using (var rim = new Pen(Color.FromArgb(120, 255, 255, 255), 1.5f))
                { g.FillPath(fill, path); g.DrawPath(rim, path); }
                float pad = S * 0.12f, cell = (S - 2 * pad) / 3f, icon = cell * 0.9f;
                for (int i = 0; i < Math.Min(9, members.Count); i++)
                    if (members[i].Icon != null)
                        g.DrawImage(members[i].Icon, pad + (i % 3) * cell + (cell - icon) / 2, pad + (i / 3) * cell + (cell - icon) / 2, icon, icon);
            }
            return tile;
        }

        // ---------- drag one app onto another ----------

        bool CanCombine(Item t)
        {
            return dragItem != null && t != dragItem && dragItem.Kind == Kind.App && dragItem.Entry != null && !dragNew
                && t.Entry != null && (t.Kind == Kind.App || t.Kind == Kind.AppFolder) && FoldersOn && !lockedAt.ContainsKey(t);
        }

        // A neighbour gives way once the cursor is this far into it, so dragging back puts the icons back too.
        const float SwapDepth = 0.35f;
        float SwapEdge(Item t, bool leftNeighbour)
        {
            float spread = (dragItem.Rect.Width - BasePx) / 2f; // the lifted icon is wider, which pushes its neighbours apart
            return SlotLeft(t) + (leftNeighbour ? t.Rect.Width * (1 - SwapDepth) + spread : t.Rect.Width * SwapDepth - spread);
        }

        // Joining an app: rest on its near edge, before it gives way.
        void UpdateCombine()
        {
            int k = items.IndexOf(dragItem);
            Item over = items.FirstOrDefault(t =>
            {
                int i = items.IndexOf(t);
                if (k < 0 || Math.Abs(i - k) != 1 || !CanCombine(t)) return false;
                float edge = SwapEdge(t, i < k), reach = t.Rect.Width * SwapDepth;
                return i < k ? dragX >= edge && dragX <= edge + reach : dragX <= edge && dragX >= edge - reach;
            });
            if (over != combineCandidate) { combineCandidate = over; combineSince = DateTime.UtcNow; }
            combineHot = over != null && (DateTime.UtcNow - combineSince).TotalMilliseconds >= CombineMs ? over : null;
        }

        void Combine(Item dragged, Item target)
        {
            FolderMember add = AppFolderLine.Split(dragged.Entry.Raw);
            string dragRaw = dragged.Entry.Raw, raw = target.Entry.Raw;
            bool folder = target.Kind == Kind.AppFolder;
            EditConfig(lines =>
            {
                int from = lines.IndexOf(dragRaw);
                if (from < 0 || !lines.Contains(raw)) return false;
                lines.RemoveAt(from);
                int at = lines.IndexOf(raw);
                if (at < 0) return false;
                FolderMember t = AppFolderLine.Split(raw);
                List<FolderMember> members = folder ? AppFolderLine.Members(t.Target) : new List<FolderMember> { t };
                if (!members.Any(m => string.Equals(m.Full, add.Full, StringComparison.OrdinalIgnoreCase))) members.Add(add);
                lines[at] = AppFolderLine.Build(folder ? t.Label : "Folder", members);
                return true;
            });
        }

        // ---------- editing ----------

        void EditConfig(Func<List<string>, bool> change)
        {
            try
            {
                List<string> lines = File.ReadAllLines(configPath).ToList();
                if (change(lines)) SettingsStore.WriteLines(configPath, lines);
            }
            catch (Exception ex) { Program.Log(ex); }
            LoadConfig();
            RebuildItems();
        }

        static bool PinnedIn(List<string> lines, FolderMember m)
        {
            return lines.Any(l => string.Equals(AppFolderLine.Split(l).Full, m.Full, StringComparison.OrdinalIgnoreCase));
        }

        // The folder goes; its apps take its place in the dock.
        internal void DeleteFolder(string raw)
        {
            EditConfig(lines =>
            {
                int at = lines.IndexOf(raw);
                if (at < 0) return false;
                lines.RemoveAt(at);
                foreach (FolderMember m in AppFolderLine.Members(AppFolderLine.Split(raw).Target))
                    if (!PinnedIn(lines, m)) lines.Insert(at++, m.Line);
                return true;
            });
        }

        void RenameFolder(string raw)
        {
            FolderMember f = AppFolderLine.Split(raw);
            string name = RenameBox.Show(f.Label ?? "Folder", "Rename Folder");
            if (name == null) return;
            EditConfig(lines =>
            {
                int at = lines.IndexOf(raw);
                if (at < 0) return false;
                lines[at] = AppFolderLine.Build(name, AppFolderLine.Members(f.Target));
                return true;
            });
        }

        // Takes one app out of a folder and pins it again: before the line "beforeRaw", at the end of the apps ("---"),
        // at the end of the file (""), or right after the folder (null). A folder left with one app dissolves.
        // Returns the folder's new line, or null when it dissolved.
        string TakeOut(string raw, int index, string beforeRaw)
        {
            string result = null;
            EditConfig(lines =>
            {
                int at = lines.IndexOf(raw);
                FolderMember f = AppFolderLine.Split(raw);
                List<FolderMember> members = AppFolderLine.Members(f.Target);
                if (at < 0 || index < 0 || index >= members.Count) return false;
                FolderMember m = members[index];
                members.RemoveAt(index);
                if (members.Count > 1) lines[at] = result = AppFolderLine.Build(f.Label, members);
                else if (members.Count == 1 && !PinnedIn(lines, members[0])) lines[at] = members[0].Line;
                else lines.RemoveAt(at--);
                if (PinnedIn(lines, m)) return true;
                int to = at + 1;
                if (beforeRaw == "") to = lines.Count;
                else if (beforeRaw != null)
                {
                    int b = beforeRaw == "---" ? lines.FindIndex(l => l.Trim() == "---") : lines.IndexOf(beforeRaw == raw ? result : beforeRaw);
                    to = b >= 0 ? b : at + 1;
                }
                lines.Insert(Math.Max(0, Math.Min(lines.Count, to)), m.Line);
                return true;
            });
            return result;
        }

        string MoveMember(string raw, int from, int to)
        {
            string result = raw;
            EditConfig(lines =>
            {
                int at = lines.IndexOf(raw);
                FolderMember f = AppFolderLine.Split(raw);
                List<FolderMember> members = AppFolderLine.Members(f.Target);
                if (at < 0 || from < 0 || from >= members.Count) return false;
                FolderMember m = members[from];
                members.RemoveAt(from);
                members.Insert(Math.Max(0, Math.Min(members.Count, to)), m);
                lines[at] = result = AppFolderLine.Build(f.Label, members);
                return true;
            });
            return result;
        }

        // ---------- popover ----------

        void OpenFolder(Item it, bool animate)
        {
            if (preview != null) preview.Close();
            if (it.Entry == null || it.Members == null) return;
            Item folder = it;
            string raw = it.Entry.Raw;
            Point anchor = PointToScreen(new Point((int)(it.Rect.Left + it.Rect.Width / 2), CardAnchorY(it)));
            AppFolderPopup p = null;
            p = new AppFolderPopup(it.Label, it.Members.Select(m => m.Icon).ToList(), it.Members.Select(m => ItemNames.Display(m.Target, m.Label)).ToList(), anchor, Sc, animate);
            p.KeepOpen = sp =>
            {
                Item cur = items.FirstOrDefault(x => x.Key == folder.Key) ?? folder;
                return RectangleToScreen(Rectangle.Round(cur.Rect)).Contains(sp);
            };
            p.Launch = i => { p.FadeClose(); LaunchMember(folder, i); };
            p.Rename = () => { p.Close(); BeginInvoke((Action)(() => RenameFolder(raw))); };
            p.Remove = i => { p.Close(); BeginInvoke((Action)(() => ReopenFolder(TakeOut(raw, i, null)))); };
            p.Dropped = (i, to, sp) =>
            {
                if (to >= 0) { p.Close(); BeginInvoke((Action)(() => ReopenFolder(MoveMember(raw, i, to)))); return; }
                Point local = PointToClient(sp);
                if (!Visible || local.X < 0 || local.X >= Width || local.Y < pillRect.Top - BasePx || local.Y >= Height) return; // not on the dock: nothing changes
                Item next = items.FirstOrDefault(x => x.Entry != null && x.Rect.Left + x.Rect.Width / 2 > local.X);
                string before = next == null ? "" : next.Section != 0 && local.X < next.Rect.Left - (Gap + GroupGap) ? "---" : next.Entry.Raw;
                p.Close();
                BeginInvoke((Action)(() => TakeOut(raw, i, before)));
            };
            p.FormClosed += (s, e) => { if (preview == p) { preview = null; lastPreviewClose = DateTime.UtcNow; } };
            preview = p;
            previewItem = it;
            p.Show();
        }

        void ReopenFolder(string raw)
        {
            Item it = raw == null ? null : items.FirstOrDefault(x => x.Kind == Kind.AppFolder && x.Entry != null && x.Entry.Raw == raw);
            if (it != null) OpenFolder(it, false);
        }

        void ToggleFolder(Item it)
        {
            var open = preview as AppFolderPopup;
            if (open != null && previewItem != null && previewItem.Key == it.Key) { open.FadeClose(); return; }
            OpenFolder(it, true);
        }

        void LaunchMember(Item folder, int index)
        {
            if (folder.Members == null || index < 0 || index >= folder.Members.Count) return;
            string target = folder.Members[index].Target;
            MissionControl.DismissForLaunch();
            Dictionary<string, List<IntPtr>> running = DockScan.RunningCopy();
            string key = MatchRunning(running, target);
            List<IntPtr> handles;
            IntPtr window = key != null && running.TryGetValue(key, out handles) ? handles.FirstOrDefault(h => NativeMethods.IsWindow(h)) : IntPtr.Zero;
            if (window == IntPtr.Zero && Pwa.IsWebAppId(Pwa.IdOfTarget(target))) window = Pwa.FindWindow(Pwa.IdOfTarget(target));
            if (window != IntPtr.Zero) { WinUtil.Focus(window); return; }
            if (!Pwa.Launch(target)) return;
            Item cur = items.FirstOrDefault(x => x.Key == folder.Key) ?? folder;
            cur.BounceVelocity = LaunchSpeed * 0.7;
            animTimer.Interval = 16;
        }

        void AddFolderMenu(List<MenuEntry> list, Item it)
        {
            string raw = it.Entry.Raw, key = it.Key;
            list.Add(MenuEntry.Item("Open", null, () => BeginInvoke((Action)(() => { Item cur = items.FirstOrDefault(x => x.Key == key); if (cur != null) OpenFolder(cur, true); }))));
            list.Add(MenuEntry.Item("Rename...", null, () => BeginInvoke((Action)(() => RenameFolder(raw)))));
            list.Add(MenuEntry.Item("Delete Folder (keep apps in Dock)", null, LockAll || IsLocked(it) ? null : (Action)(() => DeleteFolder(raw))));
        }
    }

    // The grid of a folder's apps, above its dock icon: a flat popup card that grows out of the icon at the monitor's refresh rate.
    sealed class AppFolderPopup : Form
    {
        public Func<Point, bool> KeepOpen;
        public Action<int> Launch, Remove;
        public Action Rename;
        public Action<int, int, Point> Dropped; // member, new index (-1 = released outside the card), screen point

        readonly string title;
        readonly List<Bitmap> icons;
        readonly List<string> names;
        readonly float sc;
        readonly int cols, cellW, cellH, iconPx, pad, titleH;
        readonly Rectangle home;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly VsyncDriver vsync;
        readonly FrameClock clock = new FrameClock();
        Spring open;
        Surface surface;
        Bitmap content;
        Ghost ghost;
        MenuPopup menu;
        int hover = -1, press = -1;
        bool titleHot, closing, dragging, wasDown = true;
        Point pressAt;

        int Px(int v) { return (int)Math.Round(v * sc); }

        public AppFolderPopup(string title, List<Bitmap> icons, List<string> names, Point anchor, float scale, bool animate)
        {
            this.title = title; this.icons = icons; this.names = names; sc = scale;
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            int n = Math.Max(1, icons.Count);
            cols = n <= 4 ? n : n <= 16 ? 4 : 6;
            cellW = Px(94); cellH = Px(92); iconPx = Px(54); pad = Px(14); titleH = Px(34);
            int rows = (n + cols - 1) / cols;
            int w = Math.Max(Px(232), cols * cellW + 2 * pad), h = titleH + rows * cellH + pad;
            Rectangle area = Screen.FromPoint(anchor).Bounds;
            home = new Rectangle(Math.Max(area.Left + 4, Math.Min(anchor.X - w / 2, area.Right - w - 4)), Math.Max(area.Top + 4, anchor.Y - h), w, h);
            Bounds = home;
            open = new Spring(animate && !Motion.Reduced ? 0 : 1);
            vsync = new VsyncDriver(this, Frame);
            timer.Interval = 30;
            timer.Tick += (s, e) => Poll();
        }

        protected override CreateParams CreateParams
        {
            get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000; return cp; } // layered, tool, no-activate
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        public new void Show()
        {
            base.Show();
            Paint0();
            Present();
            timer.Start();
            if (open.Value < 1) { clock.Reset(); vsync.Wake(); }
        }

        public void FadeClose()
        {
            if (closing) return;
            if (Motion.Reduced) { Close(); return; }
            closing = true; clock.Reset(); vsync.Wake();
        }

        // One step per display refresh while the card is animating or an app is being dragged.
        void Frame()
        {
            if (IsDisposed) return;
            double goal = closing ? 0 : 1;
            double dt = vsync.Frame(clock.Next());
            if (dragging) MoveGhost();
            if (!open.IsSettled(goal, 0.004)) { open.Step(goal, closing ? 34 : 26, 1.0, dt); Present(); }
            else
            {
                open.Snap(goal);
                if (closing) { Close(); return; }
                Present();
                if (!dragging) vsync.Sleep();
            }
        }

        Rectangle Cell(int i)
        {
            int rowCount = Math.Min(cols, icons.Count - (i / cols) * cols);
            int x0 = (Width - (icons.Count > cols ? cols : rowCount) * cellW) / 2;
            return new Rectangle(x0 + (i % cols) * cellW, titleH + (i / cols) * cellH, cellW, cellH);
        }

        int CellAt(Point p)
        {
            for (int i = 0; i < icons.Count; i++) if (Cell(i).Contains(p)) return i;
            return -1;
        }

        Rectangle TitleRect { get { return new Rectangle(pad, Px(5), Width - 2 * pad, titleH - Px(8)); } }

        void Paint0()
        {
            if (content == null) content = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            using (Graphics g = Graphics.FromImage(content))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                Typography.Prepare(g);
                // A flat, nearly opaque card (no blur), so what is behind never competes with the app names.
                using (GraphicsPath card = Layered.RoundedRect(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Px(18)))
                using (var fill = new SolidBrush(Color.FromArgb(250, 32, 34, 42)))
                using (var rim = new Pen(Color.FromArgb(56, 255, 255, 255)))
                { g.FillPath(fill, card); if (!GlassRim.Around(g, new RectangleF(0, 0, Width, Height), Px(18), 1f, Px(1000) / 1000f)) g.DrawPath(rim, card); }
                float us = Px(1000) / 1000f;
                Font heading = Typography.Text(Dpi.Points(10f, us), Weight.Semibold), caption = Typography.Text(Dpi.Points(9f, us));
                var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                if (titleHot)
                    using (GraphicsPath tp = Layered.RoundedRect(TitleRect, Px(7)))
                    using (var b = new SolidBrush(Color.FromArgb(30, 255, 255, 255))) g.FillPath(b, tp);
                using (var white = new SolidBrush(Color.White))
                {
                    string t = Typography.Safe(title);
                    g.DrawStringAA(t, Typography.FontFor(heading, t), white, TitleRect, fmt);
                    for (int i = 0; i < icons.Count; i++)
                    {
                        Rectangle c = Cell(i);
                        if (i == hover && !dragging)
                            using (GraphicsPath hp = Layered.RoundedRect(new RectangleF(c.X + Px(3), c.Y + Px(1), c.Width - Px(6), c.Height - Px(4)), Px(10)))
                            using (var b = new SolidBrush(Color.FromArgb(34, 255, 255, 255))) g.FillPath(b, hp);
                        if (icons[i] != null && !(dragging && i == press))
                            g.DrawImage(icons[i], new Rectangle(c.X + (c.Width - iconPx) / 2, c.Y + Px(7), iconPx, iconPx));
                        string s = Typography.Safe(names[i]);
                        g.DrawStringAA(s, Typography.FontFor(caption, s), white, new RectangleF(c.X + Px(3), c.Y + Px(66), c.Width - Px(6), Px(20)), fmt);
                    }
                }
            }
        }

        // The card grows out of the dock icon below it (bottom centre) while fading in; closing runs it backwards.
        void Present()
        {
            if (!IsHandleCreated || content == null) return;
            if (surface == null) surface = new Surface(Width, Height);
            double v = Math.Max(0, Math.Min(1, open.Value));
            using (Graphics g = surface.Begin())
            {
                if (v > 0.999) g.DrawImageUnscaled(content, 0, 0);
                else
                {
                    float s = (float)(0.82 + 0.18 * v);
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    g.DrawImage(content, new RectangleF(Width * (1 - s) / 2, Height * (1 - s), Width * s, Height * s));
                }
            }
            if (fx != null && v > 0.999 && !dragging) fx.Apply(surface, 1, new Rectangle(0, 0, Width, Height));
            surface.Present(Handle, home.Left, home.Top, (byte)(255 * v));
        }

        void Repaint() { Paint0(); Present(); }

        PressFx fx;
        PressFx Fx
        {
            get
            {
                if (fx == null)
                {
                    fx = new PressFx(this, p => { int i = closing || dragging ? -1 : CellAt(Point.Round(p)); return i < 0 ? (RectangleF?)null : Cell(i); }, () => { if (!closing) Present(); }) { AlwaysHand = true };
                    Disposed += (s, e) => fx.Dispose();
                }
                return fx;
            }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); Fx.Leave(); }

        static Point Cursor0() { NativeMethods.POINT p; NativeMethods.GetCursorPos(out p); return new Point(p.X, p.Y); }

        void Poll()
        {
            if (closing) return;
            Point sp = Cursor0();
            bool down = (Win32.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Win32.GetAsyncKeyState(0x02) & 0x8000) != 0;
            if (dragging)
            {
                if (!down)
                {
                    int i = press, to = home.Contains(sp) ? CellAt(new Point(sp.X - home.Left, sp.Y - home.Top)) : -1;
                    bool inside = home.Contains(sp);
                    EndGhost();
                    if (inside && (to < 0 || to == i)) Repaint();
                    else { Repaint(); if (Dropped != null) Dropped(i, to, sp); }
                }
                wasDown = down;
                return;
            }
            if (menu != null) { wasDown = down; return; }
            Point local = new Point(sp.X - home.Left, sp.Y - home.Top);
            int h = home.Contains(sp) ? CellAt(local) : -1;
            bool th = home.Contains(sp) && TitleRect.Contains(local);
            if (h != hover || th != titleHot) { hover = h; titleHot = th; Repaint(); }
            if (down && !wasDown && !home.Contains(sp) && !(KeepOpen != null && KeepOpen(sp))) FadeClose();
            wasDown = down;
            if ((Win32.GetAsyncKeyState(0x1B) & 0x8000) != 0) FadeClose();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || closing) return;
            press = CellAt(e.Location); pressAt = e.Location;
            Fx.Down(e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging && !closing) Fx.Move(e.Location);
            if (dragging || closing || press < 0 || e.Button != MouseButtons.Left) return;
            if (Math.Abs(e.X - pressAt.X) + Math.Abs(e.Y - pressAt.Y) < Px(6)) return;
            dragging = true;
            ghost = new Ghost(icons[press], iconPx);
            ghost.Show();
            MoveGhost();
            Repaint();
            clock.Reset(); vsync.Wake();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            Fx.Up();
            if (dragging || closing) return; // the poll finishes a drag
            if (e.Button == MouseButtons.Left)
            {
                int i = CellAt(e.Location);
                bool same = i >= 0 && i == press;
                press = -1;
                if (same) { if (Launch != null) Launch(i); }
                else if (TitleRect.Contains(e.Location) && Rename != null) Rename();
            }
            else if (e.Button == MouseButtons.Right)
            {
                int i = CellAt(e.Location);
                var list = new List<MenuEntry>();
                if (i >= 0)
                {
                    list.Add(MenuEntry.Item("Open", null, () => { if (Launch != null) Launch(i); }));
                    list.Add(MenuEntry.Item("Remove from Folder", null, () => { if (Remove != null) Remove(i); }));
                }
                else list.Add(MenuEntry.Item("Rename...", null, () => { if (Rename != null) Rename(); }));
                if (menu != null) menu.Close();
                MenuPopup m = null;
                m = new MenuPopup(list, PointToScreen(e.Location), 0, () => { if (menu == m) menu = null; });
                m.launchpadGlass = true;
                menu = m;
                m.Show();
            }
        }

        void MoveGhost() { if (ghost != null) ghost.MoveTo(Cursor0()); }
        void EndGhost() { dragging = false; if (ghost != null) { ghost.Close(); ghost = null; } press = -1; }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop(); vsync.Sleep();
            EndGhost();
            if (menu != null) menu.Close();
            base.OnFormClosed(e);
            MemTrim.Soon(400);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); vsync.Dispose(); if (surface != null) surface.Dispose(); if (content != null) content.Dispose(); }
            base.Dispose(disposing);
        }

        // The icon under the cursor while an app is dragged; clicks pass through it.
        sealed class Ghost : Form
        {
            readonly Surface s;
            readonly int size;
            public Ghost(Bitmap icon, int size)
            {
                this.size = size;
                FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
                Bounds = new Rectangle(-4000, -4000, size, size);
                s = new Surface(size, size);
                using (Graphics g = s.Begin())
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    if (icon != null) g.DrawImage(IconGlass.Of(icon), new Rectangle(0, 0, size, size));
                }
            }
            protected override CreateParams CreateParams
            {
                get { CreateParams cp = base.CreateParams; cp.ExStyle |= 0x80000 | 0x80 | 0x08000000 | 0x20; return cp; }
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            public void MoveTo(Point p) { if (IsHandleCreated) s.Present(Handle, p.X - size / 2, p.Y - size / 2, 230); }
            protected override void Dispose(bool disposing) { if (disposing) s.Dispose(); base.Dispose(disposing); }
        }
    }
}
