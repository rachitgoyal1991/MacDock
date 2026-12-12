// Expanded views, batch 2: System, Storage, Batteries, Tools and Screenshot.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;

namespace MacDock
{
    sealed partial class IslandForm
    {
        // The island that opened the expanded view: tool and capture actions run on it.
        static IslandForm sheetOwner;

        // A rounded row: name on the left, value on the right; clickable when an action is given.
        static void SheetRow(IslandSheet s, Graphics g, RectangleF r, string name, string value, int a, Action click)
        {
            s.Round(g, r, 10 * s.Ds, click != null && !PressFx.On && r.Contains(s.Pointer) ? IslandSheet.A(IslandTheme.InkA(50), a) : s.Fill(a));
            s.Say(g, name, s.Row, s.White(a), new RectangleF(r.Left + 12, r.Top, r.Width * 0.62f, r.Height));
            if (value != null) s.Say(g, value, s.Caption, s.Gray(a), new RectangleF(r.Left, r.Top, r.Width - 12, r.Height), StringAlignment.Far);
            if (click != null) s.AddHit(Rectangle.Round(r), click);
        }

        static void SheetOpen(IslandSheet s, string target)
        {
            try { Process.Start(target); s.Dismiss(false); }
            catch (Exception e) { Program.Log("Island open: " + e.Message); }
        }

        internal sealed class SystemView : SheetView
        {
            readonly List<int> cpu = new List<int>(), ram = new List<int>();
            double sampledAt;
            volatile string[][] top = new string[0][];
            long nextTop;
            int busy;

            public override string Title { get { return "System"; } }
            public override string Symbol { get { return "network"; } }
            public override Color Tint { get { return SysPink; } }
            public override int RefreshMs { get { return 1000; } }

