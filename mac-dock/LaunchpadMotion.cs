// Launchpad motion: the folder open/close and category slide transitions, and wheel / precision touchpad scrolling.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class MissionControl
    {
        // ---------- transitions ----------

        // Both states are drawn once into bitmaps; each frame only blends the two (the folder one scaled and faded,
        // the grid behind it dimmed) into the panel's rectangle. Nothing is laid out or redrawn while it moves.
        enum Motions { FolderOpen, FolderClose, SlideNext, SlidePrevious }
        const double FolderOpenSecs = 0.22, FolderCloseSecs = 0.18, SlideSecs = 0.18;
        Bitmap trFrom, trTo;
        Rectangle trArea;
        Motions trKind;
        PointF trOrigin;
        double trT, trCost;
        int trFrames;
        bool composing; // the target state is being drawn for a transition: don't show it yet

        bool InTransition { get { return trFrom != null; } }

        // The centre of a folder's tile on the main grid, in window pixels.
        PointF FolderOrigin(string folder)
        {
            int offset = (int)Math.Round(scroll.Value);
            foreach (Tile t in tiles)
                if (t.Folder != null && string.Equals(t.Folder, folder, StringComparison.OrdinalIgnoreCase))
                {
                    Rectangle icon = t.IconRect; Shift(ref icon, offset);
                    return new PointF(icon.Left + icon.Width / 2f, icon.Top + icon.Height / 2f);
                }
            Rectangle pn = PanelRect;
            return new PointF(pn.Left + pn.Width / 2f, pn.Top + pn.Height / 2f);
        }

        // Applies "change" (a new folder or category) with its animation. PopAnim.On covers both "Animate menus and
        // panels" and Windows' animation effects setting.
        void Animate(Motions kind, string folder, Action change)
        {
            EndTransition();
            if (!PopAnim.On || page != Page.Apps || surface == null || closing || prog < 1) { change(); return; }
            Rectangle area = kind == Motions.FolderOpen || kind == Motions.FolderClose
                ? Rectangle.Union(Rectangle.Inflate(PanelRect, 24, 24), PillRect) : PanelClip;
            area.Intersect(new Rectangle(0, 0, surface.Width, surface.Height));
            if (dirty) { composing = true; Render(); composing = false; }
            PointF origin = kind == Motions.FolderOpen ? FolderOrigin(folder) : PointF.Empty;
            Bitmap from = surface.Bitmap.Clone(area, PixelFormat.Format32bppPArgb);
            change();
            if (kind == Motions.FolderClose) origin = FolderOrigin(folder);
            lastStaticKey = int.MinValue;
            composing = true; Render(); composing = false;
            dirty = false;
            trTo = surface.Bitmap.Clone(area, PixelFormat.Format32bppPArgb);
            trFrom = from; trArea = area; trKind = kind; trOrigin = new PointF(origin.X - area.X, origin.Y - area.Y);
            trT = 0; trCost = 0; trFrames = 0;
            Compose();
            clock.Reset();
            Kick();
        }

        void StepTransition(double dt)
        {
            double secs = trKind == Motions.FolderOpen ? FolderOpenSecs : trKind == Motions.FolderClose ? FolderCloseSecs : SlideSecs;
            trT = Math.Min(1, trT + Math.Min(dt, 0.034) / secs);
            if (trT >= 1) EndTransition(); else Compose();
        }

        // Drops the bitmaps; the next frame is a normal full render of the new state.
        void EndTransition()
        {
            if (!InTransition) return;
            if (trFrames > 1) Program.Log("Launchpad " + trKind + ": " + trFrames + " frames, average " + (trCost / trFrames).ToString("0.0") + " ms, refresh " + (vsync.Dt * 1000).ToString("0.0") + " ms");
            trFrom.Dispose(); trTo.Dispose(); trFrom = trTo = null;
            lastStaticKey = int.MinValue;
            dirty = true;
        }

        void Compose()
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            float e = (float)Tokens.EaseOut(trT);
            if (trKind == Motions.FolderOpen) Blend(trFrom, trTo, e, 0.9f + 0.1f * e, 0, 0, 0.22f * e);
            else if (trKind == Motions.FolderClose) Blend(trTo, trFrom, 1 - e, 1 - 0.1f * e, 0, 0, 0.22f * (1 - e));
            else
            {
                int d = trKind == Motions.SlideNext ? 1 : -1;
                Blend(trFrom, trTo, e, 1, (int)Math.Round(-d * 36 * e), (int)Math.Round(d * 36 * (1 - e)), 0);
            }
            PresentFrame(trArea);
            trCost += (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            trFrames++;
        }

        // result = under (shifted by underX, darkened by dim) -> over (shifted by overX, scaled about trOrigin) at "alpha".
        // A straight cross-blend of premultiplied pixels, so the see-through glass never doubles up.
        unsafe void Blend(Bitmap under, Bitmap over, float alpha, float scale, int underX, int overX, float dim)
        {
            var all = new Rectangle(0, 0, trArea.Width, trArea.Height);
            BitmapData dd = surface.Bitmap.LockBits(trArea, ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            BitmapData ud = under.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            BitmapData od = over.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                IntPtr d0 = dd.Scan0, u0 = ud.Scan0, o0 = od.Scan0;
                int ds = dd.Stride, us = ud.Stride, os = od.Stride, w = all.Width, h = all.Height;
                uint f = (uint)Math.Max(0, Math.Min(256, (int)(alpha * 256))), k = (uint)(dim * 256);
                int step = (int)(65536 / scale);
                float ox = trOrigin.X, oy = trOrigin.Y;
                int x0 = (int)((ox + (0.5f - overX - ox) / scale - 0.5f) * 65536);
                System.Threading.Tasks.Parallel.For(0, h, y =>
                {
                    uint* d = (uint*)((byte*)d0 + (long)y * ds);
                    uint* a = (uint*)((byte*)u0 + (long)y * us);
                    int v = (int)((oy + (y + 0.5f - oy) / scale - 0.5f) * 65536), row = v >> 16;
                    bool inRow = v >= 0 && row < h - 1;
                    uint fy = (uint)(v >> 8) & 255;
                    uint* p = (uint*)((byte*)o0 + (long)(inRow ? row : 0) * os), q = (uint*)((byte*)o0 + (long)(inRow ? row + 1 : 0) * os);
                    for (int x = 0, u = x0; x < w; x++, u += step)
                    {
                        int ax = x - underX;
                        uint below = a[ax < 0 ? 0 : ax >= w ? w - 1 : ax];
                        uint sa = below >> 24;
                        if (k != 0 && sa > 4) // a black veil inside the panel only
                        {
                            uint g = 256 - k;
                            below = ((sa + (((255 - sa) * k) >> 8)) << 24) | ((((below & 0x00FF00FF) * g) >> 8) & 0x00FF00FF) | ((((below & 0x0000FF00) * g) >> 8) & 0x0000FF00);
                        }
                        int col = u >> 16;
                        if (!inRow || u < 0 || col >= w - 1) { d[x] = below; continue; }
                        uint fx = (uint)(u >> 8) & 255;
                        uint top = scale == 1 ? p[col] : Lerp(Lerp(p[col], p[col + 1], fx), Lerp(q[col], q[col + 1], fx), fy);
                        d[x] = Lerp(below, top, f);
                    }
                });
            }
            finally { surface.Bitmap.UnlockBits(dd); under.UnlockBits(ud); over.UnlockBits(od); }
        }

        // "f" of 256 towards q, two channels per multiply.
        static uint Lerp(uint p, uint q, uint f)
        {
            if (p == q) return p;
            uint g = 256 - f;
            return ((((p & 0x00FF00FF) * g + (q & 0x00FF00FF) * f) >> 8) & 0x00FF00FF) | ((((p >> 8) & 0x00FF00FF) * g + ((q >> 8) & 0x00FF00FF) * f) & 0xFF00FF00);
        }

        // The main grid's painted cache is set aside while a folder is open, so going back starts moving at once.
        Bitmap keptGrid;
        int keptStamp;
        HashSet<string> keptIcons;

        void KeepGrid()
        {
            if (gridCache == null) return;
            if (keptGrid != null) keptGrid.Dispose();
            keptGrid = gridCache; keptStamp = gridStamp; gridCache = null;
            keptIcons = new HashSet<string>();
            foreach (Tile t in gridHasIcon) if (t.Target != null) keptIcons.Add(t.Target);
        }

        void TakeKeptGrid(int stamp)
        {
            if (keptGrid == null || stamp != keptStamp || keptGrid.Width != Width) return;
            if (gridCache != null) gridCache.Dispose();
            gridCache = keptGrid; keptGrid = null; gridStamp = stamp; gridHasIcon.Clear();
            foreach (Tile t in tiles)
            {
                if (t.Folder != null || t.Target == null || !keptIcons.Contains(t.Target)) continue;
                if (t.Icon == null) lock (tileIconCache) tileIconCache.TryGetValue(t.Target, out t.Icon);
                if (t.Icon != null) gridHasIcon.Add(t);
            }
        }

        // ---------- categories ----------

        void SetCategory(string next)
        {
            if (next == category && search.Length == 0) return;
            int was = Array.IndexOf(Categories, category), now = Array.IndexOf(Categories, next);
            Animate(now >= was ? Motions.SlideNext : Motions.SlidePrevious, null, () =>
            {
                category = next;
                search = "";
                selected = -1; hover = -1;
                scroll = new Spring(0); scrollGoal = 0;
                ApplyFilter(); LayoutAll();
                if (now >= 0)
                {
                    Rectangle chip = chipRects[now], row = ChipRow; // keep the lit chip in view
                    if (chip.Left < chipScroll) chipScroll = chip.Left;
                    else if (chip.Right > chipScroll + row.Width) chipScroll = chip.Right - row.Width;
                }
                dirty = true;
            });
            Kick();
        }

        // ---------- wheel and touchpad ----------

        // Wheel deltas already carry the Windows touchpad direction setting (natural by default), so they are used as
        // they come: content follows the fingers. A precision touchpad sends many small deltas, and its own inertia
        // after the fingers lift, so those move the content 1:1 with no extra easing; a mouse notch glides.
        const int GestureGapMs = 180, SwipeUnits = 200;
        int wheelTick = Environment.TickCount - 10000;
        bool wheelTouch, swiped;
        double sumX, sumY, chipFraction;

        void Wheel(int delta, bool horizontal, Point at)
        {
            if (page != Page.Apps || delta == 0 || dragSource != null) return;
            if (fullStyle) { FullWheel(delta, horizontal); return; }
            int now = Environment.TickCount;
            if (unchecked(now - wheelTick) > GestureGapMs) { wheelTouch = false; swiped = false; sumX = sumY = 0; edgeSpent = 0; lastPush = 0; }
            wheelTick = now;
            if (delta % 120 != 0) wheelTouch = true; // stays a touchpad until the stream pauses, whatever a fast flick sends
            if (horizontal) sumX += delta; else sumY += delta;

            if (openFolder == null && ChipRow.Contains(at))
            {
                EndTransition();
                chipFraction += (horizontal ? delta : -delta) * (wheelTouch || horizontal ? 1.0 : 0.5);
                int px = (int)chipFraction; chipFraction -= px;
                int next = Math.Max(0, Math.Min(Math.Max(0, chipTotal - ChipRow.Width), chipScroll + px));
                if (next == chipScroll) return;
                chipScroll = next;
                dirty = true; Kick();
                return;
            }
            if (horizontal)
            {
                // One category per sideways swipe; the small sideways drift of a vertical scroll doesn't count.
                if (swiped || openFolder != null || search.Length > 0 || Math.Abs(sumX) < Math.Abs(sumY) * 1.5 || Math.Abs(sumX) < (wheelTouch ? SwipeUnits : 120)) return;
                swiped = true;
                int i = Array.IndexOf(Categories, category) + Math.Sign(sumX);
                if (i >= 0 && i < Categories.Length) SetCategory(Categories[i]);
                else if (panelStyle && i < 0) SetCategory("All");
                return;
            }
            if (swiped || Math.Abs(sumX) > Math.Abs(sumY) * 1.5) return;
            EndTransition();
            if (wheelTouch) TouchScroll(-delta); else NotchScroll(-delta * 0.9);
            Kick();
        }

        // ---------- scroll physics ----------

        // Glide: a spring to scrollGoal (wheel, keyboard, the settle back from an edge). Touch: following the touchpad.
        // Drag: following the pointer. Fling: coasting after a drag. Past an end the content stretches like a rubber
        // band and springs back.
        enum Scrolls { Glide, Touch, Drag, Fling }
        Scrolls scrollMode;
        double goalSet;       // the goal the physics last set: any other value came from outside (keys, layout, view change)
        double pull;          // unstretched position while following fingers or the pointer
        double glideOmega = 16, lastPush;
        int fading, edgeSpent; // shrinking touchpad deltas in a row (its inertia); the end a finished bounce came from

        double ClampScroll(double v) { return Math.Max(0, Math.Min(maxScroll, v)); }

        // Position shown for an unstretched position: 1:1 inside the content, ever stiffer past an end.
        double Stretch(double v)
        {
            double edge = ClampScroll(v), over = v - edge, room = Math.Max(1, fullStyle ? Width : ContentArea.Height);
            return over == 0 ? v : edge + Math.Sign(over) * room * (1 - 1 / (Math.Abs(over) * 0.55 / room + 1));
        }

        double Unstretch(double shown)
        {
            double edge = ClampScroll(shown), over = shown - edge, room = Math.Max(1, fullStyle ? Width : ContentArea.Height);
            double part = Math.Min(0.9, Math.Abs(over) / room);
            return over == 0 ? shown : edge + Math.Sign(over) * part * room / (0.55 * (1 - part));
        }

        void Glide(double goal, double omega) { scrollMode = Scrolls.Glide; glideOmega = omega; scrollGoal = goalSet = goal; }

        // A mouse notch glides; one that runs past an end gives the content a short push beyond it.
        void NotchScroll(double move)
        {
            double want = ClampScroll(scrollGoal) + move, goal = ClampScroll(want);
            if (want != goal) scroll.Velocity = Math.Sign(want - goal) * Math.Min(900, Math.Abs(want - goal) * 10);
            edgeSpent = 0;
            Glide(goal, 12);
        }

        // Windows sends a touchpad's own inertia as more wheel messages, with no "fingers lifted" signal: shrinking
        // deltas past an end are taken as that inertia, so the band lets go once and ignores the rest of the stream.
        void TouchScroll(double move)
        {
            int dir = Math.Sign(move);
            if (edgeSpent == dir) return;
            edgeSpent = 0;
            double size = Math.Abs(move);
            fading = size < lastPush ? fading + 1 : size > lastPush ? 0 : fading;
            lastPush = size;
            if (scrollMode != Scrolls.Touch) { pull = Unstretch(scroll.Value); fading = 0; }
            bool wasInside = pull == ClampScroll(pull);
            pull += move;
            double edge = ClampScroll(pull);
            if (pull != edge && Math.Sign(pull - edge) == dir && fading >= 3)
            {
                // Coasting into an end: one bounce at the speed it arrived with.
                if (wasInside) scroll.Velocity = dir * Math.Min(2200, Math.Max(Math.Abs(scroll.Velocity), size * 60));
                edgeSpent = dir;
                Glide(edge, 15);
                return;
            }
            scrollMode = Scrolls.Touch;
            scrollGoal = goalSet = Stretch(pull);
        }

        // One frame of whatever is moving the grid. True while it moves (or fingers are still on it).
        bool StepScroll(double dt)
        {
            if (scrollGoal != goalSet) { scrollMode = Scrolls.Glide; glideOmega = 16; goalSet = scrollGoal; edgeSpent = 0; }
            double was = scroll.Value;
            bool held = false;
            if (scrollMode == Scrolls.Drag)
            {
                if (panning && (MouseButtons & System.Windows.Forms.MouseButtons.Left) != 0) held = true;
                else { panArmed = panning = false; Glide(ClampScroll(scroll.Value), 14); } // closed or lost mid-drag
            }
            else if (scrollMode == Scrolls.Fling)
            {
                scroll.Velocity *= Math.Exp(-2.0 * dt); // the iOS "normal" deceleration rate
                scroll.Value += scroll.Velocity * dt;
                if (scroll.Value != ClampScroll(scroll.Value)) Glide(ClampScroll(scroll.Value), 14); // bounce, keeping the speed
                else
                {
                    scrollGoal = goalSet = scroll.Value;
                    if (Math.Abs(scroll.Velocity) < 15) { scroll.Velocity = 0; scrollMode = Scrolls.Glide; }
                    else held = true;
                }
            }
            else if (scrollMode == Scrolls.Touch)
            {
                // A short, stiff follow evens out the touchpad's uneven message timing; silence means the fingers left.
                if (unchecked(Environment.TickCount - wheelTick) > 80) Glide(fullStyle ? gridPage * Width : ClampScroll(scrollGoal), 15);
                else { held = true; scroll.Step(scrollGoal, 45, 1, dt); }
            }
            if (scrollMode == Scrolls.Glide && !scroll.IsSettled(scrollGoal, 0.3))
            {
                scroll.Step(scrollGoal, glideOmega, 1, dt); // critically damped: nothing wobbles
                held = true;
                if (scroll.IsSettled(scrollGoal, 0.3)) scroll.Snap(scrollGoal);
            }
            if (Math.Round(was) != Math.Round(scroll.Value)) { dirty = true; hover = -1; hoverAction = false; }
            else if (!dirty) statLast = 0; // nothing to show this refresh: the next gap is not a late frame
            return held;
        }

        // ---------- drag to scroll ----------

        // The mouse drags the grid by its empty space (a drag on an icon still moves the icon); a finger drags it anywhere.
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetMessageExtraInfo();
        bool panArmed, panning, swallowClick;
        int panFrom;
        double panStart;
        readonly List<KeyValuePair<long, double>> panTrail = new List<KeyValuePair<long, double>>();

        void ArmPan(Point at, bool onTile)
        {
            panArmed = panning = swallowClick = false;
            if (!PanelClip.Contains(at) || (openFolder == null && ChipRow.Contains(at))) return;
            // A press that catches a fast coast only stops it.
            if ((scrollMode == Scrolls.Fling || scrollMode == Scrolls.Glide) && Math.Abs(scroll.Velocity) > 250)
            {
                swallowClick = true; dragTile = null;
                scroll.Velocity = 0; Glide(ClampScroll(scroll.Value), 16);
            }
            bool finger = (GetMessageExtraInfo().ToInt64() & 0xFFFFFF80L) == 0xFF515780L;
            if (onTile && !finger && !swallowClick) return;
            if (finger) dragTile = null;
            panArmed = true; panFrom = at.Y;
        }

        bool MovePan(Point at)
        {
            if (!panArmed) return false;
            if (!panning)
            {
                if (Math.Abs(at.Y - panFrom) <= 6) return false;
                panning = true; dragTile = null; panFrom = at.Y;
                panStart = Unstretch(scroll.Value); panTrail.Clear();
                hover = -1; hoverAction = false; edgeSpent = 0;
            }
            double shown = Stretch(panStart - (at.Y - panFrom));
            scrollMode = Scrolls.Drag;
            scroll.Snap(shown); scrollGoal = goalSet = shown;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            panTrail.Add(new KeyValuePair<long, double>(now, at.Y));
            while (panTrail.Count > 2 && now - panTrail[0].Key > System.Diagnostics.Stopwatch.Frequency / 10) panTrail.RemoveAt(0);
            dirty = true; Kick();
            return true;
        }

        // True when the release ended a drag (or caught a coast) and must not count as a click.
        bool EndPan()
        {
            bool dragged = panning, caught = swallowClick;
            panArmed = panning = swallowClick = false;
            if (!dragged) return caught;
            double speed = 0;
            long now = System.Diagnostics.Stopwatch.GetTimestamp(), f = System.Diagnostics.Stopwatch.Frequency;
            if (panTrail.Count > 1 && now - panTrail[panTrail.Count - 1].Key < f / 12) // a pause before lifting means no fling
            {
                var a = panTrail[0]; var b = panTrail[panTrail.Count - 1];
                double secs = (b.Key - a.Key) / (double)f;
                if (secs > 0.008) speed = Math.Max(-6000, Math.Min(6000, -(b.Value - a.Value) / secs));
            }
            if (scroll.Value != ClampScroll(scroll.Value)) { scroll.Velocity = 0; Glide(ClampScroll(scroll.Value), 14); }
            else if (Math.Abs(speed) > 80) { scrollMode = Scrolls.Fling; scroll.Velocity = speed; }
            else Glide(scroll.Value, 16);
            Kick();
            return true;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Wheel(e.Delta, false, e.Location);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x020E) // WM_MOUSEHWHEEL
            {
                long l = m.LParam.ToInt64();
                Wheel((short)((m.WParam.ToInt64() >> 16) & 0xFFFF), true, PointToClient(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF))));
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        // ---------- frame log ----------

        // One log line per scroll: frames shown, how many came late (over 1.5 refreshes), the worst gap and draw time.
        long statLast; int statFrames, statLate; double statWorst, statDraw, statSum;

        void ScrollStats(bool scrolling, long began)
        {
            double f = System.Diagnostics.Stopwatch.Frequency / 1000.0;
            if (!scrolling)
            {
                if (statFrames > 5) Program.Log("Launchpad scroll: " + statFrames + " frames, " + statLate + " late, worst gap " + statWorst.ToString("0.0") + " ms, average draw " + (statSum / statFrames).ToString("0.0") + " ms, slowest draw "+ statDraw.ToString("0.0") + " ms (grid copy " + (pBlit / f / statFrames).ToString("0.0") + ", rim " + (pMask / f / statFrames).ToString("0.0") + ", present " + (pPresent / f / statFrames).ToString("0.0") + "), refresh " + (vsync.Dt * 1000).ToString("0.0") + " ms");
                statFrames = statLate = 0; statWorst = statDraw = statSum = 0; statLast = 0; pBg = pBlit = pPresent = pMask = pTiles = pFoot = 0;
                return;
            }
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            if (statLast != 0)
            {
                double gap = (now - statLast) / f;
                statWorst = Math.Max(statWorst, gap);
                if (gap > vsync.Dt * 1500) statLate++;
            }
            statLast = now; statFrames++;
            statDraw = Math.Max(statDraw, (now - began) / f); statSum += (now - began) / f;
        }

        // ---------- the chip row ----------

        Bitmap chipPatch; // the panel under the chips, so hovering or scrolling them repaints only this row
        long chipDrawn;

        long ChipState { get { return chipHover * 1000000L + chipScroll; } }

        void SaveChipPatch()
        {
            if (chipPatch != null) { chipPatch.Dispose(); chipPatch = null; }
            Rectangle row = Rectangle.Intersect(ChipRow, new Rectangle(0, 0, surface.Width, surface.Height));
            if (row.Width > 0 && row.Height > 0) chipPatch = surface.Bitmap.Clone(row, PixelFormat.Format32bppPArgb);
        }

        void RepaintChips()
        {
            if (chipPatch == null) return;
            Rectangle row = ChipRow;
            using (Graphics g = surface.BeginRegion(row))
            {
                g.SetClip(row);
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.DrawImageUnscaled(chipPatch, row.Location);
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Typography.Prepare(g);
                DrawChips(g);
            }
            PresentFrame(row);
        }

        void DrawChips(Graphics g)
        {
            chipDrawn = ChipState;
            var st = g.Save();
            g.SetClip(ChipRow);
            using (var sf = Typography.Format(StringAlignment.Center))
            for (int i = 0; i < chipRects.Count; i++)
            {
                Rectangle r = ChipScreen(i);
                bool on = Categories[i] == category;
                using (var cp = Layered.RoundedRect(r, panelStyle ? Px(9) : 17))
                using (var fill = new SolidBrush(on ? Color.FromArgb(235, 255, 255, 255) : Color.FromArgb(i == chipHover ? 58 : 34, 255, 255, 255)))
                using (var rim = new Pen(Color.FromArgb(on ? 0 : 40, 255, 255, 255)))
                using (var text = new SolidBrush(on ? Color.FromArgb(255, 20, 22, 30) : Color.FromArgb(235, 255, 255, 255)))
                {
                    g.FillPath(fill, cp);
                    if (!on && !GlassRim.Around(g, r, panelStyle ? Px(9) : 17)) g.DrawPath(rim, cp);
                    g.DrawStringAA(Categories[i], ChipFont, text, r, sf);
                }
            }
            g.Restore(st);
        }
    }
}
