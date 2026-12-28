// Expanded views, batch 4: Tips, quote and word, Screen Time, Sun and Moon, Connectivity, Time progress, Wallpaper,
// Shortcuts and the image tools.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class IslandForm
    {
        // Wrapped text in a rounded box.
        static void SheetText(IslandSheet s, Graphics g, RectangleF r, string text, Font font, Color color)
        {
            string t = Typography.Safe(text);
            using (var b = new SolidBrush(color))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisWord })
                g.DrawStringAA(t, Typography.FontFor(font, t), b, r, sf);
        }

        // Tips, the daily quote and the word of the day: step through the offline list and copy.
        internal sealed class ListsView : SheetView
        {
            readonly int kind;      // 0 tips, 1 quote, 2 word
            int at = DateTime.Now.DayOfYear;
            bool copied;
            public ListsView(int kind) { this.kind = kind; if (kind == 0) at += tipSkip; }

            string[] Items { get { return kind == 0 ? OfflineLists.Tips : kind == 1 ? OfflineLists.Quotes : OfflineLists.Words; } }
            public override string Title { get { return kind == 0 ? "Tips" : kind == 1 ? "Quotes" : "Words"; } }
            public override string Symbol { get { return kind == 0 ? "bulb" : kind == 1 ? "quote" : "book"; } }
            public override Color Tint { get { return kind == 0 ? SysYellow : kind == 1 ? SysIndigo : SysTeal; } }

            int Index { get { return ((at % Items.Length) + Items.Length) % Items.Length; } }
            void Go(int d) { at += d; copied = false; S.Changed(); }
            public override bool Key(Keys key)
            {
                if (key == Keys.Left) { Go(-1); return true; }
                if (key == Keys.Right) { Go(1); return true; }
                return false;
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 8 * s;
                string[] x = Items[Index].Split('|');
                var card = new RectangleF(left, y, w, p.Height - 110 * s);
                S.Round(g, card, 18 * s, S.Fill(a));
                SheetText(S, g, new RectangleF(left + 20, y + 20 * s, w - 40, card.Height * 0.4f), x[0], S.TitleFont, S.White(a));
                SheetText(S, g, new RectangleF(left + 20, y + card.Height * 0.48f, w - 40, card.Height * 0.3f), x[1], S.Row, kind == 1 ? S.Gray(a) : S.White(a));
                if (x.Length > 2) S.Say(g, x[2], S.Caption, S.Gray(a), new RectangleF(left, y + card.Height * 0.82f, w, 20 * s), StringAlignment.Center);
                y = card.Bottom + 8 * s;
                S.Say(g, (Index + 1) + " of " + Items.Length, S.Caption, S.Faint(a), new RectangleF(left, y, w, 18 * s), StringAlignment.Center);
                y += 26 * s;
                float bw = (w - 16) / 3;
                S.Button(g, new RectangleF(left, y, bw, 32 * s), "Previous", Tint, a, () => Go(-1));
                S.Button(g, new RectangleF(left + bw + 8, y, bw, 32 * s), copied ? "Copied" : "Copy", Tint, a, () =>
                {
                    try { Clipboard.SetText(string.Join(" - ", Items[Index].Split('|'))); copied = true; } catch (Exception e) { Program.Log("Island copy: " + e.Message); }
                    S.Changed();
                });
                S.Button(g, new RectangleF(left + 2 * (bw + 8), y, bw, 32 * s), "Next", Tint, a, () => Go(1));
            }
        }

        internal sealed class ScreenTimeView : SheetView
        {
            static bool week;       // the toggle is remembered while MacDock runs
            public static void ShowWeek(bool on) { week = on; }
            public override string Title { get { return "Screen Time"; } }
            public override string Symbol { get { return "hourglass"; } }
            public override Color Tint { get { return SysIndigo; } }
            public override int RefreshMs { get { return 2000; } }

            void Pick(bool w) { if (week == w) return; week = w; S.ScrollTop(); S.Changed(); }
            public override bool Key(Keys key)
            {
                if (key != Keys.Left && key != Keys.Right) return false;
                Pick(key == Keys.Right);
                return true;
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 2 * s;
                ScreenPeriod d = ScreenUse.Read(week);

                var track = new RectangleF(left, y, w, 28 * s);
                S.Round(g, track, track.Height / 2, IslandSheet.A(IslandTheme.PillFill, a));
                for (int i = 0; i < 2; i++)
                {
                    bool w7 = i == 1;
                    var half = new RectangleF(left + i * w / 2 + 2, y + 2, w / 2 - 4, track.Height - 4);
                    if (week == w7) S.Round(g, half, half.Height / 2, IslandSheet.A(IslandTheme.PillActive, a));
                    S.Say(g, w7 ? "Week" : "Day", S.Row, week == w7 ? S.White(a) : S.Gray(a), half, StringAlignment.Center);
                    S.AddHit(Rectangle.Round(half), () => Pick(w7));
                }
                y = track.Bottom + 6 * s;

                S.Say(g, ScreenUse.Span(d.Total), S.Huge, S.White(a), new RectangleF(left, y, w, 50 * s), StringAlignment.Center);
                string note = !ScreenUse.Enabled ? "Screen Time is off in Settings"
                    : week ? "last 7 days  ·  daily average " + ScreenUse.Span(d.Total / Math.Max(1, d.Days)) : "active time today";
                S.Say(g, note, S.Caption, S.Gray(a), new RectangleF(left, y + 50 * s, w, 18 * s), StringAlignment.Center);
                y += 76 * s;

                var chart = new RectangleF(left, y, w, 112 * s);
                Chart(g, chart, d, a);
                y = chart.Bottom + 8 * s;

                var area = new RectangleF(left, y, w, p.Bottom - 10 * s - y);
                var state = g.Save();
                g.SetClip(area, CombineMode.Intersect);
                float at = y - S.Scroll;
                foreach (ScreenApp app in d.Apps)
                {
                    var r = new RectangleF(left, at, w, 42 * s);
                    at += 46 * s;
                    if (r.Bottom < area.Top || r.Top > area.Bottom) continue;
                    S.Round(g, r, 14 * s, S.Fill(a));
                    float icon = 26 * s, x = r.Left + 10 * s + icon + 10 * s, tw = r.Right - 12 * s - x;
                    DrawAppIcon(g, app, new RectangleF(r.Left + 10 * s, r.Top + (r.Height - icon) / 2, icon, icon), a);
                    S.Say(g, app.Name, S.Row, S.White(a), new RectangleF(x, r.Top + 5 * s, tw - 84 * s, 20 * s));
                    S.Say(g, ScreenUse.Span(app.Seconds), S.Caption, S.Gray(a), new RectangleF(x + tw - 84 * s, r.Top + 5 * s, 84 * s, 20 * s), StringAlignment.Far);
                    S.Slider(g, new RectangleF(x, r.Top + 29 * s, tw, 5 * s), (float)app.Seconds / Math.Max(1, d.Apps[0].Seconds), IslandSheet.A(SysIndigo, a), a, null);
                }
                if (d.Apps.Count == 0) S.Say(g, ScreenUse.Enabled ? "Counting app use…" : "Nothing counted", S.Caption, S.Faint(a), new RectangleF(left, y + 10 * s, w, 22 * s), StringAlignment.Center);
                S.ScrollLimit(d.Apps.Count * 46 * s - 4 * s - area.Height);
                g.Restore(state);
            }

            // Active time per hour of today, or per day of the last week.
            void Chart(Graphics g, RectangleF box, ScreenPeriod d, int a)
            {
                float s = S.Ds, x = box.Left + 12 * s, w = box.Width - 24 * s, top = box.Top + 24 * s, bottom = box.Bottom - 22 * s;
                S.Round(g, box, 14 * s, S.Fill(a));
                int n = d.Bars.Length, max = 0;
                foreach (int v in d.Bars) max = Math.Max(max, v);
                S.Say(g, week ? "Per day" : "Per hour", S.Caption, S.Gray(a), new RectangleF(x, box.Top + 3 * s, w, 18 * s));
                if (max > 0) S.Say(g, "peak " + ScreenUse.Span(max), S.Caption, S.Gray(a), new RectangleF(x, box.Top + 3 * s, w, 18 * s), StringAlignment.Far);
                float slot = w / n, bar = Math.Min(slot * 0.66f, 26 * s);
                for (int i = 0; i < n; i++)
                {
                    float cx = x + slot * i + slot / 2;
                    float h = max == 0 || d.Bars[i] == 0 ? 3 * s : Math.Max(3 * s, (bottom - top) * d.Bars[i] / max);
                    S.Round(g, new RectangleF(cx - bar / 2, bottom - h, bar, h), Math.Min(bar, h) / 2.5f, IslandSheet.A(d.Bars[i] == 0 ? Color.FromArgb(40, 255, 255, 255) : SysIndigo, a));
                    if (week || i % 6 == 0)
                    {
                        string label = week ? DateTime.Today.AddDays(i - 6).ToString("ddd") : TimeText.Of(DateTime.Today.AddHours(i), "h tt");
                        var at = week ? new RectangleF(cx - slot / 2, bottom + 2 * s, slot, 16 * s) : new RectangleF(cx - bar / 2, bottom + 2 * s, slot * 6, 16 * s);
                        S.Say(g, label, S.Small, S.Gray(a), at, week ? StringAlignment.Center : StringAlignment.Near);
                    }
                }
            }
        }

        internal sealed class SkyView : SheetView
        {
            readonly bool moon;
            public SkyView(bool moon) { this.moon = moon; }
            public override string Title { get { return moon ? "Moon" : "Sunrise and sunset"; } }
            public override string Symbol { get { return moon ? "moon" : "sunrise"; } }
            public override Color Tint { get { return moon ? SysIndigo : SysOrange; } }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                if (moon)
                {
                    double age = SkyMaths.MoonAge(DateTime.UtcNow), phase = age / SkyMaths.Month, k = Math.Cos(2 * Math.PI * phase);
                    SheetText(S, g, new RectangleF(left, y, w, 40 * s), SkyMaths.MoonName(phase), S.TitleFont, S.White(a));
                    S.Say(g, (int)Math.Round((1 - k) * 50) + "% lit  ·  " + age.ToString("0") + " days old", S.Caption, S.Gray(a), new RectangleF(left, y + 40 * s, w, 20 * s), StringAlignment.Center);
                    y += 74 * s;
                    // the next four principal phases, then the coming week
                    string[] names = { "New moon", "First quarter", "Full moon", "Last quarter" };
                    var next = new List<KeyValuePair<double, string>>();
                    for (int i = 0; i < 4; i++) next.Add(new KeyValuePair<double, string>((SkyMaths.Month * i / 4 - age + SkyMaths.Month) % SkyMaths.Month, names[i]));
                    next.Sort((x, z) => x.Key.CompareTo(z.Key));
                    foreach (var n in next) { SheetRow(S, g, new RectangleF(left, y, w, 30 * s), n.Value, DateTime.Now.AddDays(n.Key).ToString("ddd, d MMM"), a, null); y += 33 * s; }
                    y += 8 * s;
                    for (int d = 1; d <= 6 && y + 26 * s < p.Bottom; d++, y += 29 * s)
                    {
                        double ph = SkyMaths.MoonAge(DateTime.UtcNow.AddDays(d)) / SkyMaths.Month;
                        SheetRow(S, g, new RectangleF(left, y, w, 26 * s), DateTime.Today.AddDays(d).ToString("dddd"), SkyMaths.MoonName(ph), a, null);
                    }
                    return;
                }
                Weather x2 = WeatherFeed.Current;
                double lat = x2 != null ? x2.Lat : 28, lon = x2 != null ? x2.Lon : TimeZoneInfo.Local.BaseUtcOffset.TotalHours * 15;
                S.Say(g, x2 != null ? "For " + x2.City : "Approximate, from your time zone", S.Caption, S.Gray(a), new RectangleF(left, y, w, 20 * s), StringAlignment.Center);
                y += 28 * s;
                for (int d = 0; d < 9 && y + 38 * s < p.Bottom; d++, y += 41 * s)
                {
                    DateTime day = DateTime.Today.AddDays(d), rise, set;
                    if (!SkyMaths.SunTimes(day, lat, lon, out rise, out set)) continue;
                    TimeSpan len = set - rise;
                    var r = new RectangleF(left, y, w, 38 * s);
                    S.Round(g, r, 10 * s, S.Fill(a));
                    S.Say(g, d == 0 ? "Today" : day.ToString("ddd d MMM"), S.Row, S.White(a), new RectangleF(r.Left + 12, r.Top, w * 0.3f, r.Height));
                    S.Say(g, rise.ToString("t") + "  –  " + set.ToString("t"), S.Row, IslandSheet.A(SysOrange, a), new RectangleF(r.Left + w * 0.27f, r.Top, w * 0.54f, r.Height), StringAlignment.Center);
                    S.Say(g, (int)len.TotalHours + " h " + len.Minutes + " m", S.Caption, S.Gray(a), new RectangleF(r.Left, r.Top, w - 12, r.Height), StringAlignment.Far);
                }
            }
        }

        internal sealed class ConnectivityView : SheetView
        {
            volatile string[][] rows;
            DateTime read;
            public override string Title { get { return "Connectivity"; } }
            public override string Symbol { get { return "network"; } }
            public override Color Tint { get { return SysBlue; } }
            public override int RefreshMs { get { return 1000; } }

            void Read()
            {
                if ((DateTime.UtcNow - read).TotalSeconds < 5) return;
                read = DateTime.UtcNow;
                Task.Run(() =>
                {
                    try
                    {
                        var l = new List<string[]>();
                        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                        {
                            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                            string ip = null;
                            foreach (var u in ni.GetIPProperties().UnicastAddresses) if (u.Address.AddressFamily == AddressFamily.InterNetwork) { ip = u.Address.ToString(); break; }
                            if (ip == null) continue;
                            l.Add(new[] { ni.Name, ip + (ni.Speed > 0 ? "  ·  " + ni.Speed / 1000000 + " Mbps" : "") });
                        }
                        rows = l.ToArray();
                    }
                    catch (Exception e) { Program.Log("Island connectivity: " + e.Message); rows = new string[0][]; }
                });
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                Read();
                GlanceSampler.Want();
                GlanceData d = GlanceSampler.Data;
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s, half = (w - 10) / 2;
                string[] head = { "↓ " + Rate(d.Down), "↑ " + Rate(d.Up) };
                for (int i = 0; i < 2; i++)
                {
                    var r = new RectangleF(left + i * (half + 10), y, half, 54 * s);
                    S.Round(g, r, 14 * s, S.Fill(a));
                    S.Say(g, head[i], S.TitleFont, IslandSheet.A(i == 0 ? SysGreen : SysOrange, a), r, StringAlignment.Center);
                }
                y += 66 * s;
                S.Say(g, "CONNECTIONS", S.Small, S.Gray(a), new RectangleF(left + 4, y, w, 18 * s)); y += 20 * s;
                string[][] list = rows;
                if (list == null || list.Length == 0) { S.Say(g, list == null ? "Reading…" : "Not connected", S.Caption, S.Faint(a), new RectangleF(left + 4, y, w, 22 * s)); y += 28 * s; }
                else for (int i = 0; i < Math.Min(4, list.Length); i++, y += 35 * s) SheetRow(S, g, new RectangleF(left, y, w, 32 * s), list[i][0], list[i][1], a, null);
                y += 6 * s;
                foreach (BtBattery b in d.Bt) { if (y > p.Bottom - 90 * s) break; SheetRow(S, g, new RectangleF(left, y, w, 28 * s), b.Name, b.Percent + "%", a, null); y += 31 * s; }
                S.Button(g, new RectangleF(left, p.Bottom - 40 * s, half, 30 * s), "Wi-Fi settings", SysBlue, a, () => SheetOpen(S, "ms-settings:network-wifi"));
                S.Button(g, new RectangleF(left + half + 10, p.Bottom - 40 * s, half, 30 * s), "Bluetooth settings", SysBlue, a, () => SheetOpen(S, "ms-settings:bluetooth"));
            }
        }

        internal sealed class ProgressView : SheetView
        {
            public override string Title { get { return "Time progress"; } }
            public override string Symbol { get { return "hourglass"; } }
            public override Color Tint { get { return SysOrange; } }
            public override int RefreshMs { get { return 1000; } }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                DateTime now = DateTime.Now, today = now.Date;
                int first = (int)System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
                DateTime week = today.AddDays(-(((int)now.DayOfWeek - first + 7) % 7)), month = new DateTime(now.Year, now.Month, 1), year = new DateTime(now.Year, 1, 1);
                DateTime quarter = new DateTime(now.Year, (now.Month - 1) / 3 * 3 + 1, 1);
                var spans = new[]
                {
                    Tuple.Create("Today", today, today.AddDays(1), SysOrange), Tuple.Create("This week", week, week.AddDays(7), SysGreen),
                    Tuple.Create(now.ToString("MMMM"), month, month.AddMonths(1), SysPink), Tuple.Create("This quarter", quarter, quarter.AddMonths(3), SysTeal),
                    Tuple.Create(now.Year.ToString(), year, year.AddYears(1), SysBlue),
                };
                foreach (var x in spans)
                {
                    double f = (now - x.Item2).TotalSeconds / (x.Item3 - x.Item2).TotalSeconds;
                    TimeSpan left_ = x.Item3 - now;
                    var r = new RectangleF(left, y, w, 66 * s);
                    S.Round(g, r, 14 * s, S.Fill(a));
                    S.Say(g, x.Item1, S.Row, S.White(a), new RectangleF(r.Left + 12, y + 6 * s, w / 2, 20 * s));
                    S.Say(g, (f * 100).ToString("0.0") + "%", S.Row, IslandSheet.A(x.Item4, a), new RectangleF(r.Left, y + 6 * s, w - 12, 20 * s), StringAlignment.Far);
                    S.Slider(g, new RectangleF(r.Left + 12, y + 34 * s, w - 24, 7 * s), (float)f, IslandSheet.A(x.Item4, a), a, null);
                    S.Say(g, left_.TotalDays >= 1 ? (int)left_.TotalDays + " days left" : left_.Hours + " h " + left_.Minutes + " min left", S.Caption, S.Gray(a), new RectangleF(r.Left + 12, y + 45 * s, w - 24, 17 * s));
                    y += 74 * s;
                }
            }
        }

        internal sealed class WallpaperView : SheetView
        {
            public override string Title { get { return "Wallpaper"; } }
            public override string Symbol { get { return "photo"; } }
            public override Color Tint { get { return SysTeal; } }
            public override int RefreshMs { get { return 1000; } }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                WallpaperThumb.Want();
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36;
                var box = new RectangleF(left, p.Top + 4 * s, w, p.Height - 60 * s);
                S.Round(g, box, 16 * s, S.Fill(a));
                Bitmap bmp = WallpaperThumb.Image;
                if (bmp != null)
                {
                    float k = Math.Min(box.Width / bmp.Width, box.Height / bmp.Height);
                    var r = new RectangleF(box.Left + (box.Width - bmp.Width * k) / 2, box.Top + (box.Height - bmp.Height * k) / 2, bmp.Width * k, bmp.Height * k);
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetColorMatrix(new ColorMatrix { Matrix33 = a / 255f });
                        g.DrawImage(bmp, Rectangle.Round(r), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, ia);
                    }
                }
                else S.Say(g, "No wallpaper picture", S.Caption, S.Gray(a), box, StringAlignment.Center);
                S.Button(g, new RectangleF(left, p.Bottom - 42 * s, w, 32 * s), "Change wallpaper", SysTeal, a, () => SheetOpen(S, "ms-settings:personalization-background"));
            }
        }

        internal sealed class ShortcutsView : SheetView
        {
            public override string Title { get { return "Shortcuts"; } }
            public override string Symbol { get { return "battery"; } }
            public override Color Tint { get { return SysGreen; } }
            public override int RefreshMs { get { return 500; } }
            public override void Opened() { if (sheetOwner != null) sheetOwner.LenovoRun(null); }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                IslandForm f = sheetOwner;
                if (f == null) return;
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 6 * s;
                string[] about =
                {
                    "Stops charging around 60-80% to protect the battery",
                    "Charges faster; turns conservation off",
                    f.lvSaverLive ? "Running now" : f.lvSaverOn ? "Starts when the PC is on battery" : "Lowers background activity on battery",
                };
                for (int i = 0; i < 3; i++, y += 78 * s)
                {
                    int index = i;
                    bool usable = i == LvSaver || f.lvCharge != ChargeMode.Unknown, on = f.LenovoLit(i);
                    var r = new RectangleF(left, y, w, 70 * s);
                    S.Round(g, r, 16 * s, S.Fill(a));
                    float cx = r.Left + 34 * s, cy = r.Top + r.Height / 2;
                    S.Dot(g, IslandSheet.A(on ? (i == LvSaver ? lvYellow : lvBlue) : Color.FromArgb(46, 255, 255, 255), a), cx, cy, 40 * s);
                    Color ink = IslandSheet.A(on ? Color.FromArgb(20, 45, 80) : Color.White, a);
                    if (i == LvSaver) IslandSharp.Cc(g, "saver", cx, cy, 1.1f * s, ink); else LenovoGlyph(g, lvGlyph[i], cx, cy, 1.1f * s, ink);
                    S.Say(g, lvLabel[i] + (on ? "  ·  On" : ""), S.Row, usable ? S.White(a) : S.Gray(a), new RectangleF(r.Left + 64 * s, r.Top + 12 * s, w - 76 * s, 22 * s));
                    S.Say(g, usable ? about[i] : "Needs a Lenovo PC", S.Caption, S.Gray(a), new RectangleF(r.Left + 64 * s, r.Top + 36 * s, w - 76 * s, 20 * s));
                    if (usable) S.AddHit(Rectangle.Round(r), () => { f.LenovoClick(index); S.Changed(); });
                }
                S.Button(g, new RectangleF(left, p.Bottom - 40 * s, w, 30 * s), "Power settings", SysGreen, a, () => SheetOpen(S, "ms-settings:powersleep"));
            }
        }

        internal sealed class ImageView : SheetView
        {
            readonly bool convert;
            string done;
            float rowLeft, rowWidth;
            public ImageView(bool convert) { this.convert = convert; }
            public override string Title { get { return convert ? "Convert images" : "Reduce size"; } }
            public override string Symbol { get { return "photo"; } }
            public override Color Tint { get { return SysTeal; } }
            public override int RefreshMs { get { return 500; } }
            public override bool StaysOpen { get { return true; } } // files are dragged in from another window

            public override bool Drop(string[] files)
            {
                if (!ImageTools.AllAccepted(files)) { done = "Only images and PDFs can be dropped here"; S.Changed(); return false; }
                done = "Working on " + files.Length + (files.Length == 1 ? " file…" : " files…");
                if (convert) ImageJobs.Convert(files); else ImageJobs.Reduce(files);
                S.Changed();
                return true;
            }

            public override void Draw(Graphics g, RectangleF p, int a)
            {
                float s = S.Ds, left = p.Left + 18, w = p.Width - 36, y = p.Top + 4 * s;
                rowLeft = left; rowWidth = w;
                var zone = new RectangleF(left, y, w, 150 * s);
                using (var path = Layered.RoundedRect(zone, 18 * s))
                using (var pen = new Pen(IslandSheet.A(SysTeal, a), 1.6f * s) { DashStyle = DashStyle.Dash }) g.DrawPath(pen, path);
                IslandSharp.Stack(g, "photo", left + w / 2, y + 50 * s, 1.8f * s, IslandSheet.A(SysTeal, a));
                S.Say(g, done ?? "Drop images or PDFs here", S.Row, S.White(a), new RectangleF(left, y + 82 * s, w, 22 * s), StringAlignment.Center);
                S.Say(g, "or tap to pick files", S.Caption, S.Gray(a), new RectangleF(left, y + 106 * s, w, 20 * s), StringAlignment.Center);
                S.AddHit(Rectangle.Round(zone), () => S.CloseThen(() => ImageToolUi.Pick(convert)));
                y += 164 * s;
                if (convert)
                {
                    Option(g, ref y, "Format", ImageTools.Format.ToUpperInvariant(), () => ImageToolUi.Next(ImageTools.Formats, v => ImageTools.Format = v, ImageTools.Format), a);
                    if (ImageTools.Format == "pdf") Option(g, ref y, "PDF pages", ImageTools.A4 ? "A4" : "Same as image", () => ImageTools.A4 = !ImageTools.A4, a);
                }
                else
                {
                    int[] sizes = { 20, 50, 100, 200, 500, 1024, 2048 };
                    Option(g, ref y, "Largest file size", ImageTools.TargetKb + " KB", () => ImageToolUi.Next(sizes, v => ImageTools.TargetKb = v, ImageTools.TargetKb), a);
                    Option(g, ref y, "Exact size…", ImageTools.PixelSize == "keep" ? "Keep" : ImageTools.PixelSize, () => S.CloseThen(() => ImageToolUi.AskSize(null)), a);
                    if (ImageTools.PixelSize != "keep")
                    {
                        Option(g, ref y, "Fit to size", ImageTools.Crop ? "Crop" : "Fit", () => ImageTools.Crop = !ImageTools.Crop, a);
                        Option(g, ref y, "Keep original size", "Reset", () => ImageTools.PixelSize = "keep", a);
                    }
                }
                Option(g, ref y, "Save to", ImageTools.OutDir == null ? "Next to the original" : ImageToolUi.FolderName(ImageTools.OutDir), () => S.CloseThen(() => ImageToolUi.AskFolder(null)), a);
            }

            void Option(Graphics g, ref float y, string name, string value, Action tap, int a)
            {
                var r = new RectangleF(rowLeft, y, rowWidth, 36 * S.Ds);
                SheetRow(S, g, r, name, value, a, () => { tap(); S.Changed(); });
                y += 40 * S.Ds;
            }
        }
    }
}
