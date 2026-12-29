// Test builds only: "@menu:<item>|<row>|<answer>" in click.trigger opens that Dock icon's real menu, logs its rows, runs one
// ("Windows>Second" for a submenu) and gives the answer to the question that follows. Nothing moves the pointer.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace MacDock
{
    sealed partial class DockForm
    {
        const BindingFlags Inside = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        static string RowsText(IEnumerable<MenuEntry> rows)
        {
            return string.Join(" / ", rows.Select(m => m.Separator ? "-" : m.Text + (m.Disabled ? " [off]" : "") + (m.Checked ? " [tick]" : "") + (m.Sub != null ? " {" + RowsText(m.Sub) + "}" : "")));
        }

        internal void MenuTrigger(string what)
        {
            string[] p = what.Split('|');
            Item hit = items.FirstOrDefault(x => x.Target != null && x.Target.IndexOf(p[0], StringComparison.OrdinalIgnoreCase) >= 0);
            if (hit == null) { Program.Log("TRIGGER menu: no item " + p[0]); return; }
            ShowMenu(hit, new Point((int)(hit.Rect.Left + hit.Rect.Width / 2), (int)hit.Rect.Top));
            MenuPopup menu = popup;
            var rows = (IEnumerable<MenuEntry>)typeof(MenuPopup).GetField("entries", Inside).GetValue(menu);
            Program.Log("TRIGGER menu " + p[0] + " top=" + menu.Top + " h=" + menu.Height + ": " + RowsText(rows));
            var act = new Timer { Interval = 700 };
            act.Tick += (s, e) =>
            {
                act.Dispose();
                menu.Close();
                if (p.Length < 2) return;
                MenuEntry row = null;
                foreach (string part in p[1].Split('>')) { row = (row == null ? rows : row.Sub).OrderBy(m => m.Separator ? 0 : m.Text.Length).FirstOrDefault(m => !m.Separator && m.Text.StartsWith(part, StringComparison.OrdinalIgnoreCase)); if (row == null) break; }
                if (row == null || row.Action == null) { Program.Log("TRIGGER menu: no row " + p[1]); return; }
                if (p.Length > 2) AnswerSoon(p[2]);
                row.Action();
                Program.Log("TRIGGER menu ran " + row.Text);
            };
            act.Start();
        }

        static void AnswerSoon(string answer)
        {
            var wait = new Timer { Interval = 900 };
            wait.Tick += (s, e) =>
            {
                wait.Dispose();
                MacAlert ask = Application.OpenForms.OfType<MacAlert>().FirstOrDefault();
                if (ask == null) { Program.Log("TRIGGER menu: no question came up"); return; }
                Program.Log("TRIGGER question: " + ask.Text + " / " + typeof(MacAlert).GetField("message", Inside).GetValue(ask) + " -> " + answer);
                typeof(MacAlert).GetProperty("Answer").SetValue(ask, answer, null);
                ask.Close();
            };
            wait.Start();
        }
    }
}