            void Sample()
            {
                GlanceSampler.Want();
                DriveInfoCache.Want();
                GlanceData d = GlanceSampler.Data;
                if (IslandTime.Now - sampledAt >= 0.9 && d.Cpu >= 0)
                {
                    sampledAt = IslandTime.Now;
                    cpu.Add(d.Cpu); ram.Add(Math.Max(0, d.Ram));
                    if (cpu.Count > 60) { cpu.RemoveAt(0); ram.RemoveAt(0); }
                }
                if (DateTime.UtcNow.Ticks < Interlocked.Read(ref nextTop) || Interlocked.Exchange(ref busy, 1) == 1) return;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        // Memory per app name, the five largest.
                        var sum = new Dictionary<string, long>();
                        foreach (Process p in Process.GetProcesses())
                            using (p)
                            {
                                long have;
                                sum.TryGetValue(p.ProcessName, out have);
                                sum[p.ProcessName] = have + p.WorkingSet64;
                            }
                        var l = new List<KeyValuePair<string, long>>(sum);
                        l.Sort((x, y) => y.Value.CompareTo(x.Value));
                        var rows = new List<string[]>();
                        for (int i = 0; i < Math.Min(5, l.Count); i++) rows.Add(new[] { l[i].Key, (l[i].Value / 1048576.0).ToString("N0") + " MB" });
                        top = rows.ToArray();
                    }
                    catch (Exception e) { Program.Log("Island system view: " + e.Message); }
                    finally { Interlocked.Exchange(ref nextTop, DateTime.UtcNow.AddSeconds(4).Ticks); Interlocked.Exchange(ref busy, 0); }
                });
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                Sample();
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                Graph(g, new RectangleF(left, y, w, 78 * s), "CPU", cpu, SysPink, a); y += 86 * s;
                Graph(g, new RectangleF(left, y, w, 78 * s), "Memory", ram, SysGreen, a); y += 88 * s;
                S.Say(g, "MOST MEMORY", S.Small, S.Gray(a), new RectangleF(left + 4, y, w, 18 * s)); y += 20 * s;
                string[][] rows = top;
                if (rows.Length == 0) S.Say(g, "Reading apps…", S.Caption, S.Faint(a), new RectangleF(left + 4, y, w, 22 * s));
                foreach (string[] r in rows) { SheetRow(S, g, new RectangleF(left, y, w, 28 * s), r[0], r[1], a, null); y += 31 * s; }
                S.Button(g, new RectangleF(left, p.Bottom - 40 * s, w, 30 * s), "Open Task Manager", SysBlue, a, () => SheetOpen(S, "taskmgr.exe"));
            }

            void Graph(Graphics g, RectangleF r, string name, List<int> v, Color col, int a)
            {
                float s = S.Ds;
                S.Round(g, r, 14 * s, S.Fill(a));
                S.Say(g, name, S.Row, IslandSheet.A(col, a), new RectangleF(r.Left + 12, r.Top + 4 * s, 120 * s, 20 * s));
                S.Say(g, v.Count == 0 ? "…" : v[v.Count - 1] + "%", S.Row, S.White(a), new RectangleF(r.Left, r.Top + 4 * s, r.Width - 12, 20 * s), StringAlignment.Far);
                if (v.Count < 2) return;
                var area = new RectangleF(r.Left + 12, r.Top + 28 * s, r.Width - 24, r.Height - 36 * s);
                var pts = new PointF[v.Count];
                for (int i = 0; i < v.Count; i++) pts[i] = new PointF(area.Right - (v.Count - 1 - i) * area.Width / 59f, area.Bottom - area.Height * v[i] / 100f);
                using (var pen = new Pen(IslandSheet.A(col, a), 1.8f * s) { LineJoin = LineJoin.Round }) g.DrawLines(pen, pts);
            }
        }

        internal sealed class BatteriesView : SheetView
        {
            public override string Title { get { return "Batteries"; } }
            public override string Symbol { get { return "battery"; } }
            public override Color Tint { get { return SysGreen; } }
            public override int RefreshMs { get { return 2000; } }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                GlanceSampler.Want();
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                var rows = new List<string[]>();
                if (SystemInfo.HasBattery)
                {
                    int left_ = SystemInfo.BatterySecondsLeft;
                    string state = SystemInfo.Charging ? "Charging" : SystemInfo.OnAc ? "Plugged in" : left_ > 0 ? left_ / 3600 + " h " + left_ / 60 % 60 + " min left" : "On battery";
                    rows.Add(new[] { "This PC", state, SystemInfo.BatteryPercent.ToString() });
                }
                foreach (BtBattery b in GlanceSampler.Data.Bt) rows.Add(new[] { b.Name, "Bluetooth", b.Percent.ToString() });
                if (rows.Count == 0) S.Empty(g, p, "No batteries reported", a);
                for (int i = 0; i < Math.Min(5, rows.Count); i++, y += 66 * s)
                {
                    int pct = int.Parse(rows[i][2]);
                    var r = new RectangleF(left, y, w, 60 * s);
                    S.Round(g, r, 14 * s, S.Fill(a));
                    S.Say(g, rows[i][0], S.Row, S.White(a), new RectangleF(r.Left + 12, r.Top + 4 * s, r.Width - 90 * s, 20 * s));
                    S.Say(g, pct + "%", S.TitleFont, S.White(a), new RectangleF(r.Left, r.Top + 2 * s, r.Width - 12, 26 * s), StringAlignment.Far);
                    S.Say(g, rows[i][1], S.Caption, S.Gray(a), new RectangleF(r.Left + 12, r.Top + 23 * s, r.Width - 24, 17 * s));
                    S.Slider(g, new RectangleF(r.Left + 12, r.Top + 45 * s, r.Width - 24, 6 * s), pct / 100f, IslandSheet.A(pct <= 20 ? SysRed : SysGreen, a), a, null);
                }
                float bw = (w - 10) / 2;
                S.Button(g, new RectangleF(left, p.Bottom - 40 * s, bw, 30 * s), "Power settings", SysGreen, a, () => SheetOpen(S, "ms-settings:powersleep"));
                S.Button(g, new RectangleF(left + bw + 10, p.Bottom - 40 * s, bw, 30 * s), "Bluetooth settings", SysBlue, a, () => SheetOpen(S, "ms-settings:bluetooth"));
            }
        }

        // A round tool button with its label underneath.
        static void SheetTool(IslandSheet s, Graphics g, float cx, float top, string glyph, string label, Color color, int a, Action click)
        {
            float d = 52 * s.Ds;
            var hit = new RectangleF(cx - 48 * s.Ds, top, 96 * s.Ds, d + 30 * s.Ds);
            s.Dot(g, IslandSheet.A(IslandTheme.InkA(!PressFx.On && hit.Contains(s.Pointer) ? 70 : 36), a), cx, top + d / 2, d);
            DrawToolGlyph(g, glyph, cx, top + d / 2, 1.35f * s.Ds, IslandSheet.A(color, a));
            s.Say(g, label, s.Caption, s.Gray(a), new RectangleF(hit.Left, top + d + 10 * s.Ds, hit.Width, 18 * s.Ds), StringAlignment.Center);
            s.AddHit(Rectangle.Round(hit), click);
        }

        internal sealed class ToolsView : SheetView
        {
            public override string Title { get { return "Tools"; } }
            public override string Symbol { get { return "converter"; } }
            public override Color Tint { get { return SysOrange; } }
            public override int RefreshMs { get { return 1000; } }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, y = p.Top + 20 * s, cw = (p.Width - 36) / 3f;
                var tools = new List<Tuple<string, string, Color, Action>>();
                IslandForm f = sheetOwner;
                if (f != null && IslandNotes.On) tools.Add(Tuple.Create("note", "Note", SysYellow, (Action)(() => S.CloseThen(() => f.OpenEntry(false)))));
                if (f != null && IslandCalc.On) tools.Add(Tuple.Create("calc", "Calculate", SysOrange, (Action)(() => S.CloseThen(() => f.OpenEntry(true)))));
                if (f != null && CaptureOn)
                {
                    tools.Add(Tuple.Create("shot", "Screenshot", IslandTheme.Ink, (Action)(() => S.CloseThen(() => f.ShootNow(ShotKind.Full)))));
                    tools.Add(Tuple.Create("area", "Region", IslandTheme.Ink, (Action)(() => S.CloseThen(() => f.ShootNow(ShotKind.Region)))));
                    bool on = ScreenCapture.Recording;
                    tools.Add(Tuple.Create(on ? "stop" : "rec", on ? "Stop recording" : "Record", SysRed, (Action)(() => S.CloseThen(ScreenCapture.ToggleRecord))));
                }
                tools.Add(Tuple.Create("window", "Task Manager", SysBlue, (Action)(() => SheetOpen(S, "taskmgr.exe"))));
                tools.Add(Tuple.Create("display", "Settings", SysBlue, (Action)(() => SheetOpen(S, "ms-settings:"))));
                for (int i = 0; i < tools.Count; i++)
                    SheetTool(S, g, p.Left + 18 + (i % 3 + 0.5f) * cw, y + i / 3 * 106 * s, tools[i].Item1, tools[i].Item2, tools[i].Item3, a, tools[i].Item4);
            }
        }

        internal sealed class ScreenshotView : SheetView
        {
            sealed class Recent { public string Path; public Bitmap Thumb; }
            volatile Recent[] recent;
            volatile bool closed;

            public override string Title { get { return "Screenshot"; } }
            public override string Symbol { get { return "photo"; } }
            public override Color Tint { get { return SysBlue; } }
            public override int RefreshMs { get { return 500; } } // picks up the thumbnails when they are ready
            public override void Closed() { closed = true; }

            public override void Opened()
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var list = new List<Recent>();
                    try
                    {
                        var dir = new DirectoryInfo(ShotFolder.Resolve());
                        var files = new List<FileInfo>();
                        if (dir.Exists) foreach (FileInfo f in dir.GetFiles()) { string x = f.Extension.ToLowerInvariant(); if (x == ".png" || x == ".jpg") files.Add(f); }
                        files.Sort((x, y) => y.LastWriteTimeUtc.CompareTo(x.LastWriteTimeUtc));
                        for (int i = 0; i < Math.Min(6, files.Count) && !closed; i++)
                            try
                            {
                                using (var src = Image.FromFile(files[i].FullName))
                                {
                                    var t = new Bitmap(240, 150);
                                    float k = Math.Max(240f / src.Width, 150f / src.Height);
                                    using (Graphics g = Graphics.FromImage(t)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(src, (240 - src.Width * k) / 2, (150 - src.Height * k) / 2, src.Width * k, src.Height * k); }
                                    list.Add(new Recent { Path = files[i].FullName, Thumb = t });
                                }
                            }
                            catch (Exception e) { Program.Log("Island recent capture: " + e.Message); }
                    }
                    catch (Exception e) { Program.Log("Island recent captures: " + e.Message); }
                    recent = list.ToArray();
                });
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 6 * s;
                IslandForm f = sheetOwner;
                string[] names = { "Screen", "Display", "Region", "Window" };
                for (int i = 0; i < 4; i++)
                {
                    var kind = (ShotKind)i;
                    SheetTool(S, g, left + (i + 0.5f) * w / 4, y, ShotGlyphs[i], names[i], IslandTheme.Ink, a, () => { if (f != null) S.CloseThen(() => f.ShootNow(kind)); });
                }
                y += 92 * s;
                float bw = (w - 16) / 3;
                int delay = ShotDelay;
                S.Button(g, new RectangleF(left, y, bw, 28 * s), delay == 0 ? "No delay" : "Delay " + delay + " s", SysBlue, a, () =>
                {
                    SetCfg.Set("capture-delay", (delay == 0 ? 3 : delay < 5 ? 5 : delay < 10 ? 10 : 0).ToString(), false);
                    S.Changed();
                });
                bool save = ScreenCapture.SaveToFile;
                S.Button(g, new RectangleF(left + bw + 8, y, bw, 28 * s), save ? "Save file" : "Clipboard only", SysBlue, a, () => { ScreenCapture.SaveToFile = !save; S.Changed(); });
                S.Button(g, new RectangleF(left + 2 * bw + 16, y, bw, 28 * s), "Repeat area", SysBlue, a, () => { if (f != null) S.CloseThen(() => f.ShootNow(ShotKind.Repeat)); });
                y += 40 * s;
                S.Say(g, "RECENT", S.Small, S.Gray(a), new RectangleF(left + 4, y, w, 18 * s)); y += 22 * s;
                Recent[] list = recent;
                if (list == null || list.Length == 0) S.Say(g, list == null ? "Loading…" : "No captures yet", S.Caption, S.Faint(a), new RectangleF(left + 4, y, w, 22 * s));
                else
                    for (int i = 0; i < list.Length; i++)
                    {
                        float tw = (w - 16) / 3, th = tw * 150 / 240;
                        var r = new RectangleF(left + i % 3 * (tw + 8), y + i / 3 * (th + 8), tw, th);
                        using (var path = Layered.RoundedRect(r, 8 * s))
                        using (var brush = new TextureBrush(list[i].Thumb, WrapMode.TileFlipXY))
                        {
                            brush.TranslateTransform(r.Left, r.Top); brush.ScaleTransform(r.Width / 240, r.Height / 150);
                            g.FillPath(brush, path);
                        }
                        string file = list[i].Path;
                        S.AddHit(Rectangle.Round(r), () => { S.Dismiss(false); CaptureCard.Show(file); });
                    }
                float half = (w - 8) / 2;
                S.Button(g, new RectangleF(left, p.Bottom - 40 * s, half, 30 * s), "Open folder", SysBlue, a, () => { ShotFolder.Open(); S.Dismiss(false); });
                S.Button(g, new RectangleF(left + half + 8, p.Bottom - 40 * s, half, 30 * s), "Choose folder\u2026", SysBlue, a, () => { ShotFolder.PickAsync(); S.Dismiss(false); });
            }
        }
    }
}
