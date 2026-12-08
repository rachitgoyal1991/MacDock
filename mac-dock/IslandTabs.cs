// The panel's tabs: a compact iOS-style pill (an icon per tab, the label only on the current one, a glass highlight that
// glides and stretches between them) and paging between tab bodies on the same engine as the card stack: bodies drawn
// ahead into cached layers, the finger moves them 1:1, release momentum picks the tab, a critically damped spring settles.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        const double TabOmega = 24;                    // settles in about the mockup's 0.3 s
        const float TabPage = 420;                      // travel from one tab body to the next, canvas units
        readonly Font tabFont = Typography.Text(8.4f, Weight.Semibold); // 14 canvas units
        readonly List<Rectangle> tabCells = new List<Rectangle>();
        Rectangle tabHot;
        int pillFrom = -1;                            // the tab a slide started on
        Spring tabPos = new Spring(0);                  // in tabs
        bool tabMoving, tabDragging;
        int tabKnown;
        double tabHeldH, tabPrewarmT;
        bool pageLayer;                               // drawing a page to be slid
        readonly Surface[] tabLayers = new Surface[16];
        readonly double[] tabLayerAt = new double[16];
        readonly float[] tabLayerH = new float[16];   // the panel height each tab wants
        readonly int[] tabLayerIns = new int[16];      // the stats rows above the tabs when it was drawn
        string tabSig;                                // the bar's tabs, as the cached layers know them
        float tabBottom;                              // how far down the last motion frame painted
        DateTime alertsSeen = DateTime.Now;
        object clipSeen;

        bool TabBadge(string tab)
        {
            if (tab == "alerts") return CurrentTab != tab && Feed.History.Count > 0 && Feed.History[0].Time > alertsSeen;
            return tab == "clipboard" && CurrentTab != tab && clips.Count > 0 && !ReferenceEquals(clips[0], clipSeen);
        }

        bool panelWasOpen;

        // "Open on Alerts" (on by default): a panel that is just opening starts on Alerts with the stack's first card (the
        // one Smart Rotate picked, when that is on). Chosen before anything is drawn, so no page slides on the way in. A
        // file being dragged in and a fresh screenshot's preview still open where they need to.
        void OpenOnAlerts()
        {
            bool open = mode == Mode.Panel, opening = open && !panelWasOpen;
            panelWasOpen = open;
            string first = IslandTabCfg.Default;
            if (!opening || dropOver || PreviewShown || first == null) return;
            if (!ListedTabs().Contains(first)) first = ListedTabs()[0];
            SelectKey(first);
            if (first != "alerts" || !IslandStack.On || SetCfg.GetBool("island-smart-rotate", false)) return;
            List<IIslandCard> l = IslandStack.Shown();
            if (l.Count > 0) { stackId = stackAtId = l[0].Id; stackAt = 0; stackPos.Snap(0); }
        }

        // Before the panel's target size is worked out: a changed tab starts the motion, at the current height.
        void WatchTabs()
        {
            string sig = string.Join(",", ListedTabs().ToArray());
            if (sig != tabSig)
            {
                // Tabs added, removed or reordered: nothing slides, and the cached pages belong to other tabs now.
                tabSig = sig; tabMoving = tabDragging = false; tabKnown = GestureTab(); tabPos.Snap(tabKnown);
                for (int i = 0; i < tabLayers.Length; i++) if (tabLayers[i] != null) { tabLayers[i].Dispose(); tabLayers[i] = null; }
            }
            int at = GestureTab();
            if (CurrentTab == "alerts") alertsSeen = DateTime.Now;
            if (CurrentTab == "clipboard" && clips.Count > 0) clipSeen = clips[0];
            if (mode != Mode.Panel || editing) { tabKnown = at; tabMoving = tabDragging = false; tabPos.Snap(at); return; }
            if (tabMoving || at == tabKnown) { if (!tabMoving) tabPos.Snap(at); return; }
            if (Math.Abs(springW.Value - TabPage) < 1.5 && surface != null) { tabPos.Snap(tabKnown); pillFrom = tabKnown; tabMoving = true; tabHeldH = Math.Round(springH.Value); tabBottom = 0; }
            else tabPos.Snap(at);
            tabKnown = at;
        }

        bool StepTabs(double dt)
        {
            if (!tabMoving) return false;
            if (tabDragging) return true;
            double to = GestureTab();
            double before = tabPos.Value - to;
            if (!tabPos.IsSettled(to, 0.002))
            {
                tabPos.Step(to, TabOmega, 1.0, dt);
                if (before * (tabPos.Value - to) < 0) tabPos.Snap(to); // never past the tab
                return true;
            }
            tabPos.Snap(to);
            tabMoving = false; tabKnown = (int)to;
            Wake(); // full paint at rest; the panel then takes the new tab's height
            return true;
        }

        void BeginTabDrag()
        {
            if (!tabMoving)
            {
                tabKnown = GestureTab(); tabPos.Snap(tabKnown); tabHeldH = Math.Round(springH.Value); tabBottom = 0;
                RenderTabLayer(tabKnown); // exactly what is on screen now, so the first frame doesn't change it
                tabMoving = true;
                // the pages either side too: drawing one during the drag would drop frames
                foreach (int i in new[] { tabKnown - 1, tabKnown + 1 })
                    if (i >= 0 && i < TabCount && (tabLayers[i] == null || tabLayerIns[i] != InsertHeight())) RenderTabLayer(i); // or its height is old
            }
            tabDragging = true; tabPos.Velocity = 0;
            pillFrom = -1; // under the finger the pill follows the pages
        }

        void TabTrack(double pos)
        {
            tabPos.Value = Math.Max(0, Math.Min(TabCount - 1, pos)); tabPos.Velocity = 0;
        }

        // Let go: where the momentum would carry the page decides the tab, one at most from where it was grabbed.
        void TabRelease(double from, double velocity)
        {
            tabDragging = false; pillFrom = -1;
            int start = (int)Math.Round(from);
            double pos = tabPos.Value, carried = pos + velocity * IslandTheme.Carry;
            int to = start + (carried - start > 0.3 ? 1 : carried - start < -0.3 ? -1 : 0);
            to = Math.Max(0, Math.Min(TabCount - 1, to));
            SelectTab(to); tabKnown = to;
            double most = Math.Min(8, TabOmega * Math.Abs(to - pos));
            tabPos.Velocity = velocity * (to - pos) > 0 ? Math.Sign(velocity) * Math.Min(most, Math.Abs(velocity)) : 0;
            lastHover = DateTime.Now;
            StartFrames();
        }

        // ---------- the pill ----------

        void DrawTabs(Graphics g, RectangleF pill, float y, Brush white, Brush gray, int alpha)
        {
            tabCells.Clear();
            DrawTabPill(g, pill, y, tabMoving ? tabPos.Value : GestureTab(), alpha, true);
        }

        // Mockup style 1, one canvas unit per mockup pixel: the compose button, then a glass capsule of icons where the
        // highlight slides to the chosen tab and that tab opens its label.
        const float PillH = 48, PillTab = 38, PillIcon = 43, PillGap = 2, PillPad = 5, NoteSize = 46, NoteGap = 10;

        void DrawTabPill(Graphics g, RectangleF pill, float y, double pos, int alpha, bool clickable)
        {
            if (!IslandTabCfg.BarOn) return;
            List<string> tabs = BarTabs();
            int n = tabs.Count;
            bool note = IslandNotes.On && SetCfg.GetBool("island-note-pill", true), labels = IslandTabCfg.Labels;
            var label = new float[n]; float widest = 0;
            for (int i = 0; i < n && labels; i++)
            {
                label[i] = (float)Math.Ceiling(g.MeasureString(IslandTabCfg.Name(tabs[i]), tabFont, PointF.Empty, StringFormat.GenericTypographic).Width) + 1;
                widest = Math.Max(widest, label[i]);
            }
            float noteRoom = note ? NoteSize + NoteGap : 0, edges = 2 * PillPad + (n - 1) * PillGap, open = labels ? 8 : 0;
            // Many tabs: they narrow (the same width whichever is selected, so nothing resizes on the way).
            float icon = Math.Min(PillIcon, (pill.Width - 2 * IslandTheme.CardInset - noteRoom - edges - open - widest) / n);
            float glyph = Math.Min(19f / 24f * Ds, icon / 28f * Ds), trackTop = pill.Top + y - 2, ty = trackTop + PillPad, h = PillTab;

            // A tap several tabs away slides straight there; otherwise between the neighbours around "pos".
            int a = Math.Max(0, Math.Min(n - 1, (int)Math.Floor(pos))), b = Math.Min(n - 1, a + 1), to = GestureTab();
            if (tabMoving && !tabDragging && pillFrom >= 0 && pillFrom < n && pillFrom != to && (pos - pillFrom) * (pos - to) <= 0) { a = pillFrom; b = to; }
            float f = a == b ? 0 : (float)Math.Max(0, Math.Min(1, (pos - a) / (b - a)));
            var k = new float[n];
            k[a] = 1 - f; if (b != a) k[b] = f;
            var w = new float[n]; float total = edges;
            for (int i = 0; i < n; i++) { w[i] = icon + k[i] * (open + label[i]); total += w[i]; }
            float mid = pill.Left + pill.Width / 2, track = mid - (noteRoom + total) / 2 + noteRoom;
            var left = new float[n]; float x = track + PillPad;
            for (int i = 0; i < n; i++) { left[i] = x; x += w[i] + PillGap; }

            PillGlass(g, new RectangleF(track, trackTop, total, PillH), PillH / 2f, Color.FromArgb(140, 34, 34, 42), alpha);
            if (note) DrawNotePill(g, new RectangleF(track - NoteGap - NoteSize, trackTop + 1, NoteSize, NoteSize), alpha, clickable);

            // the highlight: from where it rests on one tab to where it rests on the other
            float wa = icon + open + label[a], wb = icon + open + label[b];
            float ra = mid - (noteRoom + edges + n * icon + open + label[a]) / 2 + noteRoom + PillPad + a * (icon + PillGap);
            float rb = mid - (noteRoom + edges + n * icon + open + label[b]) / 2 + noteRoom + PillPad + b * (icon + PillGap);
            PillGlass(g, new RectangleF(ra + (rb - ra) * f, ty, wa + (wb - wa) * f, h), h / 2f, Color.FromArgb(43, 255, 255, 255), alpha);

            Point cur = clickable ? PointToClient(Cursor.Position) : new Point(-1000, -1000);
            using (var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center })
                for (int i = 0; i < n; i++)
                {
                    var cell = new RectangleF(left[i], ty, w[i], h);
                    var hit = new Rectangle((int)left[i], (int)trackTop, (int)Math.Ceiling(w[i]), (int)PillH);
                    bool hot = hit.Contains(cur) && k[i] < 0.5f;
                    if (hot)
                        using (var path = Continuous(cell, h / 2f))
                        using (var br = new SolidBrush(A(Color.FromArgb(23, 255, 255, 255), alpha))) g.FillPath(br, path);
                    Color ink = A(Color.FromArgb(hot ? 255 : 158 + (int)(97 * k[i]), 255, 255, 255), alpha);
                    float cx = left[i] + icon / 2, cy = ty + h / 2;
                    TabGlyph(g, tabs[i], cx, cy, glyph, ink);
                    if (labels && k[i] > 0.02f)
                    {
                        var state = g.Save();
                        g.SetClip(cell, CombineMode.Intersect);
                        using (var br = new SolidBrush(A(Color.FromArgb((int)(255 * Math.Min(1, k[i] * 1.2f)), 255, 255, 255), alpha)))
                            g.DrawStringAA(IslandTabCfg.Name(tabs[i]), tabFont, br, new RectangleF(cx + 9.5f + open * k[i], ty, label[i] + 8, h), sf);
                        g.Restore(state);
                    }
                    if (TabBadge(tabs[i]))
                    {
                        var dot = new RectangleF(left[i] + w[i] - 18, ty + 8, 9, 9);
                        using (var ring = new SolidBrush(A(Color.FromArgb(150, 20, 20, 26), alpha))) g.FillEllipse(ring, RectangleF.Inflate(dot, 2, 2));
                        using (var red = new SolidBrush(A(IslandTheme.Badge, alpha))) g.FillEllipse(red, dot);
                    }
                    if (!clickable) continue;
                    int ti = i;
                    tabCells.Add(hit);
                    hits.Add(new Hit { Rect = hit, Click = () => SelectTab(ti) });
                }
        }

        // A glass capsule: fill, hairline rim and a faint light along the top edge.
        void PillGlass(Graphics g, RectangleF r, float radius, Color fill, int alpha)
        {
            using (var path = Continuous(r, radius))
            {
                using (var br = new SolidBrush(A(fill, alpha))) g.FillPath(br, path);
                using (var shine = new LinearGradientBrush(RectangleF.Inflate(r, 1, 1), A(Color.FromArgb(62, 255, 255, 255), alpha), A(Color.FromArgb(26, 255, 255, 255), alpha), 90f))
                if (!GlassRim.Around(g, r, radius, alpha / 255f * GlassRim.Soft))
                    using (var rim = new Pen(shine, 1f)) g.DrawPath(rim, path);
            }
        }

        // Quick Note: the compose button left of the tabs; opens the typing box.
        void DrawNotePill(Graphics g, RectangleF r, int alpha, bool clickable)
        {
            bool hot = !PressFx.On && clickable && r.Contains(PointToClient(Cursor.Position));
            PillGlass(g, r, 16, hot ? Color.FromArgb(48, 255, 255, 255) : Color.FromArgb(140, 34, 34, 42), alpha);
            DrawToolGlyph(g, "note", r.Left + r.Width / 2, r.Top + r.Height / 2, 1.1f, A(Color.FromArgb(255, 214, 10), alpha));
            if (!clickable) return;
            tabCells.Add(Rectangle.Round(r));
            hits.Add(new Hit { Rect = Rectangle.Round(r), Click = () => OpenEntry(false) });
        }

        // Repaints when the pointer moves on or off a tab or the compose button.
        void TabHover(Point p)
        {
            Rectangle now = Rectangle.Empty;
            if (mode == Mode.Panel) foreach (Rectangle r in tabCells) if (r.Contains(p)) now = r;
            if (now == tabHot) return;
            tabHot = now; Wake();
        }

        // SF Symbols-like outlines in a 24-unit box.
        static void TabGlyph(Graphics g, string tab, float cx, float cy, float s, Color c)
        {
            IslandSharp.Run(g, cx, cy, 30 * s, c, (o, x, y, k) => TabGlyphArt(o, tab, x, y, s, k));
        }

        static void TabGlyphArt(Graphics g, string tab, float cx, float cy, float s, Color c)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(cx, cy); g.ScaleTransform(s, s);
            using (var p = new Pen(c, IslandTheme.GlyphStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (tab)
                {
                    case "alerts": // bell
                        g.DrawBezier(p, -7, 4, -4, 1, -7, -9, 0, -9);
                        g.DrawBezier(p, 0, -9, 7, -9, 4, 1, 7, 4);
                        g.DrawLine(p, -7, 4, 7, 4); g.DrawArc(p, -3, 3, 6, 6, 20, 140);
                        break;
                    case "clipboard":
                        using (var path = Layered.RoundedRect(new RectangleF(-7, -7, 14, 17), 3)) g.DrawPath(p, path);
                        using (var path = Layered.RoundedRect(new RectangleF(-3.5f, -10, 7, 5), 1.5f)) g.DrawPath(p, path);
                        g.DrawLine(p, -3, 1, 3, 1); g.DrawLine(p, -3, 5, 3, 5);
                        break;
                    case "worldclock": // clock
                        g.DrawEllipse(p, -9, -9, 18, 18); g.DrawLines(p, new[] { new PointF(0, -5), new PointF(0, 0), new PointF(4, 2.5f) });
                        break;
                    case "timer":
                        g.DrawEllipse(p, -8.5f, -7.5f, 17, 17); g.DrawLine(p, 0, 1, 0, -3.5f); g.DrawLine(p, -2.5f, -10.5f, 2.5f, -10.5f);
                        break;
                    case "files": // folder
                        g.DrawLines(p, new[] { new PointF(-9, 7), new PointF(-9, -7), new PointF(-3, -7), new PointF(-1, -4), new PointF(9, -4), new PointF(9, 7), new PointF(-9, 7) });
                        break;
                    case "nowplaying": // music note
                        g.DrawEllipse(p, -8, 3, 7, 6); g.DrawLines(p, new[] { new PointF(-1, 6), new PointF(-1, -9), new PointF(7, -7), new PointF(7, -3) });
                        break;
                    case "weather": // cloud
                        g.DrawArc(p, -10, -2, 9, 9, 90, 180); g.DrawArc(p, -6, -7, 12, 12, 190, 150); g.DrawArc(p, 1, -2, 9, 9, 270, 180); g.DrawLine(p, -5.5f, 7, 5.5f, 7);
                        break;
                    case "calendar":
                        using (var path = Layered.RoundedRect(new RectangleF(-9, -8, 18, 17), 4)) g.DrawPath(p, path);
                        g.DrawLine(p, -9, -3, 9, -3); g.DrawLine(p, -4, -10, -4, -7); g.DrawLine(p, 4, -10, 4, -7);
                        break;
                    case "stopwatch": // hourglass
                        g.DrawLine(p, -6, -9, 6, -9); g.DrawLine(p, -6, 9, 6, 9);
                        g.DrawBezier(p, -5, -9, -5, -3, 0, -2, 0, 0); g.DrawBezier(p, 0, 0, 0, 2, -5, 3, -5, 9);
                        g.DrawBezier(p, 5, -9, 5, -3, 0, -2, 0, 0); g.DrawBezier(p, 0, 0, 0, 2, 5, 3, 5, 9);
                        break;
                    case "activity": // waveform
                        g.DrawLines(p, new[] { new PointF(-10, 1), new PointF(-6, 1), new PointF(-3, -7), new PointF(2, 8), new PointF(5, 1), new PointF(10, 1) });
                        break;
                    case "battery":
                        using (var path = Layered.RoundedRect(new RectangleF(-10, -5, 17, 11), 3)) g.DrawPath(p, path);
                        g.DrawLine(p, 10, -1.5f, 10, 2.5f); g.DrawLine(p, -6, -1, -6, 2); g.DrawLine(p, -2, -1, -2, 2);
                        break;
                    case "note": // square and pencil
                        g.DrawLines(p, new[] { new PointF(0, -7), new PointF(-8, -7), new PointF(-8, 9), new PointF(8, 9), new PointF(8, 1) });
                        g.DrawLine(p, -2, 3, 8, -8);
                        break;
                    case "controls": // sliders
                        g.DrawLine(p, -9, -5, 1, -5); g.DrawEllipse(p, 1, -8, 6, 6); g.DrawLine(p, 7, -5, 9, -5);
                        g.DrawLine(p, -9, 5, -7, 5); g.DrawEllipse(p, -7, 2, 6, 6); g.DrawLine(p, -1, 5, 9, 5);
                        break;
                    default: // square grid
                        for (int i = 0; i < 4; i++)
                            using (var path = Layered.RoundedRect(new RectangleF(i % 2 == 0 ? -8.5f : 1.5f, i < 2 ? -8.5f : 1.5f, 7, 7), 2)) g.DrawPath(p, path);
                        break;
                }
            }
            g.Restore(state);
        }

        // ---------- cached tab bodies ----------

        float TabBodyTop { get { return HeaderH + InsertHeight() + ToggleH + TabH; } }
        RectangleF OpenPill { get { return new RectangleF((CanvasW - TabPage) / 2f, TopY + IdleYOff(), TabPage, (float)springH.Value); } }

        Surface RenderTabLayer(int i)
        {
            float us = IslandCfg.Scale, top = TabBodyTop;
            bool clip = clipTab, focus = focusTab, shelfT = shelfTab, apps = appsTab, moving_ = tabMoving;
            string cardT = cardTab;
            int nHits = hits.Count, nRows = rowRects.Count, nShelf = shelfRects.Count, nClip = clipRects.Count, alpha_ = stackAlpha;
            Rectangle sr = stackRect, th = thumbRect, sc = scrubRect;
            RectangleF area = stackArea, sp = stackPill, tile = cardTile, rings = ringsBand, shots = shotsBand;
            var cards = drawnCards; bool loop = loopDrawn;
            SelectTab(i); tabMoving = false; pageLayer = true;
            RectangleF pill = OpenPill; pill.Height = PanelHeight(); tabLayerH[i] = pill.Height;
            int px = (int)Math.Floor(pill.Left * us), py = (int)Math.Floor((pill.Top + top) * us);
            int w = (int)Math.Ceiling(pill.Width * us) + 2, hgt = (int)Math.Ceiling((BodyH + 24) * us);
            Surface s = tabLayers[i];
            if (s != null && (s.Width != w || s.Height != hgt)) { s.Dispose(); s = null; }
            if (s == null) s = tabLayers[i] = IslandCfg.NewSurface(w, hgt);
            try
            {
                using (Graphics g = s.Begin())
                {
                    g.TranslateTransform(-px, -py);
                    g.ScaleTransform(us, us);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Typography.Prepare(g);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    using (var white = new SolidBrush(Color.White))
                    using (var gray = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
                    using (var left = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                    using (var right = new StringFormat(left) { Alignment = StringAlignment.Far })
                        DrawTabBody(g, pill, top, white, gray, left, right, 255);
                }
            }
            catch (Exception ex) { Program.Log("Island tab layer " + i + ": " + ex.Message); }
            finally
            {
                clipTab = clip; focusTab = focus; shelfTab = shelfT; appsTab = apps; cardTab = cardT; tabMoving = moving_; inTile = false; pageLayer = false;
                if (hits.Count > nHits) hits.RemoveRange(nHits, hits.Count - nHits);
                if (rowRects.Count > nRows) rowRects.RemoveRange(nRows, rowRects.Count - nRows);
                if (shelfRects.Count > nShelf) shelfRects.RemoveRange(nShelf, shelfRects.Count - nShelf);
                if (clipRects.Count > nClip) clipRects.RemoveRange(nClip, clipRects.Count - nClip);
                stackRect = sr; thumbRect = th; scrubRect = sc; stackArea = area; stackPill = sp; cardTile = tile;
                ringsBand = rings; shotsBand = shots; drawnCards = cards; loopDrawn = loop; stackAlpha = alpha_;
            }
            tabLayerAt[i] = IslandTime.Now;
            tabLayerIns[i] = InsertHeight();
            return s;
        }

        // At rest on the open panel: keeps this tab's and its neighbours' layers fresh, one per call.
        void PrewarmTabs()
        {
            double now = IslandTime.Now;
            if (mode != Mode.Panel || !landed || editing || tabMoving || gesture != Gesture.None || stackDown || now - tabPrewarmT < 0.2) return;
            int at = GestureTab();
            foreach (int i in new[] { at + 1, at - 1, at })
            {
                if (i < 0 || i >= TabCount || (tabLayers[i] != null && now - tabLayerAt[i] < 1.5)) continue;
                tabPrewarmT = now;
                RenderTabLayer(i);
                return;
            }
            // then the ones further off, once: a tap slides through them, and drawing one there drops frames
            for (int i = 0; i < TabCount && i < tabLayers.Length; i++)
                if (tabLayers[i] == null) { tabPrewarmT = now; RenderTabLayer(i); return; }
        }

        // Blends inside "window", with the bottom corners of "shape" rounded: the curved part goes down in thin strips.
        void BlendRounded(Surface layer, Point at, Rectangle window, RectangleF shape, float radius, byte opacity = 255)
        {
            int curve = (int)Math.Floor(shape.Bottom - radius), end = (int)Math.Floor(shape.Bottom);
            var body = Rectangle.FromLTRB(window.Left, window.Top, window.Right, Math.Min(window.Bottom, curve));
            if (body.Height > 0) surface.Blend(layer, at, body, opacity);
            for (int y = Math.Max(window.Top, curve); y < Math.Min(window.Bottom, end); y++)
            {
                float dy = Math.Min(radius, y + 0.5f - curve);
                int inset = (int)Math.Ceiling(radius - Math.Sqrt(Math.Max(0, radius * radius - dy * dy)));
                var strip = Rectangle.FromLTRB(Math.Max(window.Left, (int)Math.Ceiling(shape.Left) + inset), y, Math.Min(window.Right, (int)Math.Floor(shape.Right) - inset), Math.Min(y + 1, window.Bottom));
                if (strip.Width > 0 && strip.Height > 0) surface.Blend(layer, at, strip, opacity);
            }
        }

        // One motion frame: the pill and the two bodies in view, composited. Nothing else on the panel is touched.
        void PaintTabs()
        {
            if (surface == null) return;
            double start = IslandTime.Now;
            float us = IslandCfg.Scale;
            double pos = tabPos.Value;
            int a = Math.Max(0, Math.Min(TabCount - 1, (int)Math.Floor(pos))), b = Math.Min(TabCount - 1, a + 1);
            Surface la = tabLayers[a] ?? RenderTabLayer(a), lb = b == a || pos - a < 0.001 ? null : tabLayers[b] ?? RenderTabLayer(b);
            // the panel is as tall as the two pages ask for, in proportion to how far the swipe has come
            if (lb != null) tabHeldH = Math.Round(tabLayerH[a] + (tabLayerH[b] - tabLayerH[a]) * (pos - a));
            else if (tabLayerH[a] > 0) tabHeldH = tabLayerH[a];
            springH.Snap(tabHeldH); targetH = tabHeldH;
            RectangleF pill = new RectangleF((CanvasW - (float)curW) / 2f, TopY + IdleYOff(), (float)curW, (float)curH);
            float top = TabBodyTop, barTop = pill.Top + top - TabH - 2;
            float lowest = Math.Max(pill.Bottom + 6, tabBottom);
            tabBottom = pill.Bottom + 6;
            var band = new RectangleF(pill.Left - 3, barTop, pill.Width + 6, Math.Max(0, lowest - barTop));
            hits.Clear(); rowRects.Clear(); // nothing is clickable while the pages move
            // same side inset as PanelInside: a narrower one left a notch where a sliding page met the rounded corner
            var window = Rectangle.Ceiling(new RectangleF((pill.Left + IslandTheme.CardInset) * us, (pill.Top + top) * us, (pill.Width - 2 * IslandTheme.CardInset) * us, Math.Max(0, pill.Height - top - 8) * us));
            RectangleF rounded = PanelInside(us);
            // the pages' straight-sided part: written over black in one pass below, so GDI+ leaves it alone
            var solid = Rectangle.FromLTRB(window.Left, window.Top, window.Right, Math.Min(window.Bottom, (int)Math.Floor(rounded.Bottom - IslandTheme.CardRadius * us)));
            solid.Intersect(new Rectangle(0, 0, surface.Width, surface.Height));
            if (solid.Width <= 4 || solid.Height <= 4) solid = Rectangle.Empty;
            using (Graphics g = Graphics.FromImage(surface.Bitmap))
            {
                g.ScaleTransform(us, us);
                g.SetClip(band);
                if (!solid.IsEmpty)
                    using (var hole = new Region(RectangleF.FromLTRB((solid.Left + 1) / us, (solid.Top + 1) / us, (solid.Right - 1) / us, (solid.Bottom - 1) / us))) g.ExcludeClip(hole);
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath shape = Continuous(pill, 34f))
                g.FillPath(Brushes.Black, shape);
                Typography.Prepare(g);
                DrawTabPill(g, pill, top - TabH, pos, 255, false);
            }
            float left = (CanvasW - TabPage) / 2f;
            int px = (int)Math.Floor(left * us), py = (int)Math.Floor((pill.Top + top) * us);
            int step = (int)Math.Round(TabPage * us); // one rounded page width, so both pages move by the same whole pixels
            var atA = new Point(px - (int)Math.Round((pos - a) * step), py);
            var atB = new Point(atA.X + (b - a) * step, py);
            if (!solid.IsEmpty)
            {
                int split = lb == null ? solid.Right : Math.Max(solid.Left, Math.Min(solid.Right, atB.X));
                surface.OverBlack(la, atA, Rectangle.FromLTRB(solid.Left, solid.Top, split, solid.Bottom), 255);
                surface.OverBlack(lb, atB, Rectangle.FromLTRB(split, solid.Top, solid.Right, solid.Bottom), 255);
                window = Rectangle.FromLTRB(window.Left, solid.Bottom, window.Right, window.Bottom);
            }
            BlendRounded(la, atA, window, rounded, IslandTheme.CardRadius * us);
            if (lb != null) BlendRounded(lb, atB, window, rounded, IslandTheme.CardRadius * us);
            var painted = Rectangle.Ceiling(new RectangleF(band.X * us, band.Y * us, band.Width * us, band.Height * us));
            fxPages = new RectangleF(pill.Left + IslandTheme.CardInset, pill.Top + top, pill.Width - 2 * IslandTheme.CardInset, Math.Max(0, pill.Height - top - 8));
            if (fx != null) fx.Apply(surface, us, painted);
            if (!noPresent) surface.Present(Handle, Left, Top, 255, painted);
            frameCost = IslandTime.Now - start;
        }
    }
}
