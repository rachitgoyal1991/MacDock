// The edit view's "+" list offers every registered card that is not on the stack: removed ones, and ones whose
// feature is off or has nothing to show yet. Adding a card switches it on.

using System.Collections.Generic;
using System.Drawing;

namespace MacDock
{
    sealed partial class IslandForm
    {
        readonly Dictionary<string, IIslandCard> standIns = new Dictionary<string, IIslandCard>();

        static bool CardAvailable(IIslandCard card) { try { return card.Visible; } catch { return false; } }

        // What the picker lists. A card that can't draw yet is shown by a stand-in with its name.
        List<IIslandCard> GalleryCards()
        {
            var list = new List<IIslandCard>();
            foreach (IIslandCard card in IslandStack.Registered())
            {
                if (card.Id == "media" && NowStripOn) continue; // shown above the rows
                bool available = CardAvailable(card);
                if (available && IslandCardOrder.Shown(card.Id) && (IslandStackRows.Count < 2 || IslandStackRows.RowOf(card.Id) == IslandStackRows.Current)) continue; // already on this row
                list.Add(available ? card : StandIn(card.Id));
            }
            return list;
        }

        IIslandCard StandIn(string id)
        {
            IIslandCard card;
            if (!standIns.TryGetValue(id, out card))
                standIns[id] = card = new IslandCard(id, 0, () => true, s => (int)(76 * s), (c, r) =>
                {
                    float s = c.Scale, y = r.Top + r.Height / 2f;
                    CardText(c, IslandCardOrder.Name(id), boldFont, IslandTheme.Ink, r.Left + 18, y - 20 * s, r.Width - 36, 20 * s, StringAlignment.Center);
                    CardText(c, "Appears when it has something to show", nameFont, Secondary, r.Left + 18, y + 2 * s, r.Width - 36, 18 * s, StringAlignment.Center);
                });
            return card;
        }

        // Turns on whatever the card needs, and returns the card to put in the list.
        IIslandCard SwitchCardOn(IIslandCard picked)
        {
            if (IslandStackRows.Count > 1) IslandStackRows.SetRow(picked.Id, IslandStackRows.Current); // it moves to the row being edited
            string[] keys;
            switch (picked.Id)
            {
                case "media": keys = new[] { "island-media" }; break;
                case "activities": keys = new[] { "island-activities", "island-timer" }; break;
                case "calendar": keys = new[] { "island-calendar" }; break;
                case "weather": keys = new[] { "island-weather" }; break;
                case "screenshot": keys = new[] { "island-screenshot" }; break;
                case "rings": keys = new[] { "island-rings" }; break;
                case "lenovo": keys = new[] { "island-lenovo" }; break;
                case "tools": keys = new[] { "island-capture" }; break;
                case "reminders": keys = new[] { "island-notes" }; break;
                case "image-reducer": keys = new[] { "island-imgreduce" }; break;
                case "image-converter": keys = new[] { "island-imgconvert" }; break;
                case "screentime": keys = new[] { "screentime-on" }; break;
                case "controls": keys = new[] { "island-controls" }; break;
                case "ai-apps": keys = new[] { "island-aiapps" }; break;
                case "liveactivity": keys = new[] { "island-liveactivity" }; break;
                case "multitimer": keys = new[] { "island-multitimer", "island-timer" }; break;
                case "shotstrip": keys = new[] { "island-shotstrip" }; break;
                case "search": keys = new[] { "island-search" }; break;
                case "siri": keys = new[] { "island-siri" }; break;
                case "translate": keys = new[] { "island-translate" }; break;
                case "watchlist": keys = new[] { "island-stocks" }; break; // goes online only with internet features on
                default: keys = new string[0]; break;
            }
            foreach (string key in keys)
            {
                string v = SetCfg.Get(key);
                if (v != null && !SetCfg.GetBool(key, true)) SetCfg.SetBool(key, true);
                // switches that are off until set
                else if (v == null && (key.StartsWith("island-img") || key == "island-stocks" || key == "island-lenovo")) SetCfg.SetBool(key, true);
            }
            foreach (IIslandCard card in IslandStack.Registered())
                if (card.Id == picked.Id) return CardAvailable(card) ? card : picked;
            return picked;
        }

        // Test hook ("picker" in scratch\island.trigger): logs any registered card that is neither on the stack nor offered.
        void CheckPicker()
        {
            EnsureCards();
            var offered = new HashSet<string>();
            foreach (IIslandCard c in GalleryCards()) offered.Add(c.Id);
            var onStack = new HashSet<string>();
            foreach (IIslandCard c in IslandStack.Shown()) onStack.Add(c.Id);
            var missing = new List<string>();
            var was = new List<string>();       // what the earlier picker (available and switched off only) left out
            int n = 0;
            foreach (IIslandCard c in IslandStack.Registered())
            {
                n++;
                if (!offered.Contains(c.Id) && !onStack.Contains(c.Id)) missing.Add(c.Id);
                if (!CardAvailable(c)) was.Add(c.Id);
            }
            var unregistered = new List<string>();
            foreach (string id in IslandCardOrder.All()) if (!offered.Contains(id) && !onStack.Contains(id)) unregistered.Add(id);
            Program.Log("Island picker check: " + n + " registered, " + onStack.Count + " on the stack, " + offered.Count + " offered; missing [" + string.Join(",", missing.ToArray())
                + "]; in the order list but not found [" + string.Join(",", unregistered.ToArray()) + "]; unavailable (offered by stand-in) [" + string.Join(",", was.ToArray()) + "]");
        }
    }
}
