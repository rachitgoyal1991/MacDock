// The Settings / Launchpad scroll feel (KineticScroll) for any list that keeps its own offset: wheel and touchpad
// glide, with a soft stretch past either end, stepped once per screen refresh.

using System;
using System.Windows.Forms;

namespace MacDock
{
    sealed class SmoothScroll
    {
        readonly Control owner;
        readonly Func<float> get, max, view;
        readonly Action<float> set;
        readonly Action redraw;
        readonly KineticScroll kin;
        readonly FrameClock clock = new FrameClock();
        VsyncDriver drive;
        float last;
        int frames; double paintSum, paintMax; // one log line per scroll, so a list that misses refreshes shows up

        // While true the offset may be past an end: paint code must not clamp it.
        public bool Active { get { return drive != null && drive.Active; } }

        public SmoothScroll(Control owner, Func<float> get, Action<float> set, Func<float> max, Func<float> view, Action redraw)
        {
            this.owner = owner; this.get = get; this.set = set; this.max = max; this.view = view; this.redraw = redraw;
            kin = new KineticScroll(() => max(), () => view());
            owner.Disposed += (s, e) => { if (drive != null) { drive.Dispose(); drive = null; } };
        }

        // delta: the raw wheel delta; unit: offset units moved per delta unit.
        public void Wheel(int delta, float unit)
        {
            if (max() <= 0 || delta == 0) return;
            if (Motion.Reduced) { set(Math.Max(0, Math.Min(max(), get() - delta * unit))); redraw(); return; }
            Ready();
            kin.Wheel(delta, unit);
            Wake();
        }

        // Where it is heading, or rests.
        public float Goal { get { return Active && Math.Abs(get() - last) <= 0.5f ? (float)kin.Goal : get(); } }

        // Glides to an offset (the keyboard).
        public void To(float goal)
        {
            goal = Math.Max(0, Math.Min(max(), goal));
            if (goal == Goal) return;
            if (Motion.Reduced) { set(goal); redraw(); return; }
            Ready();
            kin.Glide(goal);
            Wake();
        }

        void Ready()
        {
            if (drive == null) drive = new VsyncDriver(owner, Step);
            if (!drive.Active || Math.Abs(get() - last) > 0.5f) { kin.Jump(get()); last = get(); }
        }
        void Wake() { if (!drive.Active) { clock.Reset(); frames = 0; paintSum = paintMax = 0; drive.Wake(); } }

        void Step()
        {
            if (drive == null || owner.IsDisposed) return;
            double dt = drive.Frame(clock.Next());
            // Something else moved the list (a new page, a key, the scrollbar): that wins.
            if (Math.Abs(get() - last) > 0.5f) { drive.Sleep(); return; }
            bool more = kin.Step(dt);
            set((float)kin.Value);
            last = get();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            redraw();
            owner.Update();
            double ms = sw.Elapsed.TotalMilliseconds; frames++; paintSum += ms; paintMax = Math.Max(paintMax, ms);
            PopAnim.Touch(); // the dock's 2 s rebuild (30 ms and more) waits until the list rests
            if (!more && frames > 2) Program.Log("SCROLL " + owner.GetType().Name + ": " + frames + " frames, paint avg " + (paintSum / frames).ToString("0.0") + " max " + paintMax.ToString("0.0") + " ms (refresh " + (drive.Dt * 1000).ToString("0.0") + ")");
            if (!more && drive != null) drive.Sleep();
        }
    }
}
