// Photographs a part of the screen as if some windows were not there, with the Magnifier API: a magnifier control in a window
// that is never shown hands over the picture it would magnify. Everything must run on one thread.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace MacDock
{
    sealed class ScreenLens
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Header { public uint Width, Height; public Guid Format; public uint Stride, Offset; public UIntPtr Size; }
        delegate bool Scaling(IntPtr h, IntPtr bits, Header from, IntPtr to, Header toHeader, RECT unclipped, RECT clipped, IntPtr dirty);

        [DllImport("Magnification.dll")] static extern bool MagInitialize();
        [DllImport("Magnification.dll")] static extern bool MagUninitialize();
        [DllImport("Magnification.dll")] static extern bool MagSetWindowSource(IntPtr h, RECT r);
        [DllImport("Magnification.dll")] static extern bool MagSetWindowFilterList(IntPtr h, uint mode, int count, IntPtr[] windows);
        [DllImport("Magnification.dll")] static extern bool MagSetImageScalingCallback(IntPtr h, Scaling f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateWindowEx(int ex, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);

        IntPtr host, view;
        Size size;
        Scaling got;              // held here: Windows keeps only the pointer
        bool failed, started;
        Bitmap result; int shrink;

        // The part "area" of the screen at 1/"divisor" size, without the windows in "without"; null when it can't be had.
        public Bitmap Copy(Rectangle area, List<IntPtr> without, int divisor)
        {
            if (failed) return null;
            if (view == IntPtr.Zero && !Open()) { failed = true; Close(); Program.Log("Screen lens not available: the dock keeps its plain glass"); return null; }
            if (size != area.Size)
            {
                size = area.Size;
                SetWindowPos(host, IntPtr.Zero, 0, 0, size.Width, size.Height, 0x0004 | 0x0010 | 0x0002);
                SetWindowPos(view, IntPtr.Zero, 0, 0, size.Width, size.Height, 0x0004 | 0x0010 | 0x0002);
            }
            if (!MagSetWindowFilterList(view, 0, without.Count, without.ToArray())) return null; // 0: all but these
            result = null; shrink = divisor;
            bool ok = MagSetWindowSource(view, new RECT { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom }); // calls Got before it returns
            Bitmap b = result; result = null;
            if (!ok && b != null) { b.Dispose(); b = null; }
            return b;
        }

        bool Open()
        {
            started = MagInitialize();
            if (!started) return false;
            // layered, click-through, no taskbar button, no focus; never shown
            host = CreateWindowEx(0x80000 | 0x20 | 0x80 | 0x08000000, "Static", "", unchecked((int)0x80000000), 0, 0, 8, 8, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (host == IntPtr.Zero) return false;
            view = CreateWindowEx(0, "Magnifier", "", 0x40000000 | 0x10000000, 0, 0, 8, 8, host, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (view == IntPtr.Zero) return false;
            got = Got;
            return MagSetImageScalingCallback(view, got);
        }

        bool Got(IntPtr h, IntPtr bits, Header from, IntPtr to, Header toHeader, RECT unclipped, RECT clipped, IntPtr dirty)
        {
            try // nothing may be thrown back into Windows
            {
                int w = (int)from.Width, hh = (int)from.Height;
                if (result == null && w > 0 && hh > 0 && from.Stride == w * 4 && w == size.Width && hh == size.Height)
                    result = FastBlur.ShrinkFrame(new IntPtr(bits.ToInt64() + from.Offset), w, hh, Math.Max(1, w / shrink), Math.Max(1, hh / shrink));
            }
            catch (Exception ex) { DockLog.Swallowed(ex); }
            return true;
        }

        public void Close()
        {
            if (host != IntPtr.Zero) DestroyWindow(host); // and the control in it
            host = view = IntPtr.Zero;
            if (started) MagUninitialize();
            started = false; failed = true;
        }
    }
}
