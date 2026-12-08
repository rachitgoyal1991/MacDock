// Settings > Widgets > AI assistants: the Island card switch, the default assistant, and the editable list.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace MacDock
{
    // Move up, move down and remove, as three small round buttons.
    sealed class AiRowButtons : Control
    {
        public event Action<int> Pressed; // 0 up, 1 down, 2 remove
        int hover = -1;

        public AiRowButtons()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(SetUi.S(100), SetUi.S(28));
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = Math.Max(0, Math.Min(2, e.X * 3 / Math.Max(1, Width))); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location) && Pressed != null) Pressed(Math.Max(0, Math.Min(2, e.X * 3 / Math.Max(1, Width))));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = Width / 3f;
            for (int i = 0; i < 3; i++)
            {
                float cx = i * w + w / 2, cy = Height / 2f;
                using (var b = new SolidBrush(Color.FromArgb(hover == i ? 70 : 34, 128, 128, 128))) g.FillEllipse(b, cx - 13, cy - 13, 26, 26);
                using (var pen = new Pen(i == 2 ? Color.FromArgb(255, 69, 58) : SetUi.Text, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    if (i == 2) g.DrawLine(pen, cx - 5, cy, cx + 5, cy);
                    else
                    {
                        float d = i == 0 ? -1 : 1;
                        g.DrawLines(pen, new[] { new PointF(cx - 5, cy - 2.5f * d), new PointF(cx, cy + 2.5f * d), new PointF(cx + 5, cy - 2.5f * d) });
                    }
                }
            }
        }
    }

    sealed partial class SettingsForm
    {
        void AiAppsSettings()
        {
            List<AiEntry> list = AiApps.List().ToList();
            // rebuilt after the click has been handled, since the clicked control goes away
            Action<List<AiEntry>> apply = l =>
            {
                AiApps.Save(l);
                try { if (DockForm.Instance != null) DockForm.Instance.RefreshWidgets(); } catch (Exception ex) { Program.Log(ex); }
                BeginInvoke((Action)(() => BuildPage(current)));
            };

            Head("AI assistants");
            SetCard c = NewCard();
            HubToggle(c, "AI Apps card in the Dynamic Island", "island-aiapps", true);
            if (list.Count > 0)
            {
                var row = new SetRow("Default assistant");
                var pick = new SetPicker { Options = list.Select(e => Typography.Safe(e.Name)).ToArray() };
                AiEntry def = AiApps.Default;
                pick.Index = list.FindIndex(e => def != null && e.Id == def.Id);
                pick.Changed += n => { if (n >= 0 && n < list.Count) { SetCfg.Set("ai-default", list[n].Id, false); pick.Index = n; } };
                row.SetWidget(pick);
                c.Add(row);
            }
            for (int i = 0; i < list.Count; i++)
            {
                int at = i;
                var row = new SetRow(Typography.Safe(list[i].Name));
                var buttons = new AiRowButtons();
                buttons.Pressed += what =>
                {
                    var l = list.ToList();
                    if (what == 2) l.RemoveAt(at);
                    else
                    {
                        int to = at + (what == 0 ? -1 : 1);
                        if (to < 0 || to >= l.Count) return;
                        AiEntry e = l[at]; l[at] = l[to]; l[to] = e;
                    }
                    apply(l);
                };
                row.SetWidget(buttons);
                c.Add(row);
            }
            if (list.Count < AiApps.Max)
            {
                List<AiEntry> missing = AiApps.BuiltIn.Where(b => !list.Any(e => e.Id == b.Id)).ToList();
                var row = new SetRow("Add");
                var pick = new SetPicker { Options = new[] { "Choose…" }.Concat(missing.Select(e => e.Name)).Concat(new[] { "Custom address…" }).ToArray() };
                pick.Changed += n =>
                {
                    if (n <= 0) return;
                    AiEntry add;
                    if (n <= missing.Count) add = missing[n - 1];
                    else
                    {
                        string name = RenameBox.Show("", "Assistant name");
                        if (string.IsNullOrWhiteSpace(name)) return;
                        string url = RenameBox.Show("https://", "Web address (put {q} where the question goes)");
                        if (url == null) return;
                        add = AiApps.CustomEntry("custom-" + DateTime.UtcNow.Ticks.ToString("x"), name, url);
                        if (add == null) { MacBox.Show(this, "Use an address that starts with https:// or http://.", "MacDock"); return; }
                    }
                    var l = list.ToList(); l.Add(add); apply(l);
                };
                row.SetWidget(pick);
                c.Add(row);
            }
            Note("Opens the desktop app if installed, otherwise your browser.");
        }
    }
}
