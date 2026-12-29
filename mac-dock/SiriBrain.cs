// What Siri can do: actions on this PC first; anything else goes to the optional on-device model (SiriLocal.cs).
// Nothing typed or said is sent off this PC.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace MacDock
{
    sealed partial class IslandForm
    {
        // Runs one request. "say" and "partial" (an answer still being written) may be called later and from any thread;
        // "close" collapses Siri, then runs the action.
        void SiriRun(string input, Action<string> say, Action<Action> close, Action<string> partial, Func<bool> stopped)
        {
            string asked = (input ?? "").Trim();
            string s = Regex.Replace(asked.ToLowerInvariant().TrimEnd('.', '?', '!', ' '), @"^((hey|ok|okay)\s+)?siri[,\s]+", "");
            s = Regex.Replace(s, @"^((please|can you|could you|will you)\s+)+|\s+(please|for me)$", "").Replace("’", "'");
            s = SiriNumbers(s);
            if (s.Length == 0) return;
            int later;
            s = SiriTalk.Resolve(s, out later);
            if (later >= 0) { SiriForecast(later, say); return; }
            Match m;

            // timers
            if (Regex.IsMatch(s, @"^(cancel|stop|clear|delete) (the |my )?(\d+[\s-]\w+ )?timer$"))
            { say(timerOn ? "Timer cancelled." : "No timer is running."); TimerCancel(); return; }

            // reminders (before the timer: "remind me to check the timer in 10 minutes")
            string remind = SiriReminder(asked);
            if (remind != null)
            {
                IslandNote n = IslandNotes.Parse(remind.TrimEnd('.', '!'), DateTime.Now);
                if (n != null && n.Text.StartsWith("to ", StringComparison.OrdinalIgnoreCase)) n.Text = n.Text.Substring(3);
                if (IslandNotes.Add(n) == null) { say("What should I remind you about?"); return; }
                say("Reminder added: " + n.Text + (n.When.Length > 0 ? " (" + n.When + ")" : ""));
                return;
            }
            if (Regex.IsMatch(s, @"^(show|list|read|what are) (me )?(my |the )?reminders$"))
            {
                var open = IslandNotes.Items;
                say(open.Count == 0 ? "You have no reminders." : string.Join("\n", open.Take(8).Select(n => "• " + n.Text + (n.When.Length > 0 ? "  " + n.When : "")).ToArray()));
                return;
            }

            if (SiriAsksTimeLeft(s)) { say(SiriTimeLeft(Tm.Active, timerPaused, TimerRemain)); return; }
            int secs = SiriTimer(s);
            if (secs == 0) { say("For how long? Try \"timer 5 minutes\"."); return; }
            if (secs > 0)
            {
                TimerStartSeconds(secs);
                Wake();
                say("Timer set for " + SiriSpan(secs) + "." + (IslandCfg.TimerOn ? "" : " Timers are hidden in Settings > Island Widgets."));
                return;
            }

            // volume
            bool vol = Regex.IsMatch(s, @"\b(volume|sound)\b") && Regex.IsMatch(s, @"^(set|turn|increase|raise|decrease|lower|reduce|volume|sound|what|mute|unmute)\b");
            if (vol || Regex.IsMatch(s, @"^(mute|unmute|louder|quieter|softer)( (the )?(volume|sound|pc|computer))?$"))
            {
                float now = Audio.Volume;
                if (now < 0) { say("There is no sound output device."); return; }
                if (Regex.IsMatch(s, @"\bunmute\b|\bsound on\b")) { Audio.Muted = false; say("Sound on."); return; }
                if (Regex.IsMatch(s, @"\bmute\b|\bsound off\b")) { Audio.Muted = true; say("Muted."); return; }
                int want = SiriLevel(s, (int)Math.Round(now * 100), @"\b(up|increase|raise|louder)\b", @"\b(down|decrease|lower|reduce|quieter|softer)\b");
                if (want < 0) { say("Volume is " + (int)Math.Round(now * 100) + "%" + (Audio.Muted ? ", muted." : ".")); return; }
                Audio.SetLatest(want / 100f);
                say("Volume " + want + "%.");
                return;
            }

            // brightness
            if (Regex.IsMatch(s, @"\bbrightness\b|^(brighter|dimmer)$|^dim (the )?(screen|display)$") && Regex.IsMatch(s, @"^(set|turn|increase|raise|decrease|lower|reduce|brightness|screen|what|brighter|dimmer|dim|max)\b"))
            {
                string asks = s;
                Task.Run(() =>
                {
                    int now = Brightness.Get();
                    if (now < 0) { say("This display does not allow brightness control."); return; }
                    int want = SiriLevel(asks, now, @"\b(up|increase|raise|brighter)\b", @"\b(down|decrease|lower|reduce|dim|dimmer)\b");
                    if (want < 0) { say("Brightness is " + now + "%."); return; }
                    Brightness.SetLatest(want);
                    say("Brightness " + want + "%.");
                });
                return;
            }

            // Dark Mode
            if ((m = Regex.Match(s, @"^(?:(?<verb>turn on|turn off|enable|disable|toggle|switch to|use|switch on|switch off) )?(?:the )?(?<mode>dark|light) (?:mode|theme)(?: (?<state>on|off))?$")).Success)
            {
                string how = m.Groups["verb"].Value + " " + m.Groups["state"].Value;
                bool off = Regex.IsMatch(how, @"off|disable"), dark = how.Contains("toggle") ? !DarkMode.IsOn() : (m.Groups["mode"].Value == "dark") != off;
                Task.Run(() => DarkMode.Set(dark));
                say(dark ? "Dark Mode is on." : "Light Mode is on.");
                return;
            }

            // Do Not Disturb
            if ((m = Regex.Match(s, @"^(?:(?<verb>turn on|turn off|enable|disable|toggle|switch on|switch off|start|stop) )?(?:the )?(?:do not disturb|don't disturb|dnd|focus(?: mode)?)(?: (?<state>on|off))?(?: for (?<n>\d+) ?(?<unit>hours?|h|minutes?|mins?|m))?$")).Success)
            {
                string how = m.Groups["verb"].Value + " " + m.Groups["state"].Value;
                bool on = how.Contains("toggle") ? !DoNotDisturb.IsOn() : !Regex.IsMatch(how, @"off|disable|stop");
                int mins = 0;
                if (on && m.Groups["n"].Success) mins = Math.Min(1440, int.Parse(m.Groups["n"].Value.Substring(0, Math.Min(4, m.Groups["n"].Length))) * (m.Groups["unit"].Value[0] == 'h' ? 60 : 1));
                CcFocus.Switch(on, null, mins > 0 ? DateTime.UtcNow.AddMinutes(mins).ToLocalTime() : (DateTime?)null);
                say("Do Not Disturb is " + (on ? "on" + (mins > 0 ? " for " + SiriSpan(mins * 60) : "") : "off") + ".");
                return;
            }

            if (Regex.IsMatch(s, @"^((take|grab|capture) (a |the |my )?)?(screen ?shot|screen capture)$|^capture (the |my )?screen$"))
            { close(ScreenCapture.Screenshot); return; }

            // weather
            int ahead = SiriWeatherDay(s, DateTime.Today);
            if (ahead == -1) { SiriWeather(say); return; }
            if (ahead >= 0) { SiriForecast(ahead, say); return; }

            // time and date
            if (Regex.IsMatch(s, @"^(what time is it|what's the time|what is the time|time)$")) { say("It's " + TimeText.Of(DateTime.Now, "h:mm tt") + "."); return; }
            if (Regex.IsMatch(s, @"^(what's the date|what is the date|what day is it|date|today's date)( today)?$")) { say("Today is " + DateTime.Now.ToString("dddd, d MMMM yyyy") + "."); return; }

            // apps
            if ((m = Regex.Match(s, @"^(open|launch|start|run) (up )?(the )?(?<app>.+?)( app)?$")).Success)
            { SiriOpen(m.Groups["app"].Value, say, close); return; }

            // maths and units
            string sum = Regex.Replace(s, @"^(what's|what is|calculate|compute|how much is)\s+", "");
            sum = Regex.Replace(sum, @"\bplus\b", "+"); sum = Regex.Replace(sum, @"\bminus\b", "-");
            sum = Regex.Replace(sum, @"\b(times|multiplied by)\b", "*"); sum = Regex.Replace(sum, @"\b(divided by|over)\b", "/");
            sum = Regex.Replace(sum, @"\bpercent\b", "%");
            if (Regex.IsMatch(sum, @"\d"))
            {
                string note, answer;
                bool was = IslandCalc.NoNetwork;
                IslandCalc.NoNetwork = true;
                try { answer = IslandCalc.Evaluate(sum, out note); }
                finally { IslandCalc.NoNetwork = was; }
                if (answer != null && answer != sum) { say(answer); return; }
            }

            if (SiriEngine.Ready)
            {
                say(null); // thinking
                var earlier = SiriTalk.Turns;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string reply = SiriEngine.Ask(asked, earlier, partial, stopped);
                    if (!stopped()) say(reply);
                });
                return;
            }
            say(SiriNoModel);
        }

        internal const string SiriNoModel = "No on-device model is downloaded yet, so I can only do commands: apps, timers, reminders, volume, brightness, Dark Mode, Do Not Disturb, screenshots, weather and maths.";

        // What to be reminded of, or null. "Set a timer and remind me..." is a timer.
        internal static string SiriReminder(string asked)
        {
            Match m = Regex.Match(asked, @"\b(remind me|(add|create|set) a reminder)\b\s*(to\s+|that\s+|for\s+)?(?<what>.+)$", RegexOptions.IgnoreCase);
            return m.Success && m.Index < 20 && !Regex.IsMatch(asked.Substring(0, m.Index), @"\btimer\b", RegexOptions.IgnoreCase) ? m.Groups["what"].Value : null;
        }

        // The length of the timer asked for in seconds, 0 when it isn't said, -1 when the sentence doesn't ask for one.
        internal static int SiriTimer(string s)
        {
            if (!Regex.IsMatch(s, @"\btimer\b")) return -1;
            bool asks = Regex.IsMatch(s, @"^(set|start|create|make|give me)\b.*\btimer\b|^(a |an |the |my )?timer\b");
            if (!asks && Regex.IsMatch(s, @"^((how|what)(?! about)|why|when|who|where|is|did|does|has|cancel|stop|clear|delete|end|pause|resume|turn off)\b|^(add|take) .*\b(to|from|off) (the|my) timer$")) return -1;
            int secs = 0;
            foreach (Match d in Regex.Matches(s, @"(\d+)[\s-]*(hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)\b"))
                secs += (int)Math.Min(86400L, long.Parse(d.Groups[1].Value.Substring(0, Math.Min(6, d.Groups[1].Length))) * (d.Groups[2].Value[0] == 'h' ? 3600 : d.Groups[2].Value[0] == 'm' ? 60 : 1));
            Match m;
            if (secs == 0 && (m = Regex.Match(s, asks ? @"\b(\d{1,3})\b" : @"\btimer (?:for )?(\d{1,3})$")).Success) secs = int.Parse(m.Groups[1].Value) * 60;
            return secs > 0 ? Math.Min(86400, secs) : asks ? 0 : -1;
        }

        internal static bool SiriAsksTimeLeft(string s)
        {
            return Regex.IsMatch(s, @"^(how (long|much time|many (minutes|seconds))( is| are| do i have)?( still)? |(the )?time )(left|remaining)$")
                || Regex.IsMatch(s, @"\btimer\b") && Regex.IsMatch(s, @"^(how|what|is|check|show|the|my|time|timer)\b.*\b(left|remaining|status)\b|^how (long|much)\b.*\b(my|the) timer$|^when\b.*\b(end|ends|done|finish|finished|over|go off)\b|^(check|show)( me)? (the |my )?timer$");
        }

        internal static string SiriTimeLeft(bool active, bool paused, double remain)
        {
            if (!active) return "No timer is running.";
            if (remain <= 0) return "The timer is done.";
            return SiriSpan((int)Math.Ceiling(remain)) + " left" + (paused ? ", paused." : ".");
        }

        // The day a weather question is about: days ahead, -1 for now, -2 when it isn't one MacDock can answer.
        internal static int SiriWeatherDay(string s, DateTime today)
        {
            Match m = Regex.Match(s, @"^((what's|what is|what will|how's|how is|how will|show( me)?|check) )?(the )?(weather|temperature|forecast)( be)?( like)?(?: (?:for |on )?(?<day>.+))?$");
            if (!m.Success) return -2;
            string day = m.Groups["day"].Value;
            if (day.Length == 0 || day == "today" || day == "now" || day == "outside" || day == "right now") return -1;
            int ahead = SiriTalk.DayAhead(day, today);
            return ahead >= 0 ? ahead : -2;
        }

        // Spoken numbers become digits ("twenty five" -> 25), "half an hour" and "a minute" included.
        static string SiriNumbers(string s)
        {
            s = Regex.Replace(s, @"\bhalf an hour\b", "30 minutes");
            s = Regex.Replace(s, @"\ban? (hour|minute|second)\b", "1 $1");
            string[] tens = { "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };
            string[] ones = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
            s = Regex.Replace(s, @"\b(" + string.Join("|", tens) + @")(?:[\s-](one|two|three|four|five|six|seven|eight|nine))?\b",
                m => ((Array.IndexOf(tens, m.Groups[1].Value) + 2) * 10 + Math.Max(0, Array.IndexOf(ones, m.Groups[2].Value))).ToString());
            s = Regex.Replace(s, @"\b(" + string.Join("|", ones) + @")\b", m => Array.IndexOf(ones, m.Value).ToString());
            return Regex.Replace(s, @"\b(a |one |1 )?hundred\b", "100");
        }

        // The level asked for: a number, "max", or ten more or less. -1 when it only asks.
        static int SiriLevel(string s, int now, string up, string down)
        {
            Match n = Regex.Match(s, @"\b(\d{1,3})\b");
            bool more = Regex.IsMatch(s, up), less = Regex.IsMatch(s, down);
            if (n.Success)
            {
                int v = int.Parse(n.Groups[1].Value);
                if ((more || less) && Regex.IsMatch(s, @"\bby \d")) v = more ? now + v : now - v;
                return Math.Max(0, Math.Min(100, v));
            }
            if (Regex.IsMatch(s, @"\b(max|maximum|full)\b")) return 100;
            if (more) return Math.Min(100, now + 10);
            if (less) return Math.Max(0, now - 10);
            return -1;
        }

        static string SiriSpan(int secs)
        {
            var parts = new List<string>();
            Action<int, string> add = (v, unit) => { if (v > 0) parts.Add(v + " " + unit + (v == 1 ? "" : "s")); };
            add(secs / 3600, "hour"); add(secs / 60 % 60, "minute"); add(secs % 60, "second");
            return string.Join(" ", parts.ToArray());
        }

        // Only the forecast already saved by the weather widget: asking Siri sends nothing.
        static void SiriWeather(Action<string> say)
        {
            WxData d = WeatherFeed.Data;
            if (d == null) { say("No saved forecast. Turn on the weather widget in Settings > Island Internet."); return; }
            say("It's currently " + WidgetCondition(d.Code).ToLowerInvariant() + " and " + WeatherFeed.Deg(d.Temp) + "\u00B0."); // the card has the rest
        }

        static void SiriOpen(string name, Action<string> say, Action<Action> close)
        {
            var t = new Thread(() =>
            {
                try
                {
                    AppDirectory.Build();
                    List<KeyValuePair<string, string>> apps;
                    lock (AppDirectory.Names) apps = AppDirectory.Apps.ToList();
                    Func<string, string> flat = x => Regex.Replace(x.ToLowerInvariant(), @"[^\p{L}\p{N}]", "");
                    string want = flat(name);
                    var hit = apps.Where(a => want.Length > 1 && flat(a.Key).Contains(want))
                        .OrderBy(a => flat(a.Key) == want ? 0 : flat(a.Key).StartsWith(want) ? 1 : 2).ThenBy(a => a.Key.Length).FirstOrDefault();
                    if (hit.Key == null) { say("I couldn't find an app called " + name + "."); return; }
                    say("Opening " + hit.Key + ".");
                    string target = ShellIcons.AppsFolderPrefix + hit.Value;
                    Thread.Sleep(500);
                    close(() => Pwa.Launch(target));
                }
                catch (Exception ex) { Program.Log(ex); say("I couldn't open that."); }
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
    }
}
