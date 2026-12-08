using System;
using System.Linq;

namespace MacDock.Tests
{
    static class PresetTests
    {
        [Test]
        public static void MinimalHidesReadoutsAndWidgets()
        {
            Assert.True(Presets.Readouts(Presets.Minimal).Values.All(v => !v), "no readouts");
            Assert.True(Presets.WidgetsHidden(Presets.Minimal), "widgets hidden");
        }

        [Test]
        public static void StandardMatchesTheOldDefaults()
        {
            var r = Presets.Readouts(Presets.Standard);
            Assert.True(r["stats-cpu"] && r["stats-ram"], "cpu and ram on, as before");
            Assert.False(r["stats-disk"] || r["stats-net"] || r["stats-temp"], "the rest off, as before");
            Assert.False(Presets.WidgetsHidden(Presets.Standard), "widgets shown");
        }

        [Test]
        public static void EverythingTurnsAllOn()
        {
            Assert.True(Presets.Readouts(Presets.Everything).Values.All(v => v), "all readouts");
        }
    }

    static class WidgetSearchTests
    {
        [Test]
        public static void EmptyQueryShowsEverything()
        {
            Assert.Equal(DeskArt.Types.Length, DeskArt.Matching("").Length, "all widgets");
            Assert.Equal(DeskArt.Types.Length, DeskArt.Matching("  ").Length, "blank is empty");
        }

        [Test]
        public static void MatchesNameAndDescriptionCaseInsensitive()
        {
            Assert.True(DeskArt.Matching("CLOCK").Any(t => t[0] == "worldclock"), "name match");
            Assert.True(DeskArt.Matching("bookmarks").Any(t => t[0] == "browser"), "description match");
            Assert.Equal(0, DeskArt.Matching("zzzz-nothing").Length, "no match");
        }

        [Test]
        public static void AllWordsMustMatch()
        {
            var r = DeskArt.Matching("time screen");
            Assert.True(r.Length > 0 && r.All(t => (t[1] + " " + t[2]).ToLowerInvariant().Contains("time") && (t[1] + " " + t[2]).ToLowerInvariant().Contains("screen")), "both words");
        }

        [Test]
        public static void HonestNames()
        {
            Func<string, string> name = k => DeskArt.Types.First(t => t[0] == k)[1];
            Assert.Equal("This PC", name("findmy"), "findmy");
            Assert.Equal("Games", name("games"), "games");
            Assert.Equal("Now Playing", name("applemusic"), "applemusic");
        }
    }
}
