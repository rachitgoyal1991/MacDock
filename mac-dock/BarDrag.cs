// Drag the right-hand menu bar items to reorder them, like macOS: press, move a few pixels, the item lifts and the others
// slide aside; release to save (@bar-order), or release below the bar to remove it (@bar-hidden). A plain click still opens.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class TopBar
    {
        // Per item, from the last paint: where its block starts (right edge), how wide it is, and its visible area relative to that edge.
        readonly Dictionary<string, float> slotEdge = new Dictionary<string, float>();
        readonly Dictionary<string, float> slotWidth = new Dictionary<string, float>();
        readonly Dictionary<string, PointF> slotSpan = new Dictionary<string, PointF>();
        readonly Dictionary<string, float> slide = new Dictionary<string, float>(); // drawn offset from the slot, easing to 0
        readonly Stopwatch dragWatch = new Stopwatch();
        VsyncDriver dragVsync;
        string pressId, dragId, liftId; // liftId stays set while a dropped item lands
        Point pressAt;
        List<string> dragOrder;
        float grabDx, floatEdge, lift;
        bool dragOff, reorderMoving, swallowUp;

        void DrawOrdered(Graphics g, Dictionary<string, Action> blocks, Func<float> edge, Action<float> setEdge, int gap)
        {
            Action floating = null;
            foreach (string each in dragOrder ?? BarLayout.Order())
            {
                string id = each;
                Action blk;
                if (!blocks.TryGetValue(id, out blk)) continue;
                if (id == dragId && dragOff) continue; // pulled off the bar: the others close the gap
                float before = edge(), off = 0, last;
                bool lifted = id == liftId;
                if (reorderMoving)
                {
                    slide.TryGetValue(id, out off);
                    if (id != dragId && slotEdge.TryGetValue(id, out last)) slide[id] = off += last - before;
                }
                int first = hits.Count;
                GraphicsState s = g.Save();
                if (lifted) g.SetClip(RectangleF.Empty); // keep the slot; drawn on top afterwards
                else if (off != 0) g.TranslateTransform(off, 0);
                DrawBlock(g, id, blk, edge, setEdge, gap); // extra space only after items that were drawn
                g.Restore(s);
                slotEdge[id] = before;
                slotWidth[id] = before - edge();
                if (hits.Count > first)
                {
                    float l = float.MaxValue, r = float.MinValue;
                    for (int i = first; i < hits.Count; i++) { l = Math.Min(l, hits[i].Rect.Left); r = Math.Max(r, hits[i].Rect.Right); }
                    slotSpan[id] = new PointF(l - before, r - before);
                }
                if (lifted) floating = () => DrawLifted(g, id, blk, before, edge, setEdge, gap);
            }
            if (floating != null) floating();
        }

        void DrawLifted(Graphics g, string id, Action blk, float slot, Func<float> edge, Action<float> setEdge, int gap)
        {
            float after = edge(), off;
            slide.TryGetValue(id, out off);
            float at = id == dragId ? floatEdge : slot + off;
            PointF span;
            if (!slotSpan.TryGetValue(id, out span)) return;
            float cx = at + (span.X + span.Y) / 2, cy = BaseHeight / 2f, scale = 1 + 0.12f * lift;
            int first = hits.Count;
            GraphicsState s = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            g.TranslateTransform(-cx, -cy);
            using (GraphicsPath pill = Layered.RoundedRect(new RectangleF(at + span.X, 3 - PadY, span.Y - span.X, DesignH - 7), 6))
            using (var fill = new SolidBrush(Color.FromArgb((int)(72 * lift), 255, 255, 255)))
                g.FillPath(fill, pill);
            g.TranslateTransform(at - slot, 0);
            setEdge(slot);
            DrawBlock(g, id, blk, edge, setEdge, gap);
            g.Restore(s);
            hits.RemoveRange(first, hits.Count - first);
            setEdge(after);
        }

        void PressItem(MouseEventArgs e)
        {
            swallowUp = false;
            if (dragId != null) { EndDrag(false); swallowUp = true; return; } // a second button cancels
            pressId = null;
            if (e.Button != MouseButtons.Left || itemsMoving || BarLayout.Locked) return;
            Hit h = hits.FirstOrDefault(x => x.Block != null && x.Rect.Contains(e.X, e.Y));
            if (h == null) return;
            pressId = h.Block;
            pressAt = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            e = D(e);
            if (e.Button != MouseButtons.Left) { if (dragId == null) pressId = null; return; }
            if (dragId != null || pressId == null) return; // while dragging, the frame step follows the pointer
            if (Math.Abs(e.X - pressAt.X) < 5 && e.Y - pressAt.Y < 9) return;
            float w, at, off;
            if (!slotWidth.TryGetValue(pressId, out w) || w <= 0 || !slotEdge.TryGetValue(pressId, out at)) return;
            CloseMenu();
            ClosePanel();
            slide.TryGetValue(pressId, out off);
            dragId = liftId = pressId;
            dragOrder = BarLayout.Order();
            grabDx = at + off - pressAt.X;
            floatEdge = at + off;
            dragOff = false;
            lift = 0;
            reorderMoving = swallowUp = true;
            DragTo(e.Location);
            dragWatch.Restart();
            if (dragVsync == null) dragVsync = new VsyncDriver(this, DragStep);
            dragVsync.Wake();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (dragId != null && !Capture && (Control.MouseButtons & MouseButtons.Left) != 0) EndDrag(false);
        }

        // True when this button release ended (or followed) a drag, so it must not also click.
        bool ReleaseItem()
        {
            pressId = null;
            if (!swallowUp) return false;
            swallowUp = false;
            if (dragId != null) { DragTo(D(PointToClient(Cursor.Position))); EndDrag(true); }
            return true;
        }

        void DragTo(Point p)
        {
            float w = slotWidth[dragId], minEdge = titleRects[titleRects.Length - 1].Right + 8 + w;
            floatEdge = Math.Max(minEdge, Math.Min(DesignW - 10 - PadX, p.X + grabDx));
            dragOff = p.Y > DesignH + 18;
            if (dragOff) return;
            // The slot follows the dragged item's middle, measured against the other items as if it were not there.
            Func<string, bool> visible = id => id != dragId && slotWidth.ContainsKey(id) && slotWidth[id] > 0;
            List<string> others = dragOrder.Where(visible).ToList();
            float centre = floatEdge - w / 2, right = DesignW - 14 - PadX;
            int index = 0;
            foreach (string o in others)
            {
                if (right - slotWidth[o] / 2 - w / 2 <= centre) break;
                index++;
                right -= slotWidth[o];
            }
            if (others.Count == 0 || index == dragOrder.TakeWhile(id => id != dragId).Count(visible)) return;
            dragOrder.Remove(dragId);
            dragOrder.Insert(index < others.Count ? dragOrder.IndexOf(others[index]) : dragOrder.IndexOf(others[others.Count - 1]) + 1, dragId);
        }

        void EndDrag(bool commit)
        {
            string id = dragId;
            if (id == null) return;
            slide[id] = floatEdge - slotEdge[id];
            if (commit && dragOff)
            {
                BarLayout.SetHidden(id, true);
                itemShown[id] = 0; // already off the bar: no second slide-out
                slide[id] = 0;
                liftId = null;
            }
            else if (commit) SetCfg.Set("bar-order", string.Join(",", dragOrder.ToArray()), false);
            dragId = pressId = null;
            dragOrder = null;
            dragOff = false;
            Cursor.Current = Cursors.Default;
            lastKey = null;
            Redraw();
        }

        // One step per display refresh while an item is held or anything is still sliding.
        void DragStep()
        {
            float ms = (float)Math.Min(50, dragWatch.Elapsed.TotalMilliseconds);
            dragWatch.Restart();
            if (dragId != null)
            {
                if (!Visible) EndDrag(false);
                else
                {
                    DragTo(D(PointToClient(Cursor.Position)));
                    if ((Control.MouseButtons & MouseButtons.Left) == 0 && !Capture) EndDrag(true); // the release went elsewhere
                    else Cursor.Current = dragOff ? Cursors.No : Cursors.Default;
                }
            }
            lift = dragId != null ? Math.Min(1, lift + ms / 120) : Math.Max(0, lift - ms / 160);
            float keep = (float)Math.Exp(-ms / 55);
            bool sliding = false;
            foreach (string id in slide.Keys.ToList())
            {
                float v = slide[id] * keep;
                if (Math.Abs(v) < 0.4f) v = 0; else sliding = true;
                slide[id] = v;
            }
            if (dragId == null && lift <= 0 && !sliding)
            {
                reorderMoving = false;
                liftId = null;
                slide.Clear();
                dragVsync.Sleep();
            }
            Redraw();
        }
    }
}
