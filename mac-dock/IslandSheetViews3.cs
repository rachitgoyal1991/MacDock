// Expanded views, batch 3: Timers, Focus and habit rings, Unit converter, Countdown, Recent files and Photo memories.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        internal sealed class TimersView : SheetView
        {
            public override string Title { get { return "Timers"; } }
            public override string Symbol { get { return "hourglass"; } }
            public override Color Tint { get { return SysOrange; } }
            public override int RefreshMs { get { return 200; } }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                IslandForm f = sheetOwner;
                if (f == null) return;
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 6 * s, half = (w - 10) / 2;
                S.Say(g, "TIMER", S.Small, S.Gray(a), new RectangleF(left + 4, y, w, 18 * s)); y += 20 * s;
                bool done = f.timerOn && !f.timerPaused && f.TimerRemain <= 0;
                S.Say(g, f.timerOn && !done ? Clock(f.TimerRemain) : "0:00", S.Huge, f.timerOn ? S.White(a) : S.Faint(a), new RectangleF(left, y, w, 60 * s), StringAlignment.Center); y += 64 * s;
                if (f.timerOn) S.Slider(g, new RectangleF(left, y, w, 6 * s), (float)(1 - f.TimerRemain / Math.Max(1, f.timerTotal)), IslandSheet.A(SysOrange, a), a, null);
                y += 16 * s;
                int[] mins = { 1, 5, 10, 15, 25, 45 };
                float cw = (w - 40) / 6;
                for (int i = 0; i < mins.Length; i++)
                {
                    int m = mins[i];
                    S.Button(g, new RectangleF(left + i * (cw + 8), y, cw, 30 * s), m + " m", SysOrange, a, () => { f.TimerStart(m); S.Changed(); });
                }
                y += 40 * s;
                if (f.timerOn)
                {
                    S.Button(g, new RectangleF(left, y, half, 32 * s), f.timerPaused ? "Resume" : "Pause", SysOrange, a, () => { f.TimerPause(); S.Changed(); });
                    S.Button(g, new RectangleF(left + half + 10, y, half, 32 * s), "Cancel", SysRed, a, () => { f.TimerCancel(); S.Changed(); });
                }
                y += 52 * s;
                S.Say(g, "STOPWATCH", S.Small, S.Gray(a), new RectangleF(left + 4, y, w, 18 * s)); y += 20 * s;
                TimeSpan t = TimeSpan.FromSeconds(f.SwElapsed);
                S.Say(g, (int)t.TotalMinutes + ":" + t.Seconds.ToString("00") + "." + t.Milliseconds / 100, S.Huge, f.swOn ? S.White(a) : S.Faint(a), new RectangleF(left, y, w, 60 * s), StringAlignment.Center); y += 68 * s;
                S.Button(g, new RectangleF(left, y, half, 32 * s), !f.swOn ? "Start" : f.swRunning ? "Stop" : "Resume", SysGreen, a, () => { f.SwToggle(); S.Changed(); });
                S.Button(g, new RectangleF(left + half + 10, y, half, 32 * s), "Reset", SysRed, a, () => { f.SwReset(); S.Changed(); });
                if (!IslandCfg.TimerOn) S.Say(g, "Timers are switched off in Settings > Island Widgets.", S.Caption, S.Gray(a), new RectangleF(left, p.Bottom - 30 * s, w, 20 * s), StringAlignment.Center);
            }
        }

        internal sealed class RingsView : SheetView
        {
            public override string Title { get { return "Focus and habits"; } }
            public override string Symbol { get { return "hourglass"; } }
            public override Color Tint { get { return SysPink; } }
            public override int RefreshMs { get { return 500; } }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                IslandForm f = sheetOwner;
                if (f == null) return;
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s, dia = 130 * s, band = dia * 0.1f;
                var o = new RectangleF(p.Left + (p.Width - dia) / 2, y, dia, dia);
                o.Inflate(-band / 2, -band / 2);
                double[] v = { f.PomoFraction, IslandCfg.WaterCount() / (double)IslandCfg.WaterGoal, f.StandFraction };
                Color[] col = { SysPink, SysBlue, SysOrange };
                for (int i = 0; i < 3; i++, o.Inflate(-band - 2, -band - 2)) f.Ring(g, o, Math.Min(1, v[i]), col[i], band, a);
                y += dia + 12 * s;

                // focus
                var card = new RectangleF(left, y, w, 108 * s);
                S.Round(g, card, 14 * s, S.Fill(a));
                string state = !IslandCfg.PomodoroOn ? "Focus is off" : !f.PomoActive ? "Focus" : (pomo == PomoState.Focus ? "Focus  " : "Break  ") + Clock(f.PomoRemain) + (pomoPaused ? "  paused" : "");
                S.Say(g, state, S.Row, IslandSheet.A(SysPink, a), new RectangleF(left + 12, y + 6 * s, w - 24, 20 * s));
                float bw = (w - 40) / 3, by = y + 32 * s;
                S.Button(g, new RectangleF(left + 12, by, bw, 28 * s), !f.PomoActive ? "Start" : pomoPaused ? "Resume" : "Pause", SysPink, a, () => { if (f.PomoActive) f.PomoTogglePause(); else f.PomoBegin(PomoState.Focus); S.Changed(); });
                S.Button(g, new RectangleF(left + 20 + bw, by, bw, 28 * s), "Skip", SysPink, a, () => { if (f.PomoActive) f.PomoSkip(); S.Changed(); });
                S.Button(g, new RectangleF(left + 28 + 2 * bw, by, bw, 28 * s), "Stop", SysRed, a, () => { f.PomoStop(); S.Changed(); });
                float half = (w - 36) / 2;
                Stepper(g, new RectangleF(left + 12, y + 70 * s, half, 28 * s), "Focus " + IslandCfg.FocusMin + " m", "island-pomo-focus", IslandCfg.FocusMin, 5, 1, 180, a);
                Stepper(g, new RectangleF(left + 24 + half, y + 70 * s, half, 28 * s), "Break " + IslandCfg.BreakMin + " m", "island-pomo-break", IslandCfg.BreakMin, 1, 1, 60, a);
                y += 116 * s;

                // water
                card = new RectangleF(left, y, w, 72 * s);
                S.Round(g, card, 14 * s, S.Fill(a));
                int count = IslandCfg.WaterCount();
                S.Say(g, "Water today  " + count + " / " + IslandCfg.WaterGoal, S.Row, IslandSheet.A(SysBlue, a), new RectangleF(left + 12, y + 6 * s, w - 24, 20 * s));
                float third = (w - 40) / 3;
                S.Button(g, new RectangleF(left + 12, y + 34 * s, third, 28 * s), "− Glass", SysBlue, a, () => { IslandCfg.SetWaterCount(count - 1); S.Changed(); });
                S.Button(g, new RectangleF(left + 20 + third, y + 34 * s, third, 28 * s), "+ Glass", SysBlue, a, () => { IslandCfg.SetWaterCount(count + 1); f.nextWater = DateTime.Now.AddMinutes(IslandCfg.WaterEvery); S.Changed(); });
                Stepper(g, new RectangleF(left + 28 + 2 * third, y + 34 * s, third, 28 * s), "Goal " + IslandCfg.WaterGoal, "island-water-goal", IslandCfg.WaterGoal, 1, 1, 30, a);
                y += 80 * s;

                // stand
                card = new RectangleF(left, y, w, 44 * s);
                S.Round(g, card, 14 * s, S.Fill(a));
                string stand = !IslandCfg.StandOn ? "Stand up is off" : "Stand up in " + (int)Math.Ceiling(Math.Max(0, (f.nextStand - DateTime.Now).TotalMinutes)) + " min";
                S.Say(g, stand, S.Row, IslandSheet.A(SysOrange, a), new RectangleF(left + 12, y, w - 130 * s, card.Height));
                S.Button(g, new RectangleF(card.Right - 112 * s, y + 8 * s, 100 * s, 28 * s), "Stood up", SysOrange, a, () => { f.nextStand = DateTime.Now.AddMinutes(IslandCfg.StandEvery); S.Changed(); });
            }

            // "− label +" in one capsule, saving the new number.
            void Stepper(Graphics g, RectangleF r, string label, string key, int value, int step, int min, int max, int a)
            {
                S.Round(g, r, r.Height / 2, S.Fill(a));
                S.Say(g, label, S.Caption, S.White(a), r, StringAlignment.Center);
                for (int dir = -1; dir <= 1; dir += 2)
                {
                    var b = new RectangleF(dir < 0 ? r.Left : r.Right - r.Height, r.Top, r.Height, r.Height);
                    S.Say(g, dir < 0 ? "−" : "+", S.Row, S.Gray(a), b, StringAlignment.Center);
                    int next = Math.Max(min, Math.Min(max, value + dir * step));
                    S.AddHit(Rectangle.Round(b), () => { SetCfg.Set(key, next.ToString(), false); S.Changed(); });
                }
            }
        }

        internal sealed class ConverterView : SheetView
        {
            // Category, then units as "name:factor to the first unit". Temperature is handled by formula.
            static readonly string[][] kinds =
            {
                new[] { "Length", "m:1", "km:1000", "cm:0.01", "mi:1609.344", "ft:0.3048", "in:0.0254" },
                new[] { "Weight", "kg:1", "g:0.001", "lb:0.45359237", "oz:0.028349523", "t:1000" },
                new[] { "Temp", "°C:1", "°F:1", "K:1" },
                new[] { "Volume", "L:1", "mL:0.001", "gal:3.785411784", "cup:0.2365882", "m³:1000" },
                new[] { "Area", "m²:1", "km²:1000000", "ft²:0.09290304", "acre:4046.8564", "ha:10000" },
                new[] { "Speed", "km/h:1", "m/s:3.6", "mph:1.609344", "kn:1.852" },
                new[] { "Data", "MB:1", "KB:0.0009765625", "GB:1024", "TB:1048576" },
            };
            static int kind, from = 0, to = 1;
            static string typed = "1";

            public override string Title { get { return "Unit converter"; } }
            public override string Symbol { get { return "converter"; } }
            public override Color Tint { get { return SysGreen; } }

            void Press(char c)
            {
                if (c >= '0' && c <= '9') typed = typed == "0" ? c.ToString() : typed.Length < 12 ? typed + c : typed;
                else if (c == '.' && typed.IndexOf('.') < 0) typed += ".";
                else if (c == '-') typed = typed.StartsWith("-") ? typed.Substring(1) : "-" + typed;
                else if (c == '<') typed = typed.Length > 1 && typed != "-0" ? typed.Substring(0, typed.Length - 1) : "0";
                else if (c == 'C') typed = "0";
                S.Changed();
            }

            public override void Typed(char c) { if (char.IsDigit(c) || c == '.' || c == '-') Press(c); }
            public override bool Key(Keys key)
            {
                if (key == Keys.Back) { Press('<'); return true; }
                if (key == Keys.Delete) { Press('C'); return true; }
                return false;
            }

            static double Convert_(double v)
            {
                string[] k = kinds[kind];
                string[] f = k[from + 1].Split(':'), t = k[to + 1].Split(':');
                if (k[0] != "Temp") return v * double.Parse(f[1], CultureInfo.InvariantCulture) / double.Parse(t[1], CultureInfo.InvariantCulture);
                double c = f[0] == "°C" ? v : f[0] == "°F" ? (v - 32) * 5 / 9 : v - 273.15;
                return t[0] == "°C" ? c : t[0] == "°F" ? c * 9 / 5 + 32 : c + 273.15;
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                for (int i = 0; i < kinds.Length; i++)
                {
                    int pick = i;
                    float cw = (w - 18) / 4;
                    Chip(g, new RectangleF(left + i % 4 * (cw + 6), y + i / 4 * 30 * s, cw, 26 * s), kinds[i][0], i == kind, a, () => { kind = pick; from = 0; to = 1; S.Changed(); });
                }
                y += 66 * s;
                double v;
                double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
                Value(g, new RectangleF(left, y, w, 46 * s), typed, from, true, a); y += 80 * s;
                Value(g, new RectangleF(left, y, w, 46 * s), Convert_(v).ToString("0.######", CultureInfo.InvariantCulture), to, false, a); y += 82 * s;
                string[] keys = { "7", "8", "9", "<", "4", "5", "6", "C", "1", "2", "3", "-", "Swap", "0", ".", "Copy" };
                float kw = (w - 18) / 4, kh = Math.Max(26 * s, (p.Bottom - 10 * s - y - 18) / 4);
                for (int i = 0; i < keys.Length; i++)
                {
                    string k = keys[i];
                    var r = new RectangleF(left + i % 4 * (kw + 6), y + i / 4 * (kh + 6), kw, kh);
                    Action act = () => Press(k[0]);
                    if (k == "Swap") act = () => { int x = from; from = to; to = x; S.Changed(); };
                    if (k == "Copy") act = () => { try { Clipboard.SetText(Convert_(v).ToString("0.######", CultureInfo.InvariantCulture)); } catch (Exception e) { Program.Log("Converter copy: " + e.Message); } };
                    S.Button(g, r, k == "<" ? "⌫" : k == "-" ? "±" : k, k.Length > 1 ? SysGreen : IslandTheme.Ink, a, act);
                }
            }

            void Value(Graphics g, RectangleF r, string text, int unit, bool source, int a)
            {
                float s = S.Ds;
                S.Round(g, r, 12 * s, S.Fill(a));
                S.Say(g, text, S.TitleFont, source ? S.White(a) : IslandSheet.A(SysGreen, a), new RectangleF(r.Left + 12, r.Top, r.Width - 24, r.Height), StringAlignment.Far);
                string[] k = kinds[kind];
                float cw = (r.Width - (k.Length - 2) * 5) / (k.Length - 1);
                for (int i = 0; i < k.Length - 1; i++)
                {
                    int pick = i;
                    Chip(g, new RectangleF(r.Left + i * (cw + 5), r.Bottom + 5 * s, cw, 24 * s), k[i + 1].Split(':')[0], i == unit, a, () => { if (source) from = pick; else to = pick; S.Changed(); });
                }
            }

            void Chip(Graphics g, RectangleF r, string label, bool lit, int a, Action click)
            {
                S.Round(g, r, r.Height / 2, lit ? IslandSheet.A(SysGreen, a) : S.Fill(a));
                S.Say(g, label, S.Caption, lit ? IslandSheet.A(Color.Black, a) : S.White(a), r, StringAlignment.Center);
                S.AddHit(Rectangle.Round(r), click);
            }
        }

        internal sealed class CountdownView : SheetView
        {
            readonly LineInput input = new LineInput(60);
            DateTime date = DateTime.Today.AddDays(7);

            public override string Title { get { return "Countdown"; } }
            public override string Symbol { get { return "calendar"; } }
            public override Color Tint { get { return SysPink; } }

            public override int RefreshMs { get { return 530; } }
            public override void Typed(char c) { input.Type(c); S.Changed(); }
            public override bool Key(Keys key)
            {
                if (key == Keys.Return) { Add(); return true; }
                if (!input.Key(key)) return false;
                S.Changed(); return true;
            }
            void Add()
            {
                if (input.Text.Trim().Length == 0) return;
                var l = CountdownFile.Lines();
                l.Insert(0, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + input.Text.Trim());
                CountdownFile.Save(l);
                input.Clear(); S.ScrollTop(); S.Changed();
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                var field = new RectangleF(left, y, w, 34 * s);
                S.Round(g, field, 10 * s, S.Fill(a));
                input.Draw(g, new RectangleF(left + 10, y, w - 20, field.Height), S.Row, S.White(a), IslandSheet.A(SysPink, a), S.Faint(a), "Name a new countdown", true);
                S.AddHit(Rectangle.Round(field), () => { input.Click(S.Pointer.X); S.Changed(); });
                y += 42 * s;
                S.Say(g, date.ToString("ddd, d MMM yyyy"), S.Row, S.White(a), new RectangleF(left, y, w, 22 * s), StringAlignment.Center);
                y += 28 * s;
                string[] names = { "−1 mo", "−1 wk", "−1 d", "+1 d", "+1 wk", "+1 mo" };
                Func<DateTime>[] to = { () => date.AddMonths(-1), () => date.AddDays(-7), () => date.AddDays(-1), () => date.AddDays(1), () => date.AddDays(7), () => date.AddMonths(1) };
                float cw = (w - 30) / 6;
                for (int i = 0; i < 6; i++)
                {
                    Func<DateTime> next = to[i];
                    S.Button(g, new RectangleF(left + i * (cw + 6), y, cw, 28 * s), names[i], SysPink, a, () => { date = next(); S.Changed(); });
                }
                y += 36 * s;
                S.Button(g, new RectangleF(left, y, w, 30 * s), "Add countdown", SysPink, a, Add);
                y += 40 * s;
                var list = CountdownFile.Lines();
                var area = new RectangleF(left, y, w, p.Bottom - 10 * s - y);
                var state = g.Save();
                g.SetClip(area, CombineMode.Intersect);
                float at = y - S.Scroll;
                for (int i = 0; i < list.Count; i++, at += 46 * s)
                {
                    DateTime d = DateTime.ParseExact(list[i].Substring(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                    var r = new RectangleF(left, at, w, 42 * s);
                    if (r.Bottom < area.Top || r.Top > area.Bottom) continue;
                    S.Round(g, r, 10 * s, S.Fill(a));
                    int days = (d - DateTime.Today).Days, index = i;
                    S.Say(g, list[i].Substring(10).Trim(), S.Row, S.White(a), new RectangleF(r.Left + 12, r.Top + 3 * s, w - 150 * s, 20 * s));
                    S.Say(g, d.ToString("d MMM yyyy") + (i == 0 ? "  ·  on the card" : ""), S.Caption, S.Gray(a), new RectangleF(r.Left + 12, r.Top + 22 * s, w - 150 * s, 17 * s));
                    S.Say(g, days == 0 ? "Today" : Math.Abs(days) + (days > 0 ? " d left" : " d ago"), S.Row, IslandSheet.A(SysPink, a), new RectangleF(r.Right - 150 * s, r.Top, 110 * s, r.Height), StringAlignment.Far);
                    var x = new RectangleF(r.Right - 32 * s, r.Top + 9 * s, 24 * s, 24 * s);
                    S.Say(g, "✕", S.Row, S.Gray(a), x, StringAlignment.Center);
                    var row = Rectangle.Round(RectangleF.Intersect(r, area));
                    S.AddHit(row, () => { var l = CountdownFile.Lines(); if (index < l.Count) { string line = l[index]; l.RemoveAt(index); l.Insert(0, line); CountdownFile.Save(l); S.ScrollTop(); S.Changed(); } });
                    S.AddHit(Rectangle.Round(RectangleF.Intersect(x, area)), () => { var l = CountdownFile.Lines(); if (index < l.Count) { l.RemoveAt(index); CountdownFile.Save(l); S.Changed(); } });
                }
                if (list.Count == 0) S.Say(g, "Until then the card counts down to New Year.", S.Caption, S.Faint(a), new RectangleF(left, y + 6 * s, w, 22 * s), StringAlignment.Center);
                S.ScrollLimit(list.Count * 46 * s - area.Height);
                g.Restore(state);
            }
        }

        internal sealed class RecentFilesView : SheetView
        {
            volatile string[] links;

            public override string Title { get { return "Recent files"; } }
            public override string Symbol { get { return "note"; } }
            public override Color Tint { get { return SysBlue; } }
            public override int RefreshMs { get { return 500; } }

            public override void Opened()
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        var files = new List<FileInfo>(new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.Recent)).GetFiles("*.lnk"));
                        files.Sort((x, y) => y.LastWriteTimeUtc.CompareTo(x.LastWriteTimeUtc));
                        var l = new List<string>();
                        for (int i = 0; i < Math.Min(30, files.Count); i++) l.Add(files[i].FullName);
                        links = l.ToArray();
                    }
                    catch (Exception e) { Program.Log("Island recent files: " + e.Message); links = new string[0]; }
                });
            }

            // Shows the shortcut's target selected in Explorer.
            void Reveal(string link)
            {
                try
                {
                    object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                    object sc = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
                    string target = sc.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, sc, null) as string;
                    if (string.IsNullOrEmpty(target)) return;
                    Process.Start("explorer.exe", "/select,\"" + target + "\"");
                    S.Dismiss(false);
                }
                catch (Exception e) { Program.Log("Island reveal: " + e.Message); }
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                string[] list = links;
                if (list == null || list.Length == 0) { S.Empty(g, p, list == null ? "Loading…" : "No recent files", a); return; }
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36;
                var area = new RectangleF(left, p.Top + 4 * s, w, p.Height - 14 * s);
                var state = g.Save();
                g.SetClip(area, CombineMode.Intersect);
                float y = area.Top - S.Scroll;
                foreach (string each in list)
                {
                    string link = each;
                    var r = new RectangleF(left, y, w, 34 * s);
                    y += 38 * s;
                    if (r.Bottom < area.Top || r.Top > area.Bottom) continue;
                    var show = new RectangleF(r.Right - 58 * s, r.Top + 5 * s, 52 * s, 24 * s);
                    SheetRow(S, g, r, "", null, a, () => SheetOpen(S, link));
                    S.Say(g, Path.GetFileNameWithoutExtension(link), S.Row, S.White(a), new RectangleF(r.Left + 12, r.Top, r.Width - 80 * s, r.Height));
                    if (show.Top >= area.Top && show.Bottom <= area.Bottom) S.Button(g, show, "Show", SysBlue, a, () => Reveal(link));
                }
                S.ScrollLimit(list.Length * 38 * s - area.Height);
                g.Restore(state);
            }
        }

        internal sealed class MemoriesView : SheetView
        {
            volatile string[] photos;
            volatile Bitmap image;
            volatile string shown = "";
            int at, request;
            Bitmap fitted, fittedFrom;
            string caption;

            public override string Title { get { return "Photo memories"; } }
            public override string Symbol { get { return "photo"; } }
            public override Color Tint { get { return SysOrange; } }
            public override int RefreshMs { get { return 200; } }
            public override void Closed() { request++; }

            public override void Opened()
            {
                MemoryPhoto.Shot current = MemoryPhoto.Current;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var found = MemoryPhoto.List();
                    found.Sort((x, y) => y.LastWriteTimeUtc.CompareTo(x.LastWriteTimeUtc));
                    photos = found.ConvertAll(f => f.FullName).ToArray();
                    if (current != null) at = Math.Max(0, Array.IndexOf(photos, current.Path));
                    Load();
                });
            }

            void Load()
            {
                string[] list = photos;
                if (list == null || list.Length == 0) return;
                int id = ++request;
                string path = list[at = (at % list.Length + list.Length) % list.Length];
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        Bitmap small = Thumbs.Load(path, 900, 900);
                        if (id != request) { small.Dispose(); return; }
                        image = small; shown = path;
                    }
                    catch (Exception e) { Program.Log("Island photo: " + e.Message); }
                });
            }

            void Go(int d) { at += d; Load(); }

            public override bool Key(Keys key)
            {
                if (key == Keys.Left) { Go(-1); return true; }
                if (key == Keys.Right) { Go(1); return true; }
                return false;
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                string[] list = photos;
                if (list == null || list.Length == 0) { S.Empty(g, p, list == null ? "Loading…" : "No photos in your Pictures folder", a); return; }
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36;
                var box = new RectangleF(left, p.Top + 4 * s, w, p.Height - 94 * s);
                S.Round(g, box, 16 * s, S.Fill(a));
                Bitmap bmp = image;
                string path = shown;
                if (bmp != null)
                {
                    float k = Math.Min(box.Width / bmp.Width, box.Height / bmp.Height);
                    var r = new RectangleF(box.Left + (box.Width - bmp.Width * k) / 2, box.Top + (box.Height - bmp.Height * k) / 2, bmp.Width * k, bmp.Height * k);
                    // Scaled once to its size on screen: resampling the large picture every frame stalls the opening.
                    if (fittedFrom != bmp)
                    {
                        if (fitted != null) fitted.Dispose();
                        fitted = new Bitmap(Math.Max(1, (int)(r.Width * IslandCfg.Scale)), Math.Max(1, (int)(r.Height * IslandCfg.Scale)), System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                        using (Graphics f = Graphics.FromImage(fitted)) { f.InterpolationMode = InterpolationMode.HighQualityBicubic; f.DrawImage(bmp, 0, 0, fitted.Width, fitted.Height); }
                        fittedFrom = bmp;
                        caption = Path.GetFileName(path) + "  ·  " + File.GetLastWriteTime(path).ToString("d MMM yyyy");
                    }
                    var state = g.Save();
                    g.InterpolationMode = InterpolationMode.Bilinear;
                    using (var ia = new System.Drawing.Imaging.ImageAttributes())
                    {
                        ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = a / 255f });
                        g.DrawImage(fitted, Rectangle.Round(r), 0, 0, fitted.Width, fitted.Height, GraphicsUnit.Pixel, ia);
                    }
                    g.Restore(state);
                    S.Say(g, caption, S.Caption, S.Gray(a), new RectangleF(left, box.Bottom + 6 * s, w, 20 * s), StringAlignment.Center);
                }
                float by = box.Bottom + 34 * s, bw = (w - 24) / 4;
                S.Button(g, new RectangleF(left, by, bw, 30 * s), "Previous", SysOrange, a, () => Go(-1));
                S.Button(g, new RectangleF(left + bw + 8, by, bw, 30 * s), "Next", SysOrange, a, () => Go(1));
                S.Button(g, new RectangleF(left + 2 * (bw + 8), by, bw, 30 * s), "Open", SysBlue, a, () => { if (path.Length > 0) SheetOpen(S, path); });
                S.Button(g, new RectangleF(left + 3 * (bw + 8), by, bw, 30 * s), "Show", SysBlue, a, () =>
                {
                    if (path.Length == 0) return;
                    Process.Start("explorer.exe", "/select,\"" + path + "\"");
                    S.Dismiss(false);
                });
            }
        }
    }
}
