// The edit view's frames. Everything that doesn't change from frame to frame is drawn once and kept: the panel's shape
// (stretched to any height by copying its top and its bottom), the buttons, the page dots and each card's sprites. A
// frame is only copies and blends of those, with no drawing, no stretching and nothing allocated.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MacDock
{
    sealed partial class IslandForm
    {
        const float ShapeCap = 40;                      // design units kept for the rounded top and bottom
        Surface shapePlain, shapeSheet, dotsLayer;
        float shapeScale;
        string dotsKey;
        Rectangle editPresented;
        double editPresentedFade;
        readonly Dictionary<string, EditCard> spriteCards = new Dictionary<string, EditCard>();
        double spriteWarmT;

        // The kept object (and so the kept sprites) for a card, reset for a new appearance.
        EditCard CardFor(IIslandCard card, bool add, int slot)
        {
            string key = card.Id + (add ? "|add" : "");
            EditCard c;
            if (!spriteCards.TryGetValue(key, out c)) spriteCards[key] = c = new EditCard { Add = add };
            else if (c.Card != null && c.Card != card) DropSprites(c); // a stand-in and the real card draw differently
            c.Card = card; c.Slot = new Spring(slot); c.Appear = new Spring(1); c.Phase = slot * 2.4; c.FlyIn = false;
            return c;
        }

        // Edit/gallery sprites are built on demand when edit mode opens; prewarming them on hover stalled the UI thread (~595 ms).
        void PrewarmEdit() { }

        bool Warm(IIslandCard card, bool add, float us, double now)
        {
            EditCard c;
            if (spriteCards.TryGetValue(card.Id + (add ? "|add" : ""), out c) && c.Sprites[JiggleSteps] != null && now - c.Made < 20) return false;
            if (c != null) DropSprites(c);
            c = CardFor(card, add, 0);
            int one = 1;
            EditSprite(c, 0, us, ref one);
            return true;
        }

        void BuildEditLayers(float us)
        {
            if (shapePlain == null || shapeScale != us || shapePlain.Height != (int)(CanvasH * us))
            {
                if (shapePlain != null) { shapePlain.Dispose(); shapeSheet.Dispose(); DropChrome(); }
                shapeScale = us;
                int w = (int)Math.Ceiling((TabPage + 6) * us), h = (int)(CanvasH * us);
                shapePlain = IslandCfg.NewSurface(w, h); shapeSheet = IslandCfg.NewSurface(w, h);
                for (int sheet = 0; sheet < 2; sheet++)
                    using (Graphics g = (sheet == 0 ? shapePlain : shapeSheet).Begin())
                    {
                        g.ScaleTransform(us, us);
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        var pill = new RectangleF(3, 0, TabPage, h / us);
                        using (GraphicsPath p = Continuous(pill, IslandTheme.PanelRadius))
                        using (var fill = new SolidBrush(IslandGlass.ShellColor(1f)))
                        g.FillPath(fill, p);
                        if (sheet == 0) continue;
                        var inner = RectangleF.Inflate(pill, -IslandTheme.CardInset, -IslandTheme.CardInset);
                        using (GraphicsPath p = Continuous(inner, IslandTheme.SheetRadius))
                        using (var fill = new SolidBrush(IslandTheme.Sheet))
                        using (var rim = new Pen(IslandTheme.Rim, 1f)) { g.FillPath(fill, p); if (!GlassRim.Around(g, inner, IslandTheme.SheetRadius, GlassRim.Soft)) g.DrawPath(rim, p); }
                    }
            }
            bool was = gallery;
            gallery = false; BuildChrome(us);
            gallery = true; BuildChrome(us);
            gallery = was;
        }

        // The shape at any height: its top as drawn, then its bottom edge moved up to where the panel ends.
        void PaintShape(Surface shape, int x, int y, int height, int cap, byte alpha)
        {
            int top = Math.Max(0, height - cap), from = y + height - shape.Height;
            var upper = new Rectangle(x, y, shape.Width, top);
            var lower = new Rectangle(x, y + top, shape.Width, height - top);
            if (alpha == 255) { surface.Copy(shape, new Point(x, y), upper); surface.Copy(shape, new Point(x, from), lower); }
            else { surface.Blend(shape, new Point(x, y), upper, alpha); surface.Blend(shape, new Point(x, from), lower, alpha); }
        }

        void BlendAt(Surface s, float x, float y, Rectangle clip, byte alpha, float us)
        {
            surface.Blend(s, new Point((int)Math.Round(x * us), (int)Math.Round(y * us)), clip, alpha);
        }

        Surface editTopShown;                   // the header picture last sent to the screen

        // One frame of the edit view.
        void PaintEdit()
        {
            if (!editing || surface == null) return;
            double start = IslandTime.Now;
            float us = IslandCfg.Scale;
            BuildEditLayers(us);
            RectangleF pill = EditPill;
            float fade = (float)Math.Max(0, Math.Min(1, editFade.Value));
            int x = (int)Math.Round((pill.X - 3) * us), y = (int)Math.Round(pill.Y * us), height = (int)Math.Ceiling(pill.Height * us) + 1;
            var now = new Rectangle(x, y, shapePlain.Width, height);
            if (editPresented.IsEmpty) surface.Clear(new Rectangle(0, 0, surface.Width, surface.Height));
            else if (editPresented.Bottom > now.Bottom) surface.Clear(Rectangle.FromLTRB(now.Left, now.Bottom, now.Right, editPresented.Bottom + 8));
            var list = Rectangle.Ceiling(new RectangleF((pill.Left + 8) * us, ListTop * us, (pill.Width - 16) * us, Math.Max(0, pill.Bottom - (gallery ? GalFoot : EditFoot - 1) - ListTop) * us));
            bool resting = fade >= 0.999f && editPresentedFade >= 0.999 && now == editPresented;
            bool topSame;
            int cap = (int)Math.Ceiling(ShapeCap * us);
            // The sheet is only a shade off black: it switches part way through the fade, as blending it over the whole
            // panel cost a frame in every transition.
            PaintShape(gallery || fade < 0.4f ? shapePlain : shapeSheet, x, y, height, cap, 255);

            BuildChrome(us); // a lookup, unless something on a button changed
            float left = (CanvasW - TabPage) / 2f, bottomH = gallery ? GalFoot : EditFoot + EditFade;
            byte chrome = (byte)(255 * Math.Max(0.05f, fade));
            BlendAt(chromeTop, left, pill.Top, now, chrome, us);
            topSame = chromeTop == editTopShown; editTopShown = chromeTop; // the search text and caret are up there
            var view = new RectangleF(pill.Left + 8, ListTop, pill.Width - 16, Math.Max(0, ListH));
            if (!gallery && editCards.Count > 1) PaintDots(view, pill.Right - 15, now, chrome, us);

            double t = IslandTime.Now;
            float pad = 14 * Ds;
            int budget = 1;
            List<EditCard> cards = Listed;
            for (int i = 0; i < cards.Count; i++)
            {
                EditCard c = cards[i];
                if (c == editLifted && editLift.Value > 0.01) continue;
                RectangleF r = EditRect(c);
                if (r.Bottom + pad + (c.Add ? GalCaptionH : 0) < view.Top || r.Top - pad > view.Bottom) continue;
                float a = (float)Math.Max(0, Math.Min(1, c.Appear.Value));
                int step = Motion.Reduced || c.Add ? 0 : (int)Math.Round(Math.Sin(t * 19 + c.Phase) * JiggleSteps * fade);
                Surface sprite = EditSprite(c, step, us, ref budget);
                if (sprite == null) continue; // drawn on one of the next frames
                float opacity = (c.Add ? 1 : 0.35f + 0.65f * fade) * a;
                float drop = c.FlyIn ? -30 * Ds * (1 - a) : 18 * Ds * (1 - fade) + 14 * Ds * (1 - a); // drops in, or rises into place
                BlendAt(sprite, r.Left - pad, r.Top - pad + drop, list, (byte)(255 * opacity), us);
            }
            for (int i = 0; i < editGhosts.Count; i++) // a removed card fades where it was
            {
                EditCard c = editGhosts[i];
                Surface sprite = EditSprite(c, 0, us, ref budget);
                if (sprite != null && !gallery)
                    BlendAt(sprite, CanvasW / 2f - EditPanelW / 2f - pad, c.GoneY - pad, list, (byte)(255 * Math.Max(0, Math.Min(1, c.Appear.Value))), us);
            }
            if (!gallery && editLifted != null && editLift.Value > 0.01 && editCards.Contains(editLifted))
            {
                Surface sprite = EditSprite(editLifted, 0, us, ref budget);
                if (sprite != null)
                {
                    RectangleF r = EditRect(editLifted);
                    byte lift = (byte)(255 * Math.Max(0, Math.Min(1, editLift.Value)));
                    BlendAt(EditShadow(us), r.Left - pad, r.Top - pad + 5 * Ds, list, lift, us);
                    // the lifted card is a kept, slightly larger copy that fades in over the upright one
                    if (editLifted.Lifted == null)
                    {
                        editLifted.Lifted = IslandCfg.NewSurface((int)(sprite.Width * 1.05f), (int)(sprite.Height * 1.05f));
                        var all = new Rectangle(0, 0, editLifted.Lifted.Width, editLifted.Lifted.Height);
                        editLifted.Lifted.BlendScaled(sprite, all, all, 255);
                    }
                    if (lift < 250) BlendAt(sprite, r.Left - pad, r.Top - pad, list, 255, us);
                    Surface big = editLifted.Lifted;
                    surface.Blend(big, new Point((int)Math.Round((r.Left + r.Width / 2) * us - big.Width / 2f), (int)Math.Round((r.Top + r.Height / 2) * us - big.Height / 2f)), list, lift);
                }
            }
            BlendAt(chromeBottom, left, pill.Bottom - bottomH, now, chrome, us); // over the cards: the list fades under it
            // The same dark glass over the live blur as the open panel; the blur follows the sheet's height. Without this the
            // see-through alpha of the last panel frame stayed while the blur kept that panel's shape.
            IslandGlass.Apply(this, surface, pill, Math.Min(pill.Height / 2f, IslandTheme.PanelRadius), 1, us);
            if (!noPresent)
            {
                Rectangle dirty = editPresented.IsEmpty ? new Rectangle(0, 0, surface.Width, surface.Height) : Rectangle.Union(editPresented, now);
                if (resting && topSame) dirty = Rectangle.Union(list, new Rectangle(now.Left, (int)((pill.Bottom - bottomH) * us), now.Width, (int)Math.Ceiling(bottomH * us)));
                surface.Present(Handle, Left, Top, 255, dirty);
            }
            editPresented = now; editPresentedFade = fade;
            frameCost = IslandTime.Now - start;
        }

        void PaintDots(RectangleF view, float centreX, Rectangle clip, byte alpha, float us)
        {
            double pos = Math.Round(editScroll.Value / EditPitch * 4) / 4;
            int h = (int)Math.Ceiling(view.Height * us), w = (int)Math.Ceiling(14 * Ds * us);
            string key = editCards.Count + "|" + pos + "|" + h;
            if (key != dotsKey || dotsLayer == null)
            {
                if (dotsLayer == null || dotsLayer.Height != h || dotsLayer.Width != w) { if (dotsLayer != null) dotsLayer.Dispose(); dotsLayer = IslandCfg.NewSurface(w, h); }
                dotsKey = key;
                using (Graphics g = dotsLayer.Begin())
                {
                    g.ScaleTransform(us, us);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    DrawPageDots(g, 7 * Ds, view.Height / 2, editCards.Count, pos, 255);
                }
            }
            surface.Blend(dotsLayer, new Point((int)Math.Round(centreX * us) - w / 2, (int)Math.Round(view.Top * us)), clip, alpha);
        }
    }
}
