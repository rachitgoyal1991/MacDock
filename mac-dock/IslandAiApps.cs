// Smart Stack "AI Apps" card and its expanded view with the ask box. Setting (dock.txt): island-aiapps, on by default.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        void RegisterAiCard()
        {
            IslandSheet.Register("ai-apps", () => new AiSheetView());
            More("ai-apps", 65, () => SetCfg.GetBool("island-aiapps", true) && AiApps.List().Count > 0, DrawAiCard);
        }

        void DrawAiCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            CardHeader(c, r, "sparkles", "AI Apps", SysIndigo);
            CardText(c, "Tap to ask", nameFont, Secondary, r.Right - 18 - 120 * s, r.Top + 6 * s, 120 * s, 18 * s, StringAlignment.Far);
            List<AiEntry> l = AiApps.List();
            int n = Math.Min(6, l.Count);
            float slot = (r.Width - 20) / 6f, d = Math.Min(40 * s, slot - 6 * s), first = r.Left + r.Width / 2f - n * slot / 2f, top = r.Top + 29 * s;
            for (int i = 0; i < n; i++)
            {
                AiEntry e = l[i];
                var t = new RectangleF(first + i * slot + (slot - d) / 2f, top, d, d);
                var hit = Rectangle.Round(new RectangleF(first + i * slot, top - 3 * s, slot, d + 27 * s));
                if (!PressFx.On && hit.Contains(c.Cursor))
                    using (var p = Layered.RoundedRect(hit, (int)(10 * s)))
                    using (var b = new SolidBrush(c.Fade(IslandTheme.InkA(30)))) c.G.FillPath(b, p);
                AiApps.Tile(c.G, e, t, c.Alpha);
                string name = Typography.Safe(e.Name);
                CardText(c, name, Typography.FontFor(tinyFont, name), IslandTheme.Ink, first + i * slot - 3, top + d + 7 * s, slot + 6, 16 * s, StringAlignment.Center);
                c.AddHit(hit, () => { AiApps.Open(e); ClosePanel(); });
            }
        }
    }

    // The expanded card: type a prompt, press Enter or tap an assistant. A tap with an empty box just opens it.
    sealed class AiSheetView : SheetView
    {
        const int Limit = 2000;
        static readonly LineInput input = new LineInput(Limit); // kept while MacDock runs, so closing the card keeps what was typed
        static string prompt { get { return input.Text; } }
        string chosen;

        public override string Title { get { return "AI Apps"; } }
        public override string Symbol { get { return "sparkles"; } }
        public override Color Tint { get { return Color.FromArgb(125, 122, 255); } }
        public override int RefreshMs { get { return 530; } } // caret

        AiEntry Chosen { get { return (chosen != null ? AiApps.Find(chosen) : null) ?? AiApps.Default; } }

        public override void Typed(char c) { input.Type(c); S.Changed(); }
        public override bool Key(Keys key)
        {
            switch (key)
            {
                case Keys.Return: Go(Chosen); return true;
                case Keys.Tab:
                    {
                        List<AiEntry> l = AiApps.List();
                        AiEntry now = Chosen;
                        if (l.Count > 0) { chosen = l[(l.FindIndex(x => now != null && x.Id == now.Id) + 1) % l.Count].Id; S.Changed(); }
                        return true;
                    }
                default:
                    if (!input.Key(key)) return false;
                    S.Changed(); return true;
            }
        }

        void Go(AiEntry e)
        {
            if (e == null) return;
            string text = prompt.Trim();
            if (text.Length > 0) input.Clear();
            AiApps.Ask(e, text);
            S.Dismiss(false);
        }

        public override void Draw(Graphics g, RectangleF area, int a)
        {
            float s = S.Ds;
            AiEntry now = Chosen;
            var field = new RectangleF(area.Left + 18, area.Top + 8 * s, area.Width - 36, 64 * s);
            S.Round(g, field, 16 * s, S.Fill(a));
            var inner = new RectangleF(field.Left + 12 * s, field.Top + 6 * s, field.Width - 60 * s, field.Height - 12 * s);
            input.Draw(g, new RectangleF(inner.Left + 6 * s, inner.Top, inner.Width - 6 * s, inner.Height), S.Row, S.White(a), S.White(a), S.Gray(a), now == null ? "No assistants" : "Ask " + now.Name, true);
            S.AddHit(Rectangle.Round(inner), () => { input.Click(S.Pointer.X); S.Changed(); });
            var send = new RectangleF(field.Right - 40 * s, field.Top + field.Height / 2 - 15 * s, 30 * s, 30 * s);
            S.Dot(g, prompt.Trim().Length > 0 ? IslandSheet.A(Tint, a) : S.Fill(a), send.Left + send.Width / 2, send.Top + send.Height / 2, send.Width);
            float cx = send.Left + send.Width / 2, cy = send.Top + send.Height / 2, u = send.Width / 6;
            using (var pen = new Pen(S.White(a), 2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                g.DrawLine(pen, cx, cy + u * 1.3f, cx, cy - u * 1.3f);
                g.DrawLines(pen, new[] { new PointF(cx - u, cy - u * 0.3f), new PointF(cx, cy - u * 1.3f), new PointF(cx + u, cy - u * 0.3f) });
            }
            S.AddHit(Rectangle.Round(send), () => Go(Chosen));
            S.Say(g, AiApps.Hint(now), S.Caption, S.Gray(a), new RectangleF(area.Left + 22, field.Bottom + 4 * s, area.Width - 44, 20 * s));

            List<AiEntry> l = AiApps.List();
            int cols = l.Count > 16 ? 5 : 4, rows = Math.Max(1, (l.Count + cols - 1) / cols);
            float top = field.Bottom + 30 * s, cw = (area.Width - 28) / cols, ch = Math.Min(92 * s, (area.Bottom - top - 8 * s) / rows), d = Math.Min(48 * s, ch - 29 * s);
            for (int i = 0; i < l.Count; i++)
            {
                AiEntry e = l[i];
                var cell = new RectangleF(area.Left + 14 + (i % cols) * cw, top + (i / cols) * ch, cw, ch);
                bool on = now != null && e.Id == now.Id, over = cell.Contains(S.Pointer);
                if (on || over) S.Round(g, RectangleF.Inflate(cell, -3, -1), 14 * s, IslandSheet.A(IslandTheme.InkA(on ? 42 : 22), a));
                float pad = Math.Max(2 * s, (ch - d - 23 * s) / 2);
                AiApps.Tile(g, e, new RectangleF(cell.Left + (cw - d) / 2, cell.Top + pad, d, d), a);
                S.Say(g, e.Name, S.Caption, S.White(a), new RectangleF(cell.Left + 2, cell.Top + pad + d + 6 * s, cw - 4, 17 * s), StringAlignment.Center);
                S.AddHit(Rectangle.Round(cell), () => { chosen = e.Id; Go(e); });
            }
        }
    }
}
