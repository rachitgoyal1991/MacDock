// Starting points offered by the welcome tour. Each only switches a few visible extras on or off; everything stays
// adjustable in Settings afterwards. Minimal is preselected so a new install starts quiet.

using System;
using System.Collections.Generic;

namespace MacDock
{
    static class Presets
    {
        public const string Minimal = "Minimal", Standard = "Standard", Everything = "Everything";
        public static readonly string[] Names = { Minimal, Standard, Everything };
        public const string Key = "preset";

        // Menu-bar readouts each preset shows.
        public static Dictionary<string, bool> Readouts(string preset)
        {
            bool std = preset == Standard || preset == Everything, all = preset == Everything;
            return new Dictionary<string, bool>
            {
                { "stats-cpu", std }, { "stats-ram", std },
                { "stats-disk", all }, { "stats-net", all }, { "stats-temp", all },
            };
        }

        public static bool WidgetsHidden(string preset) { return preset == Minimal; }

        public static void Apply(string preset)
        {
            if (Array.IndexOf(Names, preset) < 0) return;
            try
            {
                foreach (var kv in Readouts(preset)) SetCfg.SetBool(kv.Key, kv.Value);
                SetCfg.Set(Key, preset, false);
                DeskWidgets.SetHidden(WidgetsHidden(preset));
                Program.Log("preset applied: " + preset);
            }
            catch (Exception ex) { Program.Log(ex); }
        }
    }
}
