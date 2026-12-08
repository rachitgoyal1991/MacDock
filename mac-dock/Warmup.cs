// When the startup warm-ups (Mission Control's spare, Settings, the widget gallery, the Siri card) may hold the UI thread.
// Each costs 0.7-2.8 s and they used to run back to back from ~4 s to ~30 s after start, right when the dock is first used.
// Now a warm-up waits until nothing is animating, the person has not touched mouse or keyboard for a moment, and the
// previous warm-up finished a moment ago, so the dock answers in between.

using System;
using System.Runtime.InteropServices;

namespace MacDock
{
    static class Warmup
    {
        [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput i);

        const int QuietMs = 1500, GapMs = 1500;
        public const int RetryMs = 500; // how soon a deferred warm-up asks again
        static int lastDone = Environment.TickCount - GapMs;

        public static bool Calm
        {
            get
            {
                if (PopAnim.Busy || unchecked(Environment.TickCount - lastDone) < GapMs) return false;
                var i = new LastInput { Size = (uint)Marshal.SizeOf(typeof(LastInput)) };
                return !GetLastInputInfo(ref i) || unchecked((uint)Environment.TickCount - i.Time) >= QuietMs;
            }
        }

        // Call when a warm-up has finished: the next one waits a moment.
        public static void Done() { lastDone = Environment.TickCount; }
    }
}
