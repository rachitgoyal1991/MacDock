// Siri's island card, opening it, offline voice input (Windows' own recogniser, listening only after a click) and the
// test hook. The look and motion are in SiriPanel.cs and SiriOrb.cs.
// Settings (dock.txt): island-siri, hotkey-island-siri.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Speech.Recognition;
using System.Threading;
using System.Windows.Forms;

namespace MacDock
{
    // One utterance at a time from the default microphone. Callbacks arrive on worker threads.
    sealed class SiriVoice : IDisposable
    {
        SpeechRecognitionEngine engine;
        volatile bool gone;

        public SiriVoice(Action<int> level, Action<string> heard, Action<string> failed)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var e = new SpeechRecognitionEngine(); // the installed recogniser for this Windows language
                    e.SetInputToDefaultAudioDevice();
                    // The commands as a grammar of their own: far more accurate than free dictation alone.
                    AppDirectory.Build();
                    string[] apps;
                    lock (AppDirectory.Names) apps = AppDirectory.Apps.Select(a => a.Key).Where(n => n.Any(char.IsLetter)).Distinct().Take(400).ToArray();
                    var phrases = new List<string> { "volume up", "volume down", "mute", "unmute", "brightness up", "brightness down", "dark mode on", "dark mode off", "light mode",
                        "do not disturb on", "do not disturb off", "take a screenshot", "what's the weather", "what time is it", "what's the date", "show my reminders", "cancel the timer" };
                    foreach (int n in new[] { 1, 2, 3, 5, 10, 15, 20, 25, 30, 45, 60 }) phrases.Add("set a timer for " + n + (n == 1 ? " minute" : " minutes"));
                    foreach (string n in apps) phrases.Add("open " + n);
                    var b = new GrammarBuilder(new Choices(phrases.ToArray())) { Culture = e.RecognizerInfo.Culture };
                    e.LoadGrammar(new Grammar(b));
                    e.LoadGrammar(new DictationGrammar());
                    e.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
                    e.EndSilenceTimeout = TimeSpan.FromSeconds(0.8);
                    e.AudioLevelUpdated += (s, a) => level(a.AudioLevel);
                    e.RecognizeCompleted += (s, a) =>
                    {
                        if (gone) return;
                        if (a.Result != null) heard(a.Result.Text); else failed("I didn't catch that.");
                    };
                    lock (this)
                    {
                        if (gone) { e.Dispose(); return; }
                        engine = e;
                        e.RecognizeAsync(RecognizeMode.Single);
                    }
                }
                catch (Exception ex)
                {
                    Program.Log("Siri voice: " + ex.Message);
                    if (!gone) failed("Voice input is not available. Check the microphone and Windows speech settings.");
                }
            });
        }

        public void Dispose()
        {
            SpeechRecognitionEngine e;
            lock (this) { gone = true; e = engine; engine = null; }
            if (e != null) ThreadPool.QueueUserWorkItem(_ => { try { e.RecognizeAsyncCancel(); e.Dispose(); } catch (Exception ex) { Program.Log("Siri voice: " + ex.Message); } });
        }
    }

    sealed partial class IslandForm
    {
        static bool SiriOn { get { return SetCfg.GetBool("island-siri", true); } }

        void RegisterSiriCard()
        {
            More("siri", 21, () => SiriOn, DrawSiriCard);
            IslandSheet.Register("siri", () => new SiriView());
            var warm = new System.Windows.Forms.Timer { Interval = 9000 };
            warm.Tick += (s, e) =>
            {
                if (IslandSheet.IsOpen || moving || !Warmup.Calm) { warm.Interval = Warmup.RetryMs; return; } // not while animating or in use: soon again
                warm.Dispose();
                if (!SiriOn) return;
                var w = System.Diagnostics.Stopwatch.StartNew();
                try { sheetOwner = this; IslandSheet.Prewarm("siri", (int)CompactW, IdleH, Ds); }
                catch (Exception ex) { Program.Log("Siri prewarm: " + ex.Message); }
                Program.Log("Siri prewarm " + w.ElapsedMilliseconds + " ms"); Warmup.Done();
            };
            warm.Start();
            ThreadPool.QueueUserWorkItem(_ => Program.Log("Siri models folder: " + SiriModels.Dir)); // also moves files an older build left in the install folder
        }

        void DrawSiriCard(IslandCardContext c, RectangleF r)
        {
            float s = c.Scale, d = 50 * s;
            SiriOrb.Draw(c.G, r.Left + 22 + d / 2, r.Top + r.Height / 2, d, 1.3, 0, c.Alpha);
            float x = r.Left + 36 + d;
            CardText(c, "Siri", bodyFont, Color.White, x, r.Top + 24 * s, r.Right - x - 16, 22 * s);
            CardText(c, "Ask or give a command", bodyFont, Secondary, x, r.Top + 46 * s, r.Right - x - 16, 22 * s);
            ExpandTap("siri", r);
        }

        // From the menu bar icon or the shortcut: the open stack or the idle pill grows into Siri.
        public static IslandSheet OpenSiri()
        {
            IslandForm f = live;
            if (f == null || f.IsDisposed || !SiriOn) return null;
            f.EnsureCards();
            sheetOwner = f;
            bool island = Enabled && !Fullscreen.Active;
            bool expanded = island && f.mode == Mode.Panel;
            int w = island ? (int)f.springW.Value : (int)f.CompactW, h = island ? (int)f.springH.Value : IdleH;
            if (island) f.ClosePanel();
            IslandSheet.HandBack = island ? (Action)f.TakeBack : null;
            IslandSheet.BackToStack = expanded ? (Action)(() => f.ReturnToStack("siri", w, h)) : IslandSheet.HandBack;
            IslandSheet sheet = IslandSheet.Open("siri", w, h, (int)f.CompactW, IdleH, Ds);
            f.Wake();
            return sheet;
        }

        void SiriChatTest(SiriView view, string[] asks)
        {
            SiriTalk.Clear();
            int at = 0;
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += (s, e) =>
            {
                if (at < asks.Length) { view.Submit(asks[at++]); return; }
                if (at++ < asks.Length + 2) return;
                t.Dispose(); SiriTalk.Clear(); IslandSheet.TestEscape(); IslandSheet.TestMode = false;
            };
            view.Submit(asks[at++]);
            t.Start();
        }

        // Test hook ("siri" or "siri:<request>" in scratch\island.trigger): opens without taking the keyboard,
        // saves scratch\siri.png after a moment and closes.
        void SiriTest(string request)
        {
            IslandSheet.TestMode = true;
            IslandSheet sheet = OpenSiri();
            if (sheet == null) { IslandSheet.TestMode = false; return; }
            var view = sheet.View as SiriView;
            if (view != null && request.StartsWith("~chat ")) { SiriChatTest(view, request.Substring(6).Split('|')); return; }
            bool demo = request.StartsWith("~demo "); // listens, then asks, then leaves: the whole motion
            if (view != null && request.Length > 0) view.Submit(demo ? "~listen" : request);
            if (demo && view != null)
            {
                var ask = new System.Windows.Forms.Timer { Interval = 1800 };
                ask.Tick += (s, e) => { ask.Dispose(); view.Submit(request.Substring(6)); };
                ask.Start();
            }
            var t = new System.Windows.Forms.Timer { Interval = demo ? 5400 : 3500 };
            t.Tick += (s, e) =>
            {
                t.Dispose();
                try { IslandSheet.TestPicture(Path.Combine(DemoDir, "siri.png")); IslandSheet.TestEscape(); }
                catch (Exception ex) { Program.Log(ex); }
                IslandSheet.TestMode = false;
            };
            t.Start();
        }
    }
}
