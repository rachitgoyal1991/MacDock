// Test hook "sheet": draws every pop-up at 100%, 125%, 150% and 200% Windows scaling to scratch\island-popsheet-<dpi>.png.

using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace MacDock
{
    sealed partial class IslandForm
    {
        void SavePopSheet()
        {
            if (mode != Mode.Idle) return;
            const string longText = "A very long name that has to end in an ellipsis before the value";
            var toasts = new[]
            {
                new object[] { "Home network", "Connected", "wifi", ToastAction, -1.0 },
                new object[] { "Wi-Fi", "Disconnected", "wifi.slash", ToastAction, -1.0 },
                new object[] { "WireGuard", "VPN on", "vpn", ToastAction, -1.0 },
                new object[] { "Airplane Mode", "On", "airplane", ToastAction, -1.0 },
                new object[] { "Microphone", "Muted", "mic.slash.fill", ToastAction, -1.0 },
                new object[] { "USB Input Device", "Plugged in", "usb", ToastAction, -1.0 },
                new object[] { "Screenshot", "Saved", "shot", ToastAction, -1.0 },
                new object[] { "Screen recording", "Started", "rec", ToastAction, -1.0 },
                new object[] { "Fully charged", "100%", "battery.full", ToastAction, -1.0 },
                new object[] { "English", "EN", "keyboard", ToastAction, -1.0 },
                new object[] { longText, "Artist name", "music.note", ToastAction, -1.0 },
                new object[] { "AirPods Pro", "80%", "airpods", ToastRing, -1.0 },
                new object[] { "Downloaded", "Quarterly report.pdf", "doc", 8, -1.0 },
                new object[] { "Volume", "60%", "speaker", 1, 0.6 },
                new object[] { "Brightness", "40%", "sun", 6, 0.4 },
                new object[] { "Rapid Charge", "On", "doc", ToastAction, -1.0 },
                new object[] { "Caps Lock", "On", "capslock.fill", 2, -1.0 },
                new object[] { "Do Not Disturb", "On", "moon", 7, -1.0 },
                new object[] { "Timer done", "5:00", "timer", 5, -1.0 },
                new object[] { "Team meeting", "10:30 AM", "timer", 5, -1.0 },
            };
            string text = toastText, sub = toastSub, glyph = toastGlyph, power = powerText, copy = copyText;
            int kind = toastKind, keep = hits.Count, ring = ringPct;
            double bar = toastBar;
            Mode was = mode; StorageDrive drive = popDrive; bool gone = popDriveGone;
            Color color = toastColor, powerWas = powerColor;
            try
            {
                float monitor = IslandCfg.MonitorDpi;
                foreach (int dpi in new[] { 96, 120, 144, 192 })
                {
                    IslandCfg.MonitorDpi = dpi / 96f;
                    float us = IslandCfg.Scale;
                    const int cellW = 450, cellH = 92, columns = 2;
                    int cells = toasts.Length + 6, rows = (cells + 1) / columns;
                    using (var bmp = new Bitmap((int)(cellW * columns * us), (int)(cellH * rows * us), PixelFormat.Format32bppPArgb))
                    {
                        IslandCfg.TextDpi(bmp);
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.Clear(Color.Gray);
                            g.ScaleTransform(us, us);
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                            Typography.Prepare(g);
                            for (int i = 0; i < cells; i++)
                            {
                                float w = 320, h = 48;
                                int extra = i - toasts.Length;
                                toastMoving = false; aPop.Snap(1); toastColor = IslandTheme.Ink;
                                if (extra < 0)
                                {
                                    object[] t = toasts[i];
                                    mode = Mode.Toast; toastText = (string)t[0]; toastSub = (string)t[1]; toastGlyph = (string)t[2]; toastKind = (int)t[3]; toastBar = (double)t[4];
                                    ringPct = 80; aIcon.Snap(toastKind == 1 ? 2 : toastKind == 6 ? 0.4 : 1);
                                    if (toastKind == 8) toastKind = ToastAction;
                                }
                                else if (extra == 0) { mode = Mode.Power; powerText = "Charging  " + SystemInfo.BatteryPercent + "%"; powerColor = IslandTheme.Positive; w = 280; }
                                else if (extra == 1) { mode = Mode.Copy; copyText = longText; w = 340; }
                                else if (extra < 4) { mode = Mode.Toast; toastKind = ToastDrive; popDrive = TestDrive(); popDriveGone = extra == 3; w = 420; h = 64; }
                                else if (extra == 5) { mode = Mode.Toast; toastKind = ToastShot; capShot = null; capFile = null; capLength = "0:12"; capTitle = "Screen recording"; capSub = "Saved"; w = ShotPopW; h = ShotPopH; }
                                else { mode = Mode.Notif; w = 440; h = 80; }
                                var pill = new RectangleF(i % columns * cellW + (cellW - w) / 2, i / columns * cellH + (cellH - h) / 2, w, h);
                                using (var path = Continuous(pill, Math.Min(h / 2, 34))) g.FillPath(Brushes.Black, path);
                                if (mode == Mode.Notif)
                                    using (var white = new SolidBrush(IslandTheme.Ink))
                                        DrawLargeNotification(g, pill, new NotificationInfo { App = "Mail", Title = "Weekly summary", Body = longText }, white, null, 255);
                                else DrawContent(g, pill, 255);
                            }
                        }
                        bmp.Save(Path.Combine(DemoDir, "island-popsheet-" + dpi + ".png"), ImageFormat.Png);
                    }
                }
                IslandCfg.MonitorDpi = monitor;
                Program.Log("popup sheet saved");
            }
            catch (Exception e) { Program.Log("popup sheet: " + e); }
            finally
            {
                toastText = text; toastSub = sub; toastGlyph = glyph; powerText = power; copyText = copy; toastKind = kind; toastBar = bar;
                mode = was; popDrive = drive; popDriveGone = gone; toastColor = color; powerColor = powerWas; ringPct = ring;
                if (hits.Count > keep) hits.RemoveRange(keep, hits.Count - keep);
            }
        }
    }
}
