// Extra Smart Stack cards, modelled on iOS widgets. All offline: Windows calls, local files and date maths.
// Each has its own switch in Settings > Dynamic Island > Smart Stack card order. The note card: IslandQuickNote.cs.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MacDock
{
    sealed partial class IslandForm
    {
        // Apple system colours (dark appearance; the island is always black).
        static readonly Color SysBlue = Color.FromArgb(10, 132, 255), SysGreen = Color.FromArgb(48, 209, 88),
            SysRed = Color.FromArgb(255, 69, 58), SysOrange = Color.FromArgb(255, 159, 10), SysYellow = Color.FromArgb(255, 214, 10),
            SysPink = Color.FromArgb(255, 55, 95), SysTeal = Color.FromArgb(100, 210, 255), SysIndigo = Color.FromArgb(125, 122, 255);

        static Font tinyFont;
        System.Windows.Forms.Timer screenTimer;

        void RegisterMoreCards()
        {
            tinyFont = Typography.Text(7.5f, Weight.Medium);
            More("battery", 71, () => SystemInfo.HasBattery || GlanceSampler.Data.Bt.Count > 0, DrawBatteryCard);
            More("system", 72, () => true, DrawSystemCard);
            More("storage", 73, () => true, DrawStorageCard);
            More("network", 74, () => true, DrawNetworkCard);
            More("month", 75, () => true, DrawMonthCard);
            More("sun", 76, () => true, DrawSunCard);
            More("moonphase", 77, () => true, DrawMoonCard);
            More("screentime", 78, () => ScreenUse.Enabled, DrawScreenTimeCard);
            More("note", 79, () => true, DrawNoteCard);
            More("worldclock", 21, () => true, DrawClockCard);
            More("photo", 80, () => true, DrawPhotoCard);
            More("pcmanager", 81, () => PCManagerApp.Enabled, DrawPcCard);
            More("activitymon", 84, () => true, DrawActivityCard);
            More("calculator", 82, () => CalculatorApp.Enabled, DrawCalculatorCard);
            More("quicklook", 83, () => global::MacDock.QuickLook.Enabled, DrawQuickLookCard);
            screenTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            screenTimer.Tick += (s, e) => CheckEventAlerts();
            screenTimer.Start();
            ScreenUse.Start();
        }

        void More(string id, int order, Func<bool> visible, Action<IslandCardContext, RectangleF> draw)
        {
            IslandStack.Register(new IslandCard(id, order, visible, s => (int)(92 * s), draw));
        }

        // ---------- shared pieces ----------

        void CardText(IslandCardContext c, string text, Font font, Color color, float x, float y, float w, float h, StringAlignment align = StringAlignment.Near)
        {
            using (var b = new SolidBrush(c.Fade(color)))
            using (var sf = new StringFormat { Alignment = align, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                c.G.DrawStringAA(text, font, b, new RectangleF(x, y, w, h), sf);
        }

        static Color Secondary { get { return IslandTheme.InkA(160); } }

        // Widget header: tinted symbol and title on the 18 px content margin.
        void CardHeader(IslandCardContext c, RectangleF r, string symbol, string title, Color tint)
        {
            float s = c.Scale, y = r.Top + 6 * s, h = 18 * s;
            IslandSharp.Stack(c.G, symbol, r.Left + 18 + 7 * s, y + h / 2f, 0.62f * s, c.Fade(tint));
            CardText(c, title, nameFont, tint, r.Left + 18 + 18 * s, y, r.Width - 36 - 18 * s, h);
        }

        void Bar(IslandCardContext c, float x, float y, float w, float h, double fraction, Color color)
        {
            using (var p = Layered.RoundedRect(new Rectangle((int)x, (int)y, (int)w, (int)h), (int)h / 2))
            using (var b = new SolidBrush(c.Fade(IslandTheme.InkA(45))))
                c.G.FillPath(b, p);
            int fw = (int)(w * Math.Max(0, Math.Min(1, fraction)));
            if (fw < (int)h) return;
            using (var p = Layered.RoundedRect(new Rectangle((int)x, (int)y, fw, (int)h), (int)h / 2))
            using (var b = new SolidBrush(c.Fade(color)))
                c.G.FillPath(b, p);
        }

        // ---------- cards ----------

        void DrawBatteryCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            CardHeader(c, r, "battery", "Batteries", SysGreen);
            var rows = new List<KeyValuePair<string, int>>(); // device kind, level
            if (SystemInfo.HasBattery) rows.Add(new KeyValuePair<string, int>("macbook", SystemInfo.BatteryPercent));
            GlanceSampler.Want();
            foreach (BtBattery b in GlanceSampler.Data.Bt) rows.Add(new KeyValuePair<string, int>(DeviceKind(b.Name), b.Percent));
            if (rows.Count == 0) { CardText(c, "No battery devices", bodyFont, Secondary, r.Left + 18, r.Top + 40 * s, r.Width - 36, 20 * s); return; }
            int n = Math.Min(4, rows.Count);
            const float d = 42;
            float slot = (r.Width - 36) / 4f, first = r.Left + r.Width / 2f - n * slot / 2f, top = r.Top + 29 * s;
            for (int i = 0; i < n; i++)
            {
                bool pc = rows[i].Key == "macbook";
                float cx = first + i * slot + slot / 2f;
                DrawBatteryRing(c.G, cx - d / 2, top, d, rows[i].Value, pc && (SystemInfo.OnAc || SystemInfo.Charging), pc && SystemInfo.Saver, rows[i].Key, c.Alpha);
                CardText(c, rows[i].Value + "%", bodyFont, IslandTheme.Ink, cx - slot / 2f, top + d + 5 * s, slot, 18 * s, StringAlignment.Center);
            }
        }

        void DrawSystemCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            GlanceSampler.Want();
            DriveInfoCache.Want();
            GlanceData d = GlanceSampler.Data;
            DriveRow sys = DriveInfoCache.Rows.Length > 0 ? DriveInfoCache.Rows[0] : null;
            int[] v = { d.Cpu, d.Ram, sys == null ? -1 : sys.Percent };
            string[] names = { "CPU", "Memory", "System disk" };
            Color[] col = { SysPink, SysGreen, SysTeal };
            float dia = r.Height - 14 * s, w = dia * 0.11f;
            var o = new RectangleF(r.Left + 22, r.Top + 7 * s, dia, dia);
            o.Inflate(-w / 2f, -w / 2f);
            for (int i = 0; i < 3; i++, o.Inflate(-w - 1.5f, -w - 1.5f)) Ring(c.G, o, Math.Max(0, v[i]) / 100.0, col[i], w, c.Alpha);
            float x = r.Left + 38 + dia, y = r.Top + 14 * s;
            for (int i = 0; i < 3; i++, y += 22 * s)
            {
                CardText(c, names[i], nameFont, col[i], x, y, r.Right - 18 - x - 52 * s, 20 * s);
                CardText(c, v[i] < 0 ? "…" : v[i] + "%", boldFont, IslandTheme.Ink, r.Right - 18 - 52 * s, y, 52 * s, 20 * s, StringAlignment.Far);
            }
        }

        void DrawNetworkCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            GlanceSampler.Want();
            GlanceData d = GlanceSampler.Data;
            NetKind net = SystemInfo.Net;
            CardHeader(c, r, "network", "Connectivity", SysBlue);
            float cy = r.Top + 46 * s, rad = 16 * s;
            bool on = net != NetKind.None;
            using (var b = new SolidBrush(c.Fade(on ? SysBlue : IslandTheme.InkA(50)))) c.G.FillEllipse(b, r.Left + 18, cy - rad, rad * 2, rad * 2);
            if (net == NetKind.Ethernet) IslandSharp.Stack(c.G, "network", r.Left + 18 + rad, cy, 0.8f * s, c.Fade(IslandTheme.Ink));
            else IslandSharp.Cc(c.G, "wifi", r.Left + 18 + rad, cy, 0.75f * s, c.Fade(IslandTheme.Ink));
            float x = r.Left + 26 + rad * 2, half = r.Right - 18 - x - 100 * s;
            CardText(c, net == NetKind.Wifi ? "Wi-Fi" : net == NetKind.Ethernet ? "Ethernet" : "Offline", boldFont, IslandTheme.Ink, x, cy - 18 * s, half, 18 * s);
            CardText(c, on ? "Connected" : "Not connected", nameFont, Secondary, x, cy, half, 18 * s);
            CardText(c, "↓ " + Rate(d.Down), nameFont, SysGreen, r.Right - 18 - 100 * s, cy - 18 * s, 100 * s, 18 * s, StringAlignment.Far);
            CardText(c, "↑ " + Rate(d.Up), nameFont, SysOrange, r.Right - 18 - 100 * s, cy, 100 * s, 18 * s, StringAlignment.Far);
            var bt = d.Bt;
            string line = bt.Count == 0 ? "No Bluetooth battery devices connected" : "Bluetooth: " + Typography.Safe(string.Join(", ", bt.ConvertAll(x2 => x2.Name).ToArray()));
            CardText(c, line, Typography.FontFor(nameFont, line), Secondary, r.Left + 18, r.Top + 68 * s, r.Width - 36, 18 * s);
        }

        static string Rate(long bytes)
        {
            if (bytes < 0) return "…";
            return bytes >= 1048576 ? (bytes / 1048576.0).ToString("0.0") + " MB/s" : (bytes / 1024) + " KB/s";
        }

        void DrawMonthCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            DateTime now = DateTime.Now, first = new DateTime(now.Year, now.Month, 1);
            CardHeader(c, r, "calendar", now.ToString("MMMM"), SysRed);
            CardText(c, now.Day.ToString(), bigFont, IslandTheme.Ink, r.Left + 18, r.Top + 28 * s, 90 * s, 34 * s);
            CardText(c, now.ToString("dddd"), nameFont, Secondary, r.Left + 18, r.Top + 64 * s, 90 * s, 18 * s);
            var fmt = CultureInfo.CurrentCulture.DateTimeFormat;
            int start = (int)fmt.FirstDayOfWeek, lead = ((int)first.DayOfWeek - start + 7) % 7, days = DateTime.DaysInMonth(now.Year, now.Month);
            int weeks = (lead + days + 6) / 7;
            float x0 = r.Left + 18 + 94 * s, cw = (r.Right - 18 - x0) / 7f, rh = 82f * s / (weeks + 1), y0 = r.Top + 5 * s;
            for (int i = 0; i < 7; i++)
                CardText(c, fmt.GetShortestDayName((DayOfWeek)((start + i) % 7)).Substring(0, 1), tinyFont, Secondary, x0 + i * cw - 4, y0, cw + 8, rh, StringAlignment.Center);
            for (int day = 1; day <= days; day++)
            {
                int at = lead + day - 1;
                float x = x0 + (at % 7) * cw, y = y0 + (at / 7 + 1) * rh;
                if (day == now.Day)
                    using (var b = new SolidBrush(c.Fade(SysRed))) c.G.FillEllipse(b, x + cw / 2f - rh / 2f - 1, y - 1, rh + 2, rh + 2);
                bool holiday = day != now.Day && Holidays.NameOn(new DateTime(now.Year, now.Month, day)) != null;
                CardText(c, day.ToString(), tinyFont, holiday ? SysRed : IslandTheme.Ink, x - 4, y, cw + 8, rh + 1, StringAlignment.Center);
            }
        }

        void DrawSunCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            DateTime now = DateTime.Now;
            // The weather location when that setting has one; otherwise a rough guess from the time zone, labelled as such.
            Weather w = WeatherFeed.Current;
            double lat = w != null ? w.Lat : 28, lon = w != null ? w.Lon : TimeZoneInfo.Local.BaseUtcOffset.TotalHours * 15;
            DateTime rise, set;
            bool ok = SkyMaths.SunTimes(now.Date, lat, lon, out rise, out set);
            bool daytime = ok && now >= rise && now < set;
            CardHeader(c, r, daytime ? "sunset" : "sunrise", w != null ? "Sunrise and sunset" : "Sunrise and sunset (approximate)", SysOrange);
            if (!ok) { CardText(c, "No sunrise or sunset today", bodyFont, Secondary, r.Left + 18, r.Top + 36 * s, r.Width - 36, 20 * s); return; }
            float half = (r.Width - 36) / 2f, x = r.Left + 18;
            CardText(c, rise.ToString("t"), bigFont, IslandTheme.Ink, x, r.Top + 27 * s, half, 32 * s);
            CardText(c, set.ToString("t"), bigFont, IslandTheme.Ink, x + half, r.Top + 27 * s, half, 32 * s, StringAlignment.Far);
            Bar(c, x, r.Top + 64 * s, r.Width - 36, 5 * s, (now - rise).TotalSeconds / (set - rise).TotalSeconds, SysYellow);
            TimeSpan len = set - rise;
            CardText(c, "Sunrise", nameFont, Secondary, x, r.Top + 71 * s, 70 * s, 17 * s);
            CardText(c, (int)len.TotalHours + " h " + len.Minutes + " min of daylight", nameFont, Secondary, x + 70 * s, r.Top + 71 * s, r.Width - 36 - 140 * s, 17 * s, StringAlignment.Center);
            CardText(c, "Sunset", nameFont, Secondary, r.Right - 18 - 70 * s, r.Top + 71 * s, 70 * s, 17 * s, StringAlignment.Far);
        }

        void DrawMoonCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            double age = SkyMaths.MoonAge(DateTime.UtcNow), phase = age / SkyMaths.Month;
            CardHeader(c, r, "moon", "Moon", SysIndigo);
            float d = 54 * s, x = r.Left + 20, y = r.Top + 30 * s, rad = d / 2f, cx = x + rad, cy = y + rad;
            using (var dark = new SolidBrush(c.Fade(IslandTheme.InkA(52)))) c.G.FillEllipse(dark, x, y, d, d);
            // Lit part: the limb on one side, the terminator (a half ellipse) on the other.
            var pts = new List<PointF>();
            double k = Math.Cos(2 * Math.PI * phase), side = phase < 0.5 ? 1 : -1;
            for (int i = 0; i <= 32; i++) { double a = Math.PI * i / 32 - Math.PI / 2; pts.Add(new PointF(cx + (float)(side * rad * Math.Cos(a)), cy + (float)(rad * Math.Sin(a)))); }
            for (int i = 32; i >= 0; i--) { double a = Math.PI * i / 32 - Math.PI / 2; pts.Add(new PointF(cx + (float)(side * k * rad * Math.Cos(a)), cy + (float)(rad * Math.Sin(a)))); }
            using (var lit = new SolidBrush(c.Fade(Color.FromArgb(235, 232, 218)))) c.G.FillPolygon(lit, pts.ToArray());
            float tx = x + d + 14, tw = r.Right - 18 - tx;
            CardText(c, SkyMaths.MoonName(phase), boldFont, IslandTheme.Ink, tx, y + 2 * s, tw, 18 * s);
            CardText(c, (int)Math.Round((1 - k) * 50) + "% lit", nameFont, Secondary, tx, y + 20 * s, tw, 17 * s);
            double toFull = (SkyMaths.Month / 2 - age + SkyMaths.Month) % SkyMaths.Month;
            CardText(c, toFull < 1 || toFull > SkyMaths.Month - 1 ? "Full moon now" : "Full moon in " + (int)Math.Round(toFull) + " days", nameFont, Secondary, tx, y + 37 * s, tw, 17 * s);
        }

        void DrawScreenTimeCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            ScreenPeriod day = ScreenUse.Read(false);
            CardHeader(c, r, "hourglass", "Screen Time", SysIndigo);
            CardText(c, ScreenUse.Span(day.Total) + " today", boldFont, IslandTheme.Ink, r.Right - 18 - 120 * s, r.Top + 6 * s, 120 * s, 18 * s, StringAlignment.Far);
            if (day.Apps.Count == 0) { CardText(c, "Counting app use…", bodyFont, Secondary, r.Left + 18, r.Top + 40 * s, r.Width - 36, 20 * s); return; }
            float y = r.Top + 29 * s, icon = 16 * s, nameX = r.Left + 18 + icon + 8 * s, nameW = r.Width * 0.42f, timeW = 56 * s;
            float bx = nameX + nameW + 8 * s, bw = r.Right - 18 - timeW - 8 * s - bx;
            for (int i = 0; i < Math.Min(3, day.Apps.Count); i++, y += 20 * s)
            {
                ScreenApp app = day.Apps[i];
                DrawAppIcon(c.G, app, new RectangleF(r.Left + 18, y + (19 * s - icon) / 2, icon, icon), c.Alpha);
                string name = Typography.Safe(app.Name);
                CardText(c, name, Typography.FontFor(bodyFont, name), IslandTheme.Ink, nameX, y, nameW, 19 * s);
                Bar(c, bx, y + 7 * s, bw, 5 * s, (double)app.Seconds / Math.Max(1, day.Apps[0].Seconds), SysIndigo);
                CardText(c, ScreenUse.Span(app.Seconds), nameFont, Secondary, r.Right - 18 - timeW, y, timeW, 19 * s, StringAlignment.Far);
            }
        }

        // The app's icon, or its initial in a rounded tile while there is none.
        internal static void DrawAppIcon(Graphics g, ScreenApp app, RectangleF r, int alpha)
        {
            Bitmap icon = ScreenUse.Icon(app.Key);
            if (icon != null)
            {
                var state = g.Save();
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                using (var ia = new ImageAttributes())
                {
                    ia.SetColorMatrix(new ColorMatrix { Matrix33 = alpha / 255f });
                    g.DrawImage(icon, Rectangle.Round(r), 0, 0, icon.Width, icon.Height, GraphicsUnit.Pixel, ia);
                }
                g.Restore(state);
                return;
            }
            using (var p = Layered.RoundedRect(r, r.Width * 0.28f))
            using (var b = new SolidBrush(Color.FromArgb(120 * alpha / 255, SysIndigo)))
                g.FillPath(b, p);
            if (tinyFont == null) tinyFont = Typography.Text(7.5f, Weight.Medium);
            string letter = Typography.Safe(app.Name.Length > 0 ? app.Name.Substring(0, 1).ToUpper() : "?");
            using (var b = new SolidBrush(Color.FromArgb(alpha, IslandTheme.Ink)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawStringAA(letter, Typography.FontFor(tinyFont, letter), b, RectangleF.Inflate(r, 3, 3), sf);
        }

        void DrawPhotoCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale;
            WallpaperThumb.Want();
            Bitmap bmp = WallpaperThumb.Image;
            var box = new RectangleF(r.Left + 12, r.Top + 2 * s, r.Width - 24, r.Height - 4 * s);
            if (bmp == null) { CardHeader(c, r, "photo", "Wallpaper", SysTeal); CardText(c, "No wallpaper picture", bodyFont, Secondary, r.Left + 18, r.Top + 36 * s, r.Width - 36, 20 * s); return; }
            var state = c.G.Save();
            using (GraphicsPath p = Continuous(box, 14f)) c.G.SetClip(p, CombineMode.Intersect);
            // Centre crop to the card's shape.
            float want = box.Width / box.Height, have = (float)bmp.Width / bmp.Height;
            float sw = have > want ? bmp.Height * want : bmp.Width, sh = have > want ? bmp.Height : bmp.Width / want;
            using (var ia = new ImageAttributes())
            {
                ia.SetColorMatrix(new ColorMatrix { Matrix33 = c.Alpha / 255f });
                c.G.DrawImage(bmp, Rectangle.Round(box), (bmp.Width - sw) / 2f, (bmp.Height - sh) / 2f, sw, sh, GraphicsUnit.Pixel, ia);
            }
            var shade = new RectangleF(box.Left, box.Bottom - 40 * s, box.Width, 40 * s);
            using (var g = new LinearGradientBrush(RectangleF.Inflate(shade, 0, 1), Color.Transparent, c.Fade(Color.FromArgb(170, 0, 0, 0)), LinearGradientMode.Vertical))
                c.G.FillRectangle(g, shade);
            c.G.Restore(state);
            IslandSharp.Stack(c.G, "photo", box.Left + 16 * s, box.Bottom - 14 * s, 0.62f * s, c.Fade(IslandTheme.Ink));
            CardText(c, DateTime.Now.ToString("dddd, d MMMM"), boldFont, IslandTheme.Ink, box.Left + 28 * s, box.Bottom - 24 * s, box.Width - 36 * s, 20 * s);
        }
    }

    // SF Symbols-style vector glyphs for the extra cards, centred on (0,0) in a 24-unit box like CcGlyphs.
    static class StackSymbols
    {
        public static void Draw(Graphics g, string name, float cx, float cy, float scale, Color c)
        {
            if (name == "moon") { CcGlyphs.Draw(g, name, cx, cy, scale, c); return; }
            if (name == "calendar") { IslandGlyphs.Draw(g, name, cx, cy, scale, c); return; }
            GraphicsState state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(scale, scale);
            using (var b = new SolidBrush(c))
            using (var p = new Pen(c, IslandTheme.GlyphStroke) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                switch (name)
                {
                    case "battery": // battery.75
                        using (var shell = Layered.RoundedRect(new RectangleF(-11, -5.5f, 19, 11), 3.2f)) g.DrawPath(p, shell);
                        using (var level = Layered.RoundedRect(new RectangleF(-8.8f, -3.3f, 11, 6.6f), 1.6f)) g.FillPath(b, level);
                        g.DrawLine(p, 10.6f, -1.6f, 10.6f, 1.6f); break;
                    case "drive": // internaldrive
                        g.DrawRectangle(p, -10, -2, 20, 10); g.DrawLines(p, new[] { new PointF(-10, -2), new PointF(-6, -8), new PointF(6, -8), new PointF(10, -2) });
                        g.FillEllipse(b, 3, 1.5f, 3.5f, 3.5f); break;
                    case "network": // network
                        g.DrawEllipse(p, -9.5f, -9.5f, 19, 19); g.DrawEllipse(p, -4.5f, -9.5f, 9, 19); g.DrawLine(p, -9.5f, 0, 9.5f, 0); break;
                    case "sunrise":
                    case "sunset":
                        g.DrawLine(p, -11, 7, 11, 7); g.DrawArc(p, -5.5f, 1.5f, 11, 11, 180, 180);
                        g.DrawLine(p, -10, 2, -8, 3); g.DrawLine(p, 10, 2, 8, 3);
                        g.DrawLine(p, 0, -10, 0, -3);
                        float tip = name == "sunrise" ? -10 : -3, wing = name == "sunrise" ? -7 : -6;
                        g.DrawLines(p, new[] { new PointF(-3, wing), new PointF(0, tip), new PointF(3, wing) }); break;
                    case "clockface": // clock
                        g.DrawEllipse(p, -9.5f, -9.5f, 19, 19); g.DrawLines(p, new[] { new PointF(0, -5.5f), new PointF(0, 0), new PointF(4, 2.5f) }); break;
                    case "hourglass":
                        g.DrawLine(p, -6, -10, 6, -10); g.DrawLine(p, -6, 10, 6, 10);
                        g.DrawLines(p, new[] { new PointF(-5, -10), new PointF(-5, -6), new PointF(5, 6), new PointF(5, 10) });
                        g.DrawLines(p, new[] { new PointF(5, -10), new PointF(5, -6), new PointF(-5, 6), new PointF(-5, 10) }); break;
                    case "note": // note.text
                        using (var page = Layered.RoundedRect(new RectangleF(-8.5f, -10, 17, 20), 3.5f)) g.DrawPath(p, page);
                        for (int i = 0; i < 3; i++) g.DrawLine(p, -5, -4.5f + i * 4.5f, i == 2 ? 1 : 5, -4.5f + i * 4.5f); break;
                    case "converter": // arrow.left.arrow.right
                        g.DrawLine(p, -9, -4.5f, 9, -4.5f); g.DrawLines(p, new[] { new PointF(5, -8.5f), new PointF(9, -4.5f), new PointF(5, -0.5f) });
                        g.DrawLine(p, 9, 4.5f, -9, 4.5f); g.DrawLines(p, new[] { new PointF(-5, 0.5f), new PointF(-9, 4.5f), new PointF(-5, 8.5f) }); break;
                    case "music": // music.note
                        g.FillEllipse(b, -8, 3, 9, 7); g.DrawLine(p, 0, 6.5f, 0, -9); g.DrawBezier(p, 0, -9, 2, -5, 8, -5, 7, 0); break;
                    case "quote": // quote.opening
                        for (int i = 0; i < 2; i++) { float x = -9 + i * 10; g.FillEllipse(b, x, -1, 7.5f, 7.5f); g.DrawBezier(p, x + 1, 2, x + 1, -3, x + 3, -5, x + 6, -6); } break;
                    case "book": // book
                        g.DrawLines(p, new[] { new PointF(0, -6), new PointF(-4, -8.5f), new PointF(-10.5f, -7.5f), new PointF(-10.5f, 7), new PointF(-4, 6), new PointF(0, 8.5f), new PointF(4, 6), new PointF(10.5f, 7), new PointF(10.5f, -7.5f), new PointF(4, -8.5f), new PointF(0, -6), new PointF(0, 8.5f) }); break;
                    case "bulb": // lightbulb
                        g.DrawArc(p, -7, -10, 14, 14, 130, 280); g.DrawLines(p, new[] { new PointF(-4.5f, 2.5f), new PointF(-3, 6), new PointF(3, 6), new PointF(4.5f, 2.5f) }); g.DrawLine(p, -2.5f, 9.5f, 2.5f, 9.5f); break;
                    case "search": // magnifyingglass
                        using (var lens = new Pen(c, 2.2f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                        { g.DrawEllipse(lens, -9, -9, 13, 13); g.DrawLine(lens, 2.4f, 2.4f, 8.5f, 8.5f); }
                        break;
                    case "sparkles":
                        foreach (float[] k in new[] { new[] { -2.5f, 1.5f, 9f }, new[] { 6.5f, -6f, 4.5f } })
                        {
                            float x = k[0], y = k[1], r = k[2], n = r * 0.22f;
                            g.FillClosedCurve(b, new[] { new PointF(x, y - r), new PointF(x + n, y - n), new PointF(x + r, y), new PointF(x + n, y + n), new PointF(x, y + r), new PointF(x - n, y + n), new PointF(x - r, y), new PointF(x - n, y - n) }, System.Drawing.Drawing2D.FillMode.Winding, 0.15f);
                        }
                        break;
                    case "photo":
                        using (var frame = Layered.RoundedRect(new RectangleF(-10.5f, -8.5f, 21, 17), 3.5f)) g.DrawPath(p, frame);
                        g.FillEllipse(b, -6.5f, -5, 4.5f, 4.5f);
                        g.FillPolygon(b, new[] { new PointF(-9, 7.5f), new PointF(-3, 1), new PointF(0, 4), new PointF(4, -1), new PointF(9.5f, 5), new PointF(9.5f, 7.5f) }); break;
                }
            g.Restore(state);
        }
    }

    sealed class DriveRow
    {
        public string Name, Free;
        public int Percent;
    }

    // Fixed drives, system drive first; read on a worker (a busy disk can take seconds) at most every 30 s.
    static class DriveInfoCache
    {
        public static volatile DriveRow[] Rows = new DriveRow[0];
        static long next;
        static int busy;

        public static void Want()
        {
            if (DateTime.UtcNow.Ticks < Interlocked.Read(ref next) || Interlocked.Exchange(ref busy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string root = Path.GetPathRoot(Environment.SystemDirectory);
                    var rows = new List<DriveRow>();
                    foreach (DriveInfo d in DriveInfo.GetDrives())
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0) continue;
                        double free = d.AvailableFreeSpace / 1073741824.0;
                        var row = new DriveRow { Name = d.Name.TrimEnd('\\'), Free = free >= 1024 ? (free / 1024).ToString("0.0") + " TB" : free < 1 ? (free * 1024).ToString("0") + " MB" : free.ToString("0") + " GB", Percent = (int)Math.Round(100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize) };
                        if (string.Equals(d.Name, root, StringComparison.OrdinalIgnoreCase)) rows.Insert(0, row); else rows.Add(row);
                    }
                    Rows = rows.ToArray();
                }
                catch (Exception ex) { Program.Log("Island storage card: " + ex.Message); }
                finally { Interlocked.Exchange(ref next, DateTime.UtcNow.AddSeconds(30).Ticks); Interlocked.Exchange(ref busy, 0); }
            });
        }
    }

    // A small copy of the desktop wallpaper, decoded on a worker and refreshed when the picture changes.
    static class WallpaperThumb
    {
        public static volatile Bitmap Image;
        static string loaded;
        static long next;
        static int busy;

        public static void Want()
        {
            if (DateTime.UtcNow.Ticks < Interlocked.Read(ref next) || Interlocked.Exchange(ref busy, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string path = SetSys.GetWallpaper();
                    if (path.Length == 0 || !File.Exists(path)) { Image = null; loaded = null; return; }
                    string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
                    if (key == loaded) return;
                    Image = Thumbs.Load(path, 900, int.MaxValue); // the old one is left to the collector: the UI thread may be drawing it
                    loaded = key;
                }
                catch (Exception ex) { Program.Log("Island wallpaper card: " + ex.Message); }
                finally { Interlocked.Exchange(ref next, DateTime.UtcNow.AddSeconds(30).Ticks); Interlocked.Exchange(ref busy, 0); }
            });
        }
    }

    static class SkyMaths
    {
        public const double Month = 29.530588853;

        public static double MoonAge(DateTime utc)
        {
            double days = (utc - new DateTime(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc)).TotalDays;
            return (days % Month + Month) % Month;
        }

        public static string MoonName(double phase)
        {
            string[] n = { "New moon", "Waxing crescent", "First quarter", "Waxing gibbous", "Full moon", "Waning gibbous", "Last quarter", "Waning crescent" };
            return n[(int)Math.Floor(phase * 8 + 0.5) % 8];
        }

        // NOAA's sunrise equation (about a minute's accuracy). False inside polar day or night.
        public static bool SunTimes(DateTime date, double lat, double lon, out DateTime rise, out DateTime set)
        {
            const double Rad = Math.PI / 180;
            rise = set = date;
            double g = 2 * Math.PI / 365 * (date.DayOfYear - 1);
            double eq = 229.18 * (0.000075 + 0.001868 * Math.Cos(g) - 0.032077 * Math.Sin(g) - 0.014615 * Math.Cos(2 * g) - 0.040849 * Math.Sin(2 * g));
            double dec = 0.006918 - 0.399912 * Math.Cos(g) + 0.070257 * Math.Sin(g) - 0.006758 * Math.Cos(2 * g) + 0.000907 * Math.Sin(2 * g) - 0.002697 * Math.Cos(3 * g) + 0.00148 * Math.Sin(3 * g);
            double h = Math.Cos(90.833 * Rad) / (Math.Cos(lat * Rad) * Math.Cos(dec)) - Math.Tan(lat * Rad) * Math.Tan(dec);
            if (h < -1 || h > 1) return false;
            double ha = Math.Acos(h) / Rad;
            DateTime midnight = new DateTime(date.Year, date.Month, date.Day, 0, 0, 0, DateTimeKind.Utc);
            rise = midnight.AddMinutes(720 - 4 * (lon + ha) - eq).ToLocalTime();
            set = midnight.AddMinutes(720 - 4 * (lon - ha) - eq).ToLocalTime();
            return true;
        }
    }
}
