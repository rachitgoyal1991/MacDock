// Times on the menu bar, the Clock panel, the island and in Siri's answers follow Windows' 12 or 24-hour setting. (The
// Weather widgets have their own choice on top of it: WeatherFeed.Clock.) The setting is read once and again when
// Windows says it changed, not on every repaint.

using System;
using System.Globalization;

namespace MacDock
{
    static class TimeText
    {
        static volatile bool h24 = Uses24(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern);
        public static bool H24 { get { return h24; } }

        internal static bool Uses24(string shortTimePattern) { return shortTimePattern.IndexOf('H') >= 0; }

        // Reads Windows' setting again; true when it changed.
        public static bool Refresh()
        {
            CultureInfo.CurrentCulture.ClearCachedData();
            bool was = h24;
            h24 = Uses24(CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern);
            return h24 != was;
        }

        // "format" is the 12-hour one, such as "ddd h:mm tt".
        public static string Of(DateTime t, string format) { return t.ToString(h24 ? To24(format) : format); }

        internal static string To24(string format) { return format.Replace(" tt", "").Replace("h", "HH"); }
    }
}
