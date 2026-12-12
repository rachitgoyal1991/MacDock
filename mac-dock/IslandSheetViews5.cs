// Expanded views for the Controls and Timers-and-laps cards, and the in-app expand test.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        internal sealed class ControlsView : SheetView
        {
            public override string Title { get { return "Controls"; } }
            public override string Symbol { get { return "converter"; } }
            public override Color Tint { get { return SysBlue; } }
            public override int RefreshMs { get { return 700; } }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                IslandForm f = sheetOwner;
                if (f == null) return;
                f.ControlsRefresh();
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 6 * s - S.Scroll, half = (w - 10) / 2;
                var view = new RectangleF(p.Left, p.Top, p.Width, p.Height - 46 * s); // scrolls above the page buttons
                float top = y - 6 * s;
                var clip = g.Save();
                g.SetClip(view, CombineMode.Intersect);
                string[] glyph = { "wifi", "bluetooth", "warm", "hotspot" }, label = { "Wi-Fi", "Bluetooth", "Night Light", "Hotspot" };
                Color[] lit = { SysBlue, SysBlue, SysOrange, SysGreen };
                for (int i = 0; i < 4; i++)
                {
                    int n = i;
                    var r = new RectangleF(left + i % 2 * (half + 10), y + i / 2 * 80 * s, half, 72 * s);
                    S.Round(g, r, 18 * s, S.Fill(a));
                    bool? state = f.ctlState[i];
                    float cx = r.Left + 34 * s, cy = r.Top + r.Height / 2;
                    S.Dot(g, IslandSheet.A(state == true ? lit[i] : IslandTheme.InkA(46), a), cx, cy, 40 * s);
                    if (i == 3) f.DrawHotspotGlyph(g, cx, cy, 1.1f * s, S.White(a)); else IslandSharp.Cc(g, glyph[i], cx, cy, 1.1f * s, S.White(a));
                    S.Say(g, label[i], S.Row, S.White(a), new RectangleF(r.Left + 62 * s, r.Top + 14 * s, r.Width - 68 * s, 22 * s));
                    S.Say(g, state == null ? "Unavailable" : state.Value ? "On" : "Off", S.Caption, S.Gray(a), new RectangleF(r.Left + 62 * s, r.Top + 38 * s, r.Width - 68 * s, 20 * s));
                    if (state != null && r.Top + r.Height / 2 > view.Top) S.AddHit(Rectangle.Round(r), () => { f.ControlsFlip(n); S.Changed(); });
                }
                y += 172 * s;
                var screens = Displays.Shown();
                if (screens.Count > 1)
                    foreach (DisplayInfo d in screens)
                    {
                        string id = d.Id;
                        float level = d.Supported && d.Percent >= 0 ? d.Percent / 100f : -1;
                        Level(g, ref y, left, w, Typography.Safe(d.Name), "sun", level, Shown(view, y, s) ? v => Displays.Set(id, (int)Math.Round(v * 100)) : (Action<float>)null, a);
                    }
                else Level(g, ref y, left, w, "Brightness", "sun", f.ctlBright, Shown(view, y, s) ? v => { f.ctlBright = v; f.ctlHold = DateTime.Now.AddSeconds(2); Brightness.SetLatest((int)Math.Round(v * 100)); } : (Action<float>)null, a);
                Level(g, ref y, left, w, "Volume", "speakerwave", f.ctlVolume, Shown(view, y, s) ? v => { f.ctlVolume = v; f.ctlHold = DateTime.Now.AddSeconds(2); Audio.SetLatest(v); } : (Action<float>)null, a);
                g.Restore(clip);
                S.ScrollLimit(y - top - view.Height);
                float third = (w - 16) / 3;
                string[] pages = { "Display", "Sound", "Network" }, uri = { "ms-settings:display", "ms-settings:sound", "ms-settings:network" };
                for (int i = 0; i < 3; i++)
                {
                    string target = uri[i];
                    S.Button(g, new RectangleF(left + i * (third + 8), p.Bottom - 40 * s, third, 30 * s), pages[i], SysBlue, a, () => SheetOpen(S, target));
                }
            }

            // A slider takes clicks only while its track is inside the scrolling area.
            static bool Shown(RectangleF view, float y, float s) { float track = y + 48 * s; return track > view.Top && track < view.Bottom; }

            void Level(Graphics g, ref float y, float left, float w, string name, string glyph, float value, Action<float> set, int a)
            {
                float s = S.Ds;
                var r = new RectangleF(left, y, w, 66 * s);
                S.Round(g, r, 18 * s, S.Fill(a));
                IslandSharp.Cc(g, glyph, left + 22 * s, y + 18 * s, 0.75f * s, S.White(a));
                S.Say(g, name, S.Row, S.White(a), new RectangleF(left + 40 * s, y + 7 * s, w / 2, 22 * s));
                S.Say(g, value < 0 ? "Unavailable" : (int)Math.Round(value * 100) + "%", S.Caption, S.Gray(a), new RectangleF(left, y + 7 * s, w - 14, 22 * s), StringAlignment.Far);
                S.Slider(g, new RectangleF(left + 16, y + 44 * s, w - 32, 8 * s), Math.Max(0, value), S.White(a), a, value < 0 ? null : set);
                if (value >= 0 && set != null) S.AddWheel(Rectangle.Round(r), name, value, set);
                y += 74 * s;
            }
        }

        internal sealed class LapsView : SheetView
        {
            public override string Title { get { return "Timers and laps"; } }
            public override string Symbol { get { return "hourglass"; } }
            public override Color Tint { get { return SysOrange; } }
            public override int RefreshMs { get { return 200; } }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                IslandForm f = sheetOwner;
                if (f == null) return;
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top, half = (w - 10) / 2;
                TimeSpan t = TimeSpan.FromSeconds(f.SwElapsed);
                S.Say(g, (int)t.TotalMinutes + ":" + t.Seconds.ToString("00") + "." + t.Milliseconds / 100, S.Huge, f.swOn ? S.White(a) : S.Faint(a), new RectangleF(left, y, w, 58 * s), StringAlignment.Center);
                y += 62 * s;
                S.Button(g, new RectangleF(left, y, half, 30 * s), f.swRunning ? "Stop" : "Start", SysGreen, a, () => { if (!f.swOn) laps.Clear(); f.SwToggle(); S.Changed(); });
                S.Button(g, new RectangleF(left + half + 10, y, half, 30 * s), f.swRunning ? "Lap" : "Reset", SysOrange, a, () =>
                {
                    if (f.swRunning) { laps.Add(f.SwElapsed); if (laps.Count > 99) laps.RemoveAt(0); }
                    else f.SwReset();
                    S.Changed();
                });
                y += 42 * s;
                S.Say(g, "TIMERS  (up to 3, tap one to cancel)", S.Small, S.Gray(a), new RectangleF(left + 4, y, w, 18 * s)); y += 20 * s;
                int[] mins = { 1, 3, 5, 10, 15, 30 };
                float cw = (w - 40) / 6;
                for (int i = 0; i < mins.Length; i++)
                {
                    int m = mins[i];
                    S.Button(g, new RectangleF(left + i * (cw + 8), y, cw, 28 * s), "+" + m, SysOrange, a, () => { if (extraTimers.Count < 3) extraTimers.Add(new ExtraTimer { Minutes = m, End = DateTime.Now.AddMinutes(m) }); S.Changed(); });
                }
                y += 36 * s;
                foreach (ExtraTimer each in extraTimers.ToArray())
                {
                    ExtraTimer timer_ = each;
                    SheetRow(S, g, new RectangleF(left, y, w, 30 * s), each.Minutes + " min timer", Clock(Math.Max(0, (each.End - DateTime.Now).TotalSeconds)) + "  ×", a, () => { extraTimers.Remove(timer_); S.Changed(); });
                    y += 33 * s;
                }
                y += 6 * s;
                S.Say(g, "LAPS", S.Small, S.Gray(a), new RectangleF(left + 4, y, w, 18 * s)); y += 20 * s;
                var area = new RectangleF(left, y, w, Math.Max(0, p.Bottom - 8 * s - y));
                var state = g.Save();
                g.SetClip(area, CombineMode.Intersect);
                float at = y - S.Scroll;
                for (int i = laps.Count - 1; i >= 0; i--, at += 29 * s)
                {
                    if (at + 26 * s < area.Top || at > area.Bottom) continue;
                    SheetRow(S, g, new RectangleF(left, at, w, 26 * s), "Lap " + (i + 1), (laps[i] - (i > 0 ? laps[i - 1] : 0)).ToString("0.0") + " s", a, null);
                }
                if (laps.Count == 0) S.Say(g, "No laps yet", S.Caption, S.Faint(a), new RectangleF(left + 4, y, w, 22 * s));
                S.ScrollLimit(laps.Count * 29 * s - area.Height);
                g.Restore(state);
            }
        }

        // ---------- test: "expand" in scratch\island.trigger ----------
        // For every card: a press and release on its free area (through the island's own mouse handlers) must open its
        // expanded view; the Back pill and then Esc must return to the stack on that card; a vertical drag must move on.
        // No input is sent to Windows, no card button is pressed, and the test views never take the keyboard.

        Hit expandHit;
        System.Windows.Forms.Timer expandTimer;
        int expandCard, expandStep, expandWaits;
        string expandReport, expandId;
        Point expandPoint;
        readonly List<string> expandIds = new List<string>();

        void StartExpandTest()
        {
            expandIds.Clear();
            foreach (IIslandCard c in IslandStack.Shown()) expandIds.Add(c.Id);
            expandCard = expandStep = 0;
            IslandSheet.TestMode = true;
            if (expandTimer == null) { expandTimer = new System.Windows.Forms.Timer { Interval = 750 }; expandTimer.Tick += (s, e) => ExpandTestTick(); }
            SelectTab(0); mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30); Wake();
            Program.Log("Island expand test: " + expandIds.Count + " cards");
            expandTimer.Start();
        }

        void ExpandTestEnd()
        {
            expandTimer.Stop();
            IslandSheet.TestMode = false;
            mode = Mode.Idle; lastHover = DateTime.MinValue; Wake();
            Program.Log("Island expand test: finished, " + expandCard + " cards");
        }

        void ShowTestCard()
        {
            int i = IslandStack.Shown().FindIndex(c => c.Id == expandId);
            mode = Mode.Panel; lastHover = DateTime.Now.AddSeconds(30);
            stackId = expandId; if (i >= 0) stackPos.Snap(i);
            Wake();
        }

        MouseEventArgs TestMouse(Point p, MouseButtons b) { float us = IslandCfg.Scale; return new MouseEventArgs(b, 1, (int)Math.Round(p.X * us), (int)Math.Round(p.Y * us), 0); }

        bool TestTap()
        {
            if (expandHit == null) return false;
            // a point of the tile no button covers
            Rectangle t = expandHit.Rect;
            for (int y = t.Top + 5; y < t.Bottom - 4; y += 4)
                for (int x = t.Left + 6; x < t.Right - 5; x += 7)
                {
                    var p = new Point(x, y);
                    Hit first = null;
                    foreach (Hit h in hits) if (h.Rect.Contains(p)) { first = h; break; }
                    if (first != expandHit) continue;
                    expandPoint = p;
                    OnMouseDown(TestMouse(p, MouseButtons.Left));
                    OnMouseUp(TestMouse(p, MouseButtons.Left));
                    return true;
                }
            return false;
        }

        void ExpandTestTick()
        {
            try
            {
                if (!Enabled || expandCard >= expandIds.Count) { ExpandTestEnd(); return; }
                expandId = expandIds[expandCard];
                switch (expandStep++)
                {
                    case 0: expandReport = ""; ShowTestCard(); return;
                    case 1:
                    case 4:
                        expandHit = null;
                        foreach (Hit h in hits) if (h.Expands == expandId && stackRect.Contains(h.Rect.Location)) { expandHit = h; break; }
                        if (!IslandSheet.Has(expandId)) { expandReport += " NO VIEW"; expandStep = 7; return; }
                        if (expandHit == null && ++expandWaits < 6) { ShowTestCard(); expandStep--; return; }
                        expandWaits = 0;
                        if (!TestTap()) { expandReport += expandHit == null ? " tap=FAIL(card not drawn)" : " tap=FAIL(no free area)"; expandStep = 7; }
                        return;
                    case 2:
                    case 5:
                        bool open = IslandSheet.IsOpen;
                        if (expandStep == 3) expandReport += " tap=" + (open ? "ok" : "FAIL");
                        if (!open) { expandStep = 7; return; }
                        string fault = IslandSheet.TestFault();
                        if (fault != null) expandReport += " draw=FAIL(" + fault + ")";
                        if (expandStep == 3) IslandSheet.TestBack(); else IslandSheet.TestEscape();
                        return;
                    case 3:
                    case 6:
                        bool back = !IslandSheet.IsOpen && mode == Mode.Panel && stackId == expandId;
                        expandReport += (expandStep == 4 ? " back=" : " esc=") + (back ? "ok" : "FAIL");
                        if (!back) expandStep = 7; else ShowTestCard();
                        return;
                    case 7:
                        // a drag on the card swipes instead of opening
                        ShowTestCard(); return;
                    case 8:
                        if (expandCard < expandIds.Count - 1)
                        {
                            var from = new Point(stackRect.Left + stackRect.Width / 2, stackRect.Top + 8);
                            OnMouseDown(TestMouse(from, MouseButtons.Left));
                            for (int k = 1; k <= 6; k++) OnMouseMove(TestMouse(new Point(from.X, from.Y - 14 * k), MouseButtons.Left));
                            OnMouseUp(TestMouse(new Point(from.X, from.Y - 84), MouseButtons.Left));
                        }
                        return;
                    default:
                        if (expandCard < expandIds.Count - 1)
                            expandReport += " swipe=" + (stackId != expandId && !IslandSheet.IsOpen && !editing ? "ok" : "FAIL");
                        Program.Log("Island expand test: " + expandId + expandReport);
                        expandCard++; expandStep = 0;
                        return;
                }
            }
            catch (Exception ex) { Program.Log("Island expand test: " + expandId + " error " + ex.Message); expandCard++; expandStep = 0; }
        }
    }
}
