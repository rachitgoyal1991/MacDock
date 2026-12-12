// Test hook ("icons" in scratch\island.trigger): every island symbol at 100% and 125% layout sizes and enlarged, on one
// sheet, to judge shapes, weight and centring.

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace MacDock
{
    sealed partial class IslandForm
    {
        void SaveIconSheet(string file)
        {
            string[] a = { "play", "pause", "forward", "backward", "stop", "xmark", "timer", "stopwatch", "target", "cup", "download", "copy", "bolt", "calendar", "video" };
            string[] b = { "battery", "drive", "network", "sunrise", "sunset", "hourglass", "note", "converter", "music", "quote", "book", "bulb", "photo", "moon" };
            string[] t = { "note", "calc", "shot", "area", "display", "window", "rec", "stop" };
            string[] h = { "mic", "mic.slash", "video", "phone.down", "window", "arrow.down", "checkmark", "headphones", "mouse", "keyboard", "iphone", "laptop" };
            string[] tabs = { "Alerts", "Clipboard", "Focus", "Files", "Apps" };
            string[][] rows = { a, b, t, h, tabs };
            const int cell = 80;
            using (var sheet = new Bitmap(15 * cell, rows.Length * cell * 3 / 2))
            using (Graphics g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.Black);
                g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                for (int row = 0; row < rows.Length; row++)
                    for (int i = 0; i < rows[row].Length; i++)
                    {
                        string n = rows[row][i];
                        float x = i * cell + cell / 2f, y = row * cell * 1.5f;
                        float[] sizes = { 2.2f, 0.9f, 0.72f };
                        float[] at = { 34, 78, 100 };
                        for (int s = 0; s < 3; s++)
                        {
                            float cy = y + at[s];
                            if (row == 0) IslandGlyphs.Draw(g, n, x, cy, sizes[s], IslandTheme.Ink);
                            else if (row == 1) StackSymbols.Draw(g, n, x, cy, sizes[s], IslandTheme.Ink);
                            else if (row == 2) DrawToolGlyph(g, n, x, cy, sizes[s], IslandTheme.Ink);
                            else if (row == 3) HubArt.Draw(g, n, x, cy, sizes[s], IslandTheme.Ink);
                            else TabGlyph(g, n, x, cy, sizes[s], IslandTheme.Ink);
                        }
                        g.DrawStringAA(n, nameFont, Brushes.Gray, i * cell + 4, y + 108);
                    }
                sheet.Save(file, ImageFormat.Png);
            }
        }
    }
}
