using System;
using System.Collections.Generic;

namespace MacDock.Tests
{
    static class LocTests
    {
        [Test]
        public static void ParsesLinesAndComments()
        {
            var t = new Dictionary<string, string>();
            Loc.Parse(new[] { "# comment", "", "Open MacDock at login = Beim Anmelden öffnen", "a = b = c", "broken line", "Empty = " }, t);
            Assert.Equal("Beim Anmelden öffnen", t["Open MacDock at login"], "simple");
            Assert.Equal("c", t["a = b"], "last ' = ' splits");
            Assert.False(t.ContainsKey("broken line"), "no separator");
            Assert.Equal(2, t.Count, "only valid lines");
        }

        [Test]
        public static void FallsBackToEnglish()
        {
            try
            {
                Loc.Reset(new Dictionary<string, string> { { "General", "Allgemein" } });
                Assert.Equal("Allgemein", Loc.T("General"), "translated");
                Assert.Equal("Dock", Loc.T("Dock"), "missing stays English");
                Assert.Equal(null, Loc.T(null), "null");
            }
            finally { Loc.Reset(); }
        }
    }
}
