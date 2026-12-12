// Test hook ("cards" in scratch\island.trigger): draws every stack card on a roomy transparent canvas, without opening the
// island, and logs any whose content reaches past the tile's safe inset. Saves a sheet of the cards with their tiles.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace MacDock
{
    sealed partial class IslandForm
    {
        const int CheckInset = 3, CheckMargin = 24;     // design units

        void CheckCards(float ds, string file)
        {
            float keep = IslandCfg.MonitorDpi;
            int nHits = hits.Count;
            Rectangle thumb = thumbRect, scrub = scrubRect;
            RectangleF rings = ringsBand, shots = shotsBand; bool loop = loopDrawn;
            try
            {
                IslandCfg.MonitorDpi = ds;
                float us = IslandCfg.Scale;
                List<IIslandCard> l = IslandStack.Available();
                float tileW = 420 - 2 * IslandTheme.CardInset, tileH = (int)(IslandCfg.CardHeight * Ds);
                float w = tileW + 2 * CheckMargin, h = tileH + 2 * CheckMargin;
                int cols = 3, rows = (l.Count + cols - 1) / cols, flagged = 0;
                using (var sheet = new Bitmap((int)(cols * w * us), (int)(Math.Max(1, rows) * h * us)))
                using (Graphics sg = Graphics.FromImage(sheet))
                {
                    sg.Clear(Color.FromArgb(70, 20, 20));
                    for (int i = 0; i < l.Count; i++)
                        using (var content = new Bitmap((int)Math.Ceiling(w * us), (int)Math.Ceiling(h * us), PixelFormat.Format32bppPArgb))
                        {
                            var tile = new RectangleF(CheckMargin, CheckMargin, tileW, tileH);
                            using (Graphics g = Graphics.FromImage(IslandCfg.TextDpi(content)))
                            {
                                g.ScaleTransform(us, us);
                                g.SmoothingMode = SmoothingMode.AntiAlias; Typography.Prepare(g);
                                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                                int own = l[i].Height(Ds);
                                var r = new RectangleF(tile.Left - 4, tile.Top + Math.Max(0, ((int)tileH - own) / 2), tile.Width + 8, own);
                                using (var white = new SolidBrush(IslandTheme.Ink))
                                using (var gray = new SolidBrush(IslandTheme.TextSecondary))
                                {
                                    var c = new IslandCardContext { G = g, Scale = Ds, Alpha = 255, White = white, Gray = gray, Cursor = new Point(-1000, -1000), AddHit = (rc, click) => { } };
                                    inTile = true;
                                    try { l[i].Draw(c, r); }
                                    catch (Exception ex) { Program.Log("Island card check " + l[i].Id + ": " + ex.Message); }
                                    finally { inTile = false; }
                                }
                            }
                            // how far ink reaches past the safe inset, per side (device pixels)
                            var safe = Rectangle.Round(new RectangleF((tile.Left + CheckInset) * us, (tile.Top + CheckInset) * us, (tile.Width - 2 * CheckInset) * us, (tile.Height - 2 * CheckInset) * us));
                            int left = 0, top = 0, right = 0, bottom = 0;
                            for (int y = 0; y < content.Height; y++)
                                for (int x = 0; x < content.Width; x++)
                                {
                                    if (safe.Contains(x, y) || content.GetPixel(x, y).A < 40) continue;
                                    left = Math.Max(left, safe.Left - x); right = Math.Max(right, x - safe.Right + 1);
                                    top = Math.Max(top, safe.Top - y); bottom = Math.Max(bottom, y - safe.Bottom + 1);
                                }
                            bool bad = left > 0 || top > 0 || right > 0 || bottom > 0;
                            if (bad) { flagged++; Program.Log("Island card check " + ds + "x " + l[i].Id + ": outside by left " + left + " top " + top + " right " + right + " bottom " + bottom + " px"); }
                            var at = new PointF((i % cols) * w * us, (i / cols) * h * us);
                            var box = new RectangleF(at.X + tile.Left * us, at.Y + tile.Top * us, tile.Width * us, tile.Height * us);
                            using (GraphicsPath p = Continuous(box, IslandTheme.CardRadius * us))
                            using (var fill = new SolidBrush(Color.FromArgb(31, 31, 31)))
                            using (var edge = new Pen(bad ? Color.Yellow : Color.FromArgb(60, 60, 60))) { sg.FillPath(fill, p); sg.DrawPath(edge, p); }
                            sg.DrawImageUnscaled(content, (int)at.X, (int)at.Y);
                        }
                    sheet.Save(file, ImageFormat.Png);
                }
                Program.Log("Island card check " + ds + "x: " + l.Count + " cards, " + flagged + " outside the safe inset");
            }
            catch (Exception ex) { Program.Log("Island card check: " + ex.Message); }
            finally
            {
                IslandCfg.MonitorDpi = keep;
                if (hits.Count > nHits) hits.RemoveRange(nHits, hits.Count - nHits);
                thumbRect = thumb; scrubRect = scrub; ringsBand = rings; shotsBand = shots; loopDrawn = loop;
            }
        }
    }
}
