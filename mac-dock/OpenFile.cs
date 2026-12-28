// Opens a file, folder or link the way a double-click does, and says so when it can't: Launchpad search, Quick Look, Siri.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace MacDock
{
    static class OpenFile
    {
        internal enum Failed { Quietly, NoApp, Tell }

        // Safe from any thread; the work is done on a worker, since a slow or missing drive can take seconds to answer.
        // "done" runs there too, with whether it opened.
        public static void Start(string target, string arguments = null, Action<bool> done = null)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool ok = false;
                try { ok = Open(target, arguments ?? ""); } catch (Exception ex) { Program.Log(ex); }
                try { if (done != null) done(ok); } catch (Exception ignoredEx) { DockLog.Swallowed(ignoredEx); } // the window has gone
            });
        }

        static bool Open(string target, string arguments)
        {
            if (IsPath(target) && !File.Exists(target) && !Directory.Exists(target))
            {
                Say("“" + NameOf(target) + "” is no longer there", "It may have been moved or deleted, or its drive isn't connected.");
                return false;
            }
            string error;
            Failed why = Run(target, arguments, null, out error);
            if (error != null && why == Failed.NoApp) why = Run(target, arguments, "openas", out error); // Windows asks which app to use
            if (error == null) return true;
            if (why != Failed.Quietly) Say(IsPath(target) ? "“" + NameOf(target) + "” can't be opened" : "This can't be opened", error);
            return false;
        }

        // error: null when it opened.
        static Failed Run(string target, string arguments, string verb, out string error)
        {
            error = null;
            try
            {
                var start = new ProcessStartInfo(target, arguments) { UseShellExecute = true };
                if (verb != null) start.Verb = verb;
                Process.Start(start);
                return Failed.Quietly;
            }
            catch (Win32Exception ex) { Program.Log(ex); error = ex.Message; return Why(ex.NativeErrorCode); }
            catch (Exception ex) { Program.Log(ex); error = ex.Message; return Failed.Tell; }
        }

        internal static Failed Why(int code)
        {
            return code == 1155 ? Failed.NoApp // ERROR_NO_ASSOCIATION
                : code == 1223 ? Failed.Quietly // ERROR_CANCELLED: the person said no
                : Failed.Tell;
        }

        // A file path, not a link such as ms-settings: or https:, nor a bare program name.
        internal static bool IsPath(string target)
        {
            return target != null && (target.Length > 2 && target[1] == ':' && target[2] == '\\' || target.StartsWith("\\\\"));
        }

        internal static string NameOf(string path)
        {
            string name = path.TrimEnd('\\');
            name = name.Substring(name.LastIndexOf('\\') + 1);
            return name.Length > 0 ? name : path;
        }

        static void Say(string title, string text)
        {
            DockForm dock = DockForm.Instance;
            if (dock == null || !dock.IsHandleCreated) return;
            dock.BeginInvoke((Action)(() => { try { MacBox.Show(text, title); } catch (Exception ex) { Program.Log(ex); } }));
        }
    }
}
