// Smart Stack edit mode, as on iOS: press and hold a card. The cards line up on a dim sheet and jiggle; drag one to reorder it, tap its
// minus badge to turn it off, tap + to add switched-off cards back, tap Done (or anywhere outside) to finish. Order and on/off are the same settings
// Settings > Dynamic Island uses. Every frame only blits cached card sprites; nothing is redrawn while they move.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        const double HoldSeconds = 0.45;
        const float EditScale = 0.82f;          // cards shrink a little while editing
        const int JiggleSteps = 4;              // sprites per side of upright
        const float JiggleStep = 0.22f;         // degrees between two sprites

        sealed class EditCard
        {
            public IIslandCard Card;
            public Spring Slot;                 // position in the list, in cards
            public readonly Surface[] Sprites = new Surface[JiggleSteps * 2 + 1];
            public Surface Lifted;              // the slightly larger copy shown while dragged
            public double Made;
            public int Generation;              // bumped when the sprites are dropped: a late worker result is discarded
            public double Phase;
            public bool Add;                    // a gallery preview: upright, with an Add button instead of the minus badge
            public Spring Appear = new Spring(1); // 0..1: fading and scaling in (or out, once removed)
            public bool FlyIn;                  // just added: drops into the stack from a little above
            public float GoneY;                 // where a removed card was, while it fades
        }

        bool editing, editClosing;
        Spring editFade = new Spring(0);        // the edit view coming in and going out
        readonly List<EditCard> editGhosts = new List<EditCard>();
        readonly List<EditCard> editCards = new List<EditCard>();
        EditCard editDrag, editLifted;
        Spring editScroll = new Spring(0), editLift = new Spring(0);
        double editScrollTo, holdT;
        float editGrab, editDragY;              // canvas units
        bool editPressDone;                     // the release that follows the long press is not a click
        Surface editShadow;
        bool gallery;                           // the + list of switched-off cards is showing
        readonly List<EditCard> galleryCards = new List<EditCard>();
        int galleryAt;                          // where an added card goes
        double editScrollKept;
        List<EditCard> Listed { get { return gallery ? galleryCards : editCards; } }
        string query = "";
        readonly LineInput searchInput = new LineInput(24);
        System.Windows.Forms.Timer searchBlink;
        IntPtr searchBack;                      // the window that had the keyboard before the search field took it
        bool searching;
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetForegroundWindow")] static extern bool EditForeground(IntPtr h);
        float GalCardW { get { return 420 - 12 - DotGutter; } }
        float GalCardH { get { return IslandCfg.CardSlot(Ds); } }
        float GalCaptionH { get { return 40 * Ds; } }
        float GalPitch { get { return GalCardH + GalCaptionH + 10 * Ds; } }
        float GalHead { get { return 84 * Ds; } }
        float GalFoot { get { return 48 * Ds; } }
        int GalleryHeight { get { return (int)(GalHead + GalFoot + GalPitch * Math.Max(1f, Math.Min(2.35f, galleryAll.Count))); } }
        readonly List<EditCard> galleryAll = new List<EditCard>();
        float ListTop { get { return gallery ? EditPill.Top + GalHead : editTop; } }
        float ListH { get { return gallery ? Math.Max(0, (float)curH - GalHead - GalFoot) : EditViewH; } }
        float Pitch { get { return gallery ? GalPitch : EditPitch; } }
        RectangleF SearchRect() { RectangleF p = EditPill; return new RectangleF(p.Left + 18, p.Top + 46 * Ds, p.Width - 36, 28 * Ds); }

        static string About(string id)
        {
            switch (id)
            {
                case "media": return "Artwork and playback controls";
                case "activities": return "Timers, downloads and charging";
                case "calendar": return "Your next events";
                case "weather": return "Weather and world clocks";
                case "worldclock": return "Analog clock and world clock cities";
                case "screenshot": return "Capture the screen, a window or an area";
                case "rings": return "Focus, water and stand-up rings";
                case "lenovo": return "Conservation and rapid charge";
                case "tools": return "Note, calculator, screenshot and record";
                case "reminders": return "Your latest notes and reminders";
                case "image-reducer": return "Make pictures smaller";
                case "image-converter": return "Change a picture's format";
                case "battery": return "This PC and connected devices";
                case "system": return "CPU, memory and disk";
                case "storage": return "Free space on your drives";
                case "pcmanager": return "Memory, storage and cleanup";
                case "activitymon": return "CPU and memory live";
                case "calculator": return "Your latest sums";
                case "quicklook": return "Preview recent files";
                case "network": return "Wi-Fi, speeds and Bluetooth";
                case "month": return "This month at a glance";
                case "sun": return "Sunrise, sunset and daylight";
                case "moonphase": return "Tonight's moon";
                case "screentime": return "Today and this week, top apps";
                case "note": return "Type, copy and clear your note";
                case "photo": return "Today over your wallpaper";
                case "yearprogress": return "Day, week and year so far";
                case "countdown": return "Days until your date";
                case "converter": return "Convert common units";
                case "recentfiles": return "Files you opened lately";
                default: return "Smart Stack widget";
            }
        }

        void FilterGallery()
        {
            galleryCards.Clear();
            foreach (EditCard c in galleryAll)
                if (query.Length == 0 || (IslandCardOrder.Name(c.Card.Id) + " " + About(c.Card.Id)).IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                {
                    c.Slot.Snap(galleryCards.Count); galleryCards.Add(c);
                }
            editScroll.Snap(0); editScrollTo = 0;
        }

        void StartSearch()
        {
            if (!searching) searchBack = Win32.GetForegroundWindow();
            searching = true;
            TakeKeyboard();
            if (searchBlink == null)
            {
                searchBlink = new System.Windows.Forms.Timer { Interval = 265 };
                searchBlink.Tick += (s, e) => { if (editing && gallery && searching) { lastHover = DateTime.Now.AddSeconds(2); StartFrames(); } else searchBlink.Stop(); };
            }
            searchBlink.Start();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int SearchGetLong(IntPtr h, int i);
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SearchSetLong(IntPtr h, int i, int v);
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")] static extern uint SearchThread(IntPtr h, IntPtr pid);
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "AttachThreadInput")] static extern bool SearchAttach(uint a, uint b, bool on);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetCurrentThreadId")] static extern uint SearchMyThread();
        bool searchNoActivate;

        // The island never takes focus (no-activate), so the keys went to the app behind it. While the picker's search
        // is open the window may take the keyboard; EndSearch puts the no-activate style back.
        void TakeKeyboard()
        {
            int ex = SearchGetLong(Handle, -20);
            if ((ex & 0x08000000) != 0) { SearchSetLong(Handle, -20, ex & ~0x08000000); searchNoActivate = true; }
            IntPtr fg = Win32.GetForegroundWindow();
            uint other = fg == IntPtr.Zero ? 0 : SearchThread(fg, IntPtr.Zero), me = SearchMyThread();
            bool attached = other != 0 && other != me && SearchAttach(me, other, true);
            try { Activate(); EditForeground(Handle); Focus(); }
            finally { if (attached) SearchAttach(me, other, false); }
        }

        void EndSearch()
        {
            if (searchNoActivate && IsHandleCreated) { SearchSetLong(Handle, -20, SearchGetLong(Handle, -20) | 0x08000000); searchNoActivate = false; }
            if (searching && searchBack != IntPtr.Zero && Win32.GetForegroundWindow() == Handle) EditForeground(searchBack);
            searching = false; query = ""; searchInput.Clear();
        }

        protected override void OnKeyPress(System.Windows.Forms.KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!editing || !gallery || !searching) return;
            e.Handled = true;
            if (e.KeyChar == (char)27) { if (query.Length == 0) { CloseGallery(editScrollKept); return; } searchInput.Clear(); }
            else if (char.IsControl(e.KeyChar)) return; // editing keys arrive through SearchKey
            else searchInput.Type(e.KeyChar);
            query = searchInput.Text;
            FilterGallery();
            lastHover = DateTime.Now.AddSeconds(3);
            StartFrames();
        }

        // Arrows, Home/End, Backspace/Delete, selection and paste in the search field.
        bool SearchKey(System.Windows.Forms.Keys key)
        {
            if (!editing || !gallery || !searching || !searchInput.Key(key)) return false;
            if (searchInput.Text != query) { query = searchInput.Text; FilterGallery(); }
            lastHover = DateTime.Now.AddSeconds(3);
            StartFrames();
            return true;
        }

        RectangleF PlusRect() { RectangleF p = EditPill; return new RectangleF(p.Left + 24, p.Top + 22, GlassD, GlassD); }

        void OpenGallery()
        {
            galleryAt = Math.Max(0, Math.Min(editCards.Count, (int)Math.Round(editScroll.Value / EditPitch)));
            editScrollKept = editScrollTo;
            gallery = true; editDrag = editLifted = null;
            foreach (IIslandCard card in GalleryCards()) galleryAll.Add(CardFor(card, true, 0));
            query = ""; FilterGallery();
            foreach (EditCard c in galleryAll) c.Appear.Snap(0);
            StartSearch(); // typing goes straight into the search field, with its cursor showing
            Wake();
        }

        void CloseGallery(double scrollTo)
        {
            gallery = false; EndSearch(); galleryClosedAt = IslandTime.Now;
            galleryAll.Clear(); galleryCards.Clear();
            editScrollTo = scrollTo; editScroll.Snap(scrollTo);
            foreach (EditCard c in editCards) if (!c.FlyIn) c.Appear.Snap(0.4);
            ScrollEdit(0);
            Wake();
        }

        void AddFromGallery(EditCard picked)
        {
            int at = Math.Min(galleryAt, editCards.Count);
            for (int i = 0; i < editCards.Count; i++) editCards[i].Slot.Snap(i < at ? i : i + 1);
            EditCard c = CardFor(SwitchCardOn(picked.Card), false, at);
            c.FlyIn = true; c.Appear = new Spring(0);
            editCards.Insert(at, c);
            IslandCardOrder.SetShown(c.Card.Id, true);
            SaveEditOrder();
            editLifted = c;                     // the stack shows it after Done
            CloseGallery(at * EditPitch);
        }

        float EditCardW { get { return (420 - 12 - DotGutter) * EditScale; } }
        float EditCardH { get { return IslandCfg.CardSlot(Ds) * EditScale; } }
        float EditPanelW { get { return EditCardW + 24; } }
        float EditPanelH { get { return EditCardH + 12 + 6 + 20 * Ds + 8; } }    // glass panel: the card with its name under it
        float EditPitch { get { return EditPanelH + 10 * Ds; } }
        float EditHead { get { return 58; } }
        float EditFoot { get { return 72 * Ds + IslandTheme.CardInset; } }
        float EditFade { get { return 18 * Ds; } }      // the list dissolves into the bottom bar
        int EditHeight { get { return (int)(EditHead + EditFoot + EditPitch * Math.Min(2.3f, Math.Max(1.3f, editCards.Count))); } }
        float EditViewH { get { return Math.Max(EditPitch, (float)curH - EditHead - EditFoot); } }
        float editTop { get { return EditPill.Top + EditHead; } }
        RectangleF EditPill { get { return new RectangleF((CanvasW - (float)curW) / 2f, TopY + IdleYOff(), (float)curW, (float)curH); } }
        RectangleF CheckRect() { RectangleF p = EditPill; return new RectangleF(p.Right - 24 - GlassD, p.Top + 22, GlassD, GlassD); }
        const float GlassD = 29;                // the round glass buttons: about 35 px on screen
        RectangleF FootButton(int i) { RectangleF p = EditPill; float d = 29 * Ds; return new RectangleF(CanvasW / 2f + (i == 0 ? -70 : 70) * Ds - d / 2, p.Bottom - EditFoot + 4 * Ds, d, d); }

        // Once per frame while the button is down on a card.

        void EnterEdit()
        {
            List<IIslandCard> l = drawnCards;
            if (l == null || l.Count == 0 || stackRect.IsEmpty) return;
            int at = StackIndex(l);
            CheckSlides(IslandCfg.Scale, l.Count);
            editCards.Clear();
            for (int i = 0; i < l.Count; i++) editCards.Add(CardFor(l[i], false, i));
            editing = true; editPressDone = true; gallery = false; editClosing = false; editFade.Snap(0);
            stackDown = stackDragging = false;
            editScroll.Snap(Math.Max(0, at * EditPitch - 4)); editScrollTo = editScroll.Value;
            // the card under the finger lifts and follows it
            editDrag = editLifted = editCards[at];
            editDragY = editTop + 4;
            editGrab = stackDragY - editDragY;
            editLift.Snap(0);
            // the first cards' jiggle sprites now, so none is drawn while they move
            float scale = IslandCfg.Scale;
            int all = 4;
            for (int i = Math.Max(0, at - 1); i <= Math.Min(editCards.Count - 1, at + 2); i++) EditSprite(editCards[i], 0, scale, ref all);
            BuildEditLayers(scale);
            editPresented = Rectangle.Empty;
            DropContentCache();
            if (HubCfg.Sounds) IslandSounds.Action();
            Wake();
        }

        // Done: the view settles out first, then the stack comes back.
        void CloseEdit()
        {
            if (!editing || editClosing) return;
            if (gallery) CloseGallery(editScrollKept);
            editClosing = true; editDrag = null;
            StartFrames();
        }

        void ExitEdit()
        {
            if (!editing) return;
            editClosing = false;
            editGhosts.Clear();
            if (!demo) SaveEditOrder();
            gallery = false; EndSearch();
            galleryAll.Clear(); galleryCards.Clear();
            if (editLifted != null) stackId = editLifted.Card.Id;
            editing = false; editDrag = editLifted = null;
            editCards.Clear();
            if (editShadow != null) { editShadow.Dispose(); editShadow = null; }
            editPresented = Rectangle.Empty; prevDirty = Rectangle.Empty;
            DropSlides();
            drawnCards = null;
            stackPos.Snap(Math.Max(0, IslandStack.Shown().FindIndex(c => c.Id == stackId)));
            stackAtId = stackId; stackAt = (int)stackPos.Value;
            lastHover = DateTime.Now;
            Wake();
        }

        static void DropSprites(EditCard c)
        {
            lock (c.Sprites)
            {
                c.Generation++;
                for (int i = 0; i < c.Sprites.Length; i++)
                    if (c.Sprites[i] != null) { c.Sprites[i].Dispose(); c.Sprites[i] = null; }
                if (c.Lifted != null) { c.Lifted.Dispose(); c.Lifted = null; }
            }
        }

        // The jiggle angles of one card, rotated from a private copy of its upright sprite: no UI objects, no UI time.
        static void RotateSprites(EditCard c, Bitmap upright, float pivotY)
        {
            int generation = c.Generation;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    using (upright)
                        for (int step = -JiggleSteps; step <= JiggleSteps; step++)
                        {
                            if (step == 0) continue;
                            if (c.Generation != generation) return;
                            var s = IslandCfg.NewSurface(upright.Width, upright.Height);
                            using (Graphics g = s.Begin())
                            {
                                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                                g.TranslateTransform(upright.Width / 2f, pivotY);
                                g.RotateTransform(step * JiggleStep);
                                g.DrawImage(upright, new RectangleF(-upright.Width / 2f, -pivotY, upright.Width, upright.Height));
                            }
                            lock (c.Sprites)
                            {
                                if (c.Generation != generation || c.Sprites[step + JiggleSteps] != null) s.Dispose();
                                else c.Sprites[step + JiggleSteps] = s;
                            }
                        }
                }
                catch (Exception ex) { Program.Log("Island edit sprites: " + ex.Message); }
            });
        }

        // The shown cards take their new order in the places shown cards held; hidden ones stay where they were.
        void SaveEditOrder()
        {
            List<string> all = IslandCardOrder.All();
            var ids = editCards.ConvertAll(c => c.Card.Id);
            int next = 0;
            for (int i = 0; i < all.Count && next < ids.Count; i++)
                if (ids.Contains(all[i])) all[i] = ids[next++];
            while (next < ids.Count) all.Add(ids[next++]);
            IslandCardOrder.Save(all);
        }

        void RemoveEditCard(EditCard c)
        {
            if (editCards.Count < 2) return; // the stack keeps at least one card
            c.GoneY = EditRect(c).Top;
            editCards.Remove(c);
            IslandCardOrder.SetShown(c.Card.Id, false);
            editGhosts.Add(c);                  // it shrinks and fades where it was while the others close up
            if (editLifted == c) editLifted = null;
            ScrollEdit(0);
        }

        void ScrollEdit(double by)
        {
            double most = Math.Max(0, Listed.Count * Pitch - ListH);
            editScrollTo = Math.Max(0, Math.Min(most, editScrollTo + by));
            lastHover = DateTime.Now;
        }

        RectangleF EditRect(EditCard c)
        {
            if (c.Add) return new RectangleF(CanvasW / 2f - GalCardW / 2f, ListTop + (float)(c.Slot.Value * GalPitch - editScroll.Value) + 14, GalCardW, GalCardH);
            float y = c == editDrag ? editDragY : editTop + 4 + (float)(c.Slot.Value * EditPitch - editScroll.Value);
            return new RectangleF(CanvasW / 2f - EditPanelW / 2f, y, EditPanelW, EditPanelH);
        }

        RectangleF DoneRect()
        {
            RectangleF p = EditPill;
            return new RectangleF(CanvasW / 2f - 44 * Ds, p.Bottom - 40 * Ds, 88 * Ds, 28 * Ds);
        }

        void EditMouseDown(MouseEventArgs e)
        {
            editPressDone = false;
            if (e.Button != MouseButtons.Left || editClosing) return;
            if (gallery && DoneRect().Contains(e.Location)) { CloseGallery(editScrollKept); editPressDone = true; return; }
            if (!gallery && RectangleF.Inflate(CheckRect(), 6, 6).Contains(e.Location)) { CloseEdit(); editPressDone = true; return; }
            if (!gallery)
                for (int i = 0; i < 2; i++)
                    if (RectangleF.Inflate(FootButton(i), 22 * Ds, 16 * Ds).Contains(e.Location))
                    {
                        string key = i == 0 ? "island-smart-rotate" : "island-suggestions";
                        SetCfg.SetBool(key, !SetCfg.GetBool(key, false));
                        editPressDone = true; StartFrames(); return;
                    }
            if (gallery)
            {
                editPressDone = true;
                if (SearchRect().Contains(e.Location)) { StartSearch(); searchInput.Click(e.X); StartFrames(); return; }
                if (e.Y >= ListTop && e.Y <= ListTop + ListH)
                    foreach (EditCard c in galleryCards)
                    {
                        RectangleF r = EditRect(c);
                        if (new RectangleF(r.Left, r.Top - 8, r.Width + 8, r.Height + GalCaptionH + 8).Contains(e.Location)) { AddFromGallery(c); return; }
                    }
                if (!EditPill.Contains(e.Location)) ExitEdit();
                return;
            }
            if (RectangleF.Inflate(PlusRect(), 6, 6).Contains(e.Location)) { OpenGallery(); editPressDone = true; return; }
            bool inList = e.Y >= editTop && e.Y <= editTop + EditViewH;
            if (inList)
                foreach (EditCard c in editCards)
                {
                    RectangleF r = EditRect(c);
                    float dx = e.X - (r.Left + 13), dy = e.Y - (r.Top + 13), reach = 14 * Ds;
                    if (dx * dx + dy * dy <= reach * reach) { RemoveEditCard(c); editPressDone = true; Wake(); return; }
                    if (!r.Contains(e.Location)) continue;
                    editDrag = editLifted = c; editDragY = r.Top; editGrab = e.Y - r.Top;
                    Capture = true;
                    StartFrames();
                    return;
                }
            CloseEdit(); editPressDone = true; // a press outside the cards finishes
        }

        void EditMouseMove(MouseEventArgs e)
        {
            if (editDrag == null) return;
            if (e.Button != MouseButtons.Left) { EditDrop(); return; }
            editDragY = Math.Max(editTop - EditCardH / 2, Math.Min(editTop + EditViewH - EditCardH / 2, e.Y - editGrab));
            lastHover = DateTime.Now;
            StartFrames();
        }

        void EditDrop()
        {
            if (editDrag == null) return;
            // it settles from where the finger left it
            editDrag.Slot.Snap((editDragY - editTop - 4 + editScroll.Value) / EditPitch);
            editDrag = null;
            if (!demo) SaveEditOrder();
            StartFrames();
        }

        void StepEdit(double dt)
        {
            if (editDrag != null)
            {
                lastHover = DateTime.Now;
                float edge = EditCardH * 0.35f;
                if (editDragY < editTop - 2) ScrollEdit(-EditPitch * 3 * dt);
                else if (editDragY + EditCardH > editTop + EditViewH + edge) ScrollEdit(EditPitch * 3 * dt);
                int to = (int)Math.Round((editDragY - editTop - 4 + editScroll.Value) / EditPitch);
                to = Math.Max(0, Math.Min(editCards.Count - 1, to));
                int from = editCards.IndexOf(editDrag);
                if (to != from) { editCards.RemoveAt(from); editCards.Insert(to, editDrag); }
            }
            for (int i = 0; i < editCards.Count; i++)
            {
                EditCard c = editCards[i];
                if (c == editDrag) continue;
                if (c.Slot.IsSettled(i, 0.003)) c.Slot.Snap(i); else c.Slot.Step(i, IslandTheme.ListSpring, 1.0, dt); // critically damped: no bounce
            }
            if (editScroll.IsSettled(editScrollTo, 0.3)) editScroll.Snap(editScrollTo); else editScroll.Step(editScrollTo, IslandTheme.ListSpring, 1.0, dt);
            double fade = editClosing ? 0 : 1;
            if (editFade.IsSettled(fade, 0.01)) editFade.Snap(fade); else editFade.Step(fade, editClosing ? IslandTheme.FadeOut : IslandTheme.FadeIn, 1.0, dt);
            foreach (EditCard c in Listed)
                if (c.Appear.IsSettled(1, 0.005)) { c.Appear.Snap(1); c.FlyIn = false; } else c.Appear.Step(1, 16, 1.0, dt);
            for (int i = editGhosts.Count - 1; i >= 0; i--)
            {
                EditCard c = editGhosts[i];
                if (c.Appear.IsSettled(0, 0.02)) editGhosts.RemoveAt(i); else c.Appear.Step(0, 22, 1.0, dt);
            }
            if (editClosing && editFade.Value <= 0.01) { ExitEdit(); return; }
            double lift = editDrag != null ? 1 : 0;
            if (editLift.IsSettled(lift, 0.003)) editLift.Snap(lift); else editLift.Step(lift, 24, 1.0, dt);
        }

        // One card at one jiggle angle, with its minus badge. Missing angles show upright; at most "budget" cards are drawn.
        Surface EditSprite(EditCard c, int step, float us, ref int budget)
        {
            Surface s = c.Sprites[step + JiggleSteps] ?? c.Sprites[JiggleSteps];
            if (s != null) return s;
            if (budget <= 0) return null;
            budget--;
            int px = (int)Math.Floor(stackArea.Left * us), py = (int)Math.Floor(stackArea.Top * us);
            Surface card = Slide(c.Card, us, px, py);
            RectangleF tile = TileRect(stackPill, stackArea.Top, stackArea.Height, slidesCount);
            var src = new RectangleF(tile.Left * us - px, tile.Top * us - py, tile.Width * us, tile.Height * us);
            float pad = 14 * Ds, cw = c.Add ? GalCardW : EditCardW, ch = c.Add ? GalCardH : EditCardH;
            float bw = c.Add ? cw : EditPanelW, bh = c.Add ? ch : EditPanelH;
            float w = bw + 2 * pad, h = bh + (c.Add ? GalCaptionH : 0) + 2 * pad;
            s = IslandCfg.NewSurface((int)Math.Ceiling(w * us), (int)Math.Ceiling(h * us));
            using (Graphics g = s.Begin())
            {
                g.ScaleTransform(us, us);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TranslateTransform(w / 2, pad + bh / 2);
                var r = new RectangleF(-cw / 2, c.Add ? -ch / 2 : -bh / 2 + 12, cw, ch);
                if (!c.Add)
                {
                    var panel = new RectangleF(-bw / 2, -bh / 2, bw, bh);
                    using (GraphicsPath p = Continuous(panel, 26f))
                    using (var glass = new SolidBrush(Color.FromArgb(34, 255, 255, 255)))
                    using (var rim = new Pen(Color.FromArgb(46, 255, 255, 255), 1f)) { g.FillPath(glass, p); if (!GlassRim.Around(g, panel, 26f, GlassRim.Soft)) g.DrawPath(rim, p); }
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    {
                        Typography.Prepare(g);
                        g.DrawStringAA(IslandCardOrder.Name(c.Card.Id), nameFont, Brushes.White, new RectangleF(-bw / 2 + 10, r.Bottom + 6, bw - 20, 20 * Ds), sf);
                    }
                }
                using (GraphicsPath p = Continuous(r, c.Add ? 22f : 22f * EditScale))
                using (var back = new SolidBrush(IslandGlass.SheetColor)) g.FillPath(back, p); // opaque, so a lifted card covers the others
                g.DrawImage(card.Bitmap, r, src, GraphicsUnit.Pixel);
                if (c.Add)
                {
                    // the name and a line about it sit under the preview, never on it
                    using (var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    using (var dim = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
                    {
                        Typography.Prepare(g);
                        g.DrawStringAA(IslandCardOrder.Name(c.Card.Id), boldFont, Brushes.White, new RectangleF(r.Left + 6, r.Bottom + 2, cw - 12, 20 * Ds), sf);
                        g.DrawStringAA(About(c.Card.Id), nameFont, dim, new RectangleF(r.Left + 6, r.Bottom + 2 + 19 * Ds, cw - 12, 18 * Ds), sf);
                    }
                    float d = 24 * Ds, bx = r.Right - 14, by = r.Top + 5;
                    using (var b = new SolidBrush(Color.FromArgb(48, 209, 88))) g.FillEllipse(b, bx - d / 2, by - d / 2, d, d);
                    using (var pen = new Pen(Color.White, 2.4f * Ds) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    {
                        g.DrawLine(pen, bx - d * 0.24f, by, bx + d * 0.24f, by);
                        g.DrawLine(pen, bx, by - d * 0.24f, bx, by + d * 0.24f);
                    }
                }
                else
                {
                    float d = 16 * Ds, bx = r.Left + 1, by = r.Top + 1; // on the corner, inside the panel
                    using (var b = new SolidBrush(Color.FromArgb(235, 120, 120, 128))) g.FillEllipse(b, bx - d / 2, by - d / 2, d, d);
                    using (var pen = new Pen(Color.White, 2.2f * Ds) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(pen, bx - d * 0.24f, by, bx + d * 0.24f, by);
                }
            }
            c.Sprites[JiggleSteps] = s;
            c.Made = IslandTime.Now;
            if (!c.Add) RotateSprites(c, s.Bitmap.Clone(new Rectangle(0, 0, s.Width, s.Height), System.Drawing.Imaging.PixelFormat.Format32bppPArgb), (pad + bh / 2) * us);
            return s;
        }

        Surface EditShadow(float us)
        {
            if (editShadow != null) return editShadow;
            float pad = 14 * Ds;
            editShadow = IslandCfg.NewSurface((int)Math.Ceiling((EditPanelW + 2 * pad) * us), (int)Math.Ceiling((EditPanelH + 2 * pad) * us));
            using (Graphics g = editShadow.Begin())
            {
                g.ScaleTransform(us, us);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var b = new SolidBrush(Color.FromArgb(22, 0, 0, 0)))
                    for (int i = 6; i >= 1; i--)
                        using (GraphicsPath p = Continuous(RectangleF.Inflate(new RectangleF(pad, pad, EditPanelW, EditPanelH), i * 2, i * 2), 22f + i)) g.FillPath(b, p);
            }
            return editShadow;
        }

        Surface chromeTop, chromeBottom;
        readonly Dictionary<string, Surface[]> chromeSets = new Dictionary<string, Surface[]>();

        void DropChrome()
        {
            foreach (Surface[] set in chromeSets.Values) { set[0].Dispose(); set[1].Dispose(); }
            chromeSets.Clear(); chromeTop = chromeBottom = null;
        }

        string EditKind()
        {
            if (editClosing) return "edit-exit";
            if (editFade.Value < 0.98 || !(springH.IsSettled(targetH, 0.5))) return gallery ? "picker-open" : "edit-enter";
            if (gallery) { foreach (EditCard c in galleryCards) if (c.Appear.Value < 0.98) return "picker-open"; return "picker"; }
            if (IslandTime.Now - galleryClosedAt < 0.5) return "picker-close";
            return editDrag != null ? "drag" : "jiggle";
        }
        double galleryClosedAt;

        // The buttons and labels, drawn only when something on them changes (the panel's width is fixed).
        void BuildChrome(float us)
        {
            bool rotate = SetCfg.GetBool("island-smart-rotate", false), suggest = SetCfg.GetBool("island-suggestions", false);
            string key = gallery ? "g|" + searchInput.State + "|" + searching + "|" + (searching && LineInput.BlinkOn) : "e|" + rotate + "|" + suggest;
            float w = TabPage, topH = gallery ? GalHead : EditHead, bottomH = gallery ? GalFoot : EditFoot;
            Surface[] kept;
            if (chromeSets.TryGetValue(key, out kept)) { chromeTop = kept[0]; chromeBottom = kept[1]; return; }
            if (chromeSets.Count > 12) DropChrome();
            chromeTop = IslandCfg.NewSurface((int)Math.Ceiling(w * us), (int)Math.Ceiling(topH * us));
            if (!gallery) bottomH += EditFade;
            chromeBottom = IslandCfg.NewSurface((int)Math.Ceiling(w * us), (int)Math.Ceiling(bottomH * us));
            chromeSets[key] = new[] { chromeTop, chromeBottom };
            RectangleF pill = EditPill;
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            using (var dim = new SolidBrush(Color.FromArgb(140, 255, 255, 255)))
            {
                using (Graphics g = chromeTop.Begin())
                {
                    // pill coordinates, whatever the panel's current width is mid-spring
                    g.ScaleTransform(us, us);
                    g.TranslateTransform(-(CanvasW - w) / 2f, -pill.Top);
                    g.SmoothingMode = SmoothingMode.AntiAlias; Typography.Prepare(g);
                    var full = new RectangleF((CanvasW - w) / 2f, pill.Top, w, pill.Height);
                    if (gallery)
                    {
                        g.DrawStringAA("Add Widgets", boldFont, Brushes.White, new RectangleF(full.Left, full.Top + 12 * Ds, full.Width, 26 * Ds), sf);
                        var q = new RectangleF(full.Left + 18, full.Top + 46 * Ds, full.Width - 36, 28 * Ds);
                        using (var path = Layered.RoundedRect(q, q.Height / 2f))
                        using (var b = new SolidBrush(Color.FromArgb(searching ? 56 : 36, 255, 255, 255))) g.FillPath(b, path);
                        float gx0 = q.Left + 15 * Ds, gy0 = q.Top + q.Height / 2 - 1;
                        using (var pen = new Pen(dim, 1.6f * Ds)) { g.DrawEllipse(pen, gx0 - 5 * Ds, gy0 - 5 * Ds, 9 * Ds, 9 * Ds); g.DrawLine(pen, gx0 + 3 * Ds, gy0 + 3 * Ds, gx0 + 7 * Ds, gy0 + 7 * Ds); }
                        searchInput.Draw(g, new RectangleF(q.Left + 28 * Ds, q.Top, q.Width - 40 * Ds, q.Height), bodyFont, Color.White, Color.FromArgb(10, 132, 255), Color.FromArgb(140, 255, 255, 255), "Search widgets", searching);
                    }
                    else
                    {
                        var plus = new RectangleF(full.Left + 24, full.Top + 22, GlassD, GlassD);
                        var ok = new RectangleF(full.Right - 24 - GlassD, full.Top + 22, GlassD, GlassD);
                        foreach (RectangleF q in new[] { plus, ok })
                            using (var b = new SolidBrush(Color.FromArgb(44, 255, 255, 255)))
                            using (var rim = new Pen(Color.FromArgb(22, 255, 255, 255), 1f)) { g.FillEllipse(b, q); g.DrawEllipse(rim, q); }
                        using (var pen = new Pen(Color.White, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        {
                            float mx = plus.Left + plus.Width / 2, my = plus.Top + plus.Height / 2, arm = 6.5f;
                            g.DrawLine(pen, mx - arm, my, mx + arm, my);
                            g.DrawLine(pen, mx, my - arm, mx, my + arm);
                            float cx = ok.Left + ok.Width / 2, cy = ok.Top + ok.Height / 2;
                            g.DrawLines(pen, new[] { new PointF(cx - 6.5f, cy), new PointF(cx - 2, cy + 4.5f), new PointF(cx + 6.5f, cy - 4.5f) });
                        }
                    }
                }
                using (Graphics g = chromeBottom.Begin())
                {
                    g.ScaleTransform(us, us);
                    g.SmoothingMode = SmoothingMode.AntiAlias; Typography.Prepare(g);
                    float mid = w / 2f;
                    if (gallery)
                    {
                        var done = new RectangleF(mid - 44 * Ds, bottomH - 40 * Ds, 88 * Ds, 28 * Ds);
                        using (var path = Layered.RoundedRect(done, done.Height / 2f))
                        using (var b = new SolidBrush(Color.FromArgb(48, 255, 255, 255))) g.FillPath(b, path);
                        g.DrawStringAA("Back", boldFont, Brushes.White, done, sf);
                    }
                    else
                    {
                        // a fade, then solid, inside the panel's rounded bottom
                        using (GraphicsPath inside = Continuous(new RectangleF(IslandTheme.CardInset + 0.5f, bottomH - IslandTheme.CardInset - 120, w - 2 * IslandTheme.CardInset - 1, 120), IslandTheme.SheetRadius)) g.SetClip(inside);
                        using (var down = new LinearGradientBrush(new RectangleF(0, -1, w, EditFade + 2), Color.FromArgb(0, IslandTheme.Sheet), IslandTheme.Sheet, 90f))
                            g.FillRectangle(down, 0, 0, w, EditFade);
                        using (var solid = new SolidBrush(IslandTheme.Sheet)) g.FillRectangle(solid, 0, EditFade, w, bottomH - EditFade);
                        g.ResetClip();
                        for (int i = 0; i < 2; i++)
                        {
                            bool on = i == 0 ? rotate : suggest;
                            float d = 29 * Ds;
                            var q = new RectangleF(mid + (i == 0 ? -70 : 70) * Ds - d / 2, EditFade + 4 * Ds, d, d);
                            using (var b = new SolidBrush(on ? Color.FromArgb(10, 132, 255) : Color.FromArgb(48, 255, 255, 255))) g.FillEllipse(b, q);
                            float cx = q.Left + q.Width / 2, cy = q.Top + q.Height / 2, u = q.Width / 32f;
                            using (var pen = new Pen(Color.White, 2f * u) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                                if (i == 0)
                                    for (int half = 0; half < 2; half++)
                                    {
                                        float from = half * 180 - 160, sweep = 130;
                                        g.DrawArc(pen, cx - 7.5f * u, cy - 7.5f * u, 15 * u, 15 * u, from, sweep);
                                        double end = (from + sweep) * Math.PI / 180;
                                        float tx = cx + (float)Math.Cos(end) * 7.5f * u, ty = cy + (float)Math.Sin(end) * 7.5f * u;
                                        float dx = -(float)Math.Sin(end), dy = (float)Math.Cos(end); // along the arc
                                        g.FillPolygon(Brushes.White, new[] { new PointF(tx + dx * 4 * u, ty + dy * 4 * u), new PointF(tx - dy * 3 * u, ty + dx * 3 * u), new PointF(tx + dy * 3 * u, ty - dx * 3 * u) });
                                    }
                                else
                                    foreach (var star in new[] { new[] { -2f, 1f, 8f }, new[] { 6.5f, -6f, 3.8f } })
                                        using (var shape = new GraphicsPath())
                                        {
                                            float sx = cx + star[0] * u, sy = cy + star[1] * u, a = star[2] * u, k = a * 0.18f;
                                            shape.AddBezier(sx, sy - a, sx + k, sy - k, sx + k, sy - k, sx + a, sy);
                                            shape.AddBezier(sx + a, sy, sx + k, sy + k, sx + k, sy + k, sx, sy + a);
                                            shape.AddBezier(sx, sy + a, sx - k, sy + k, sx - k, sy + k, sx - a, sy);
                                            shape.AddBezier(sx - a, sy, sx - k, sy - k, sx - k, sy - k, sx, sy - a);
                                            g.FillPath(Brushes.White, shape);
                                        }
                            g.DrawStringAA(i == 0 ? "Smart Rotate" : "Suggestions", nameFont, Brushes.White, new RectangleF(cx - 66 * Ds, q.Bottom + 1, 132 * Ds, 17 * Ds), sf);
                            g.DrawStringAA(on ? "On" : "Off", nameFont, dim, new RectangleF(cx - 66 * Ds, q.Bottom + 15 * Ds, 132 * Ds, 17 * Ds), sf);
                        }
                    }
                }
            }
        }
    }
}
