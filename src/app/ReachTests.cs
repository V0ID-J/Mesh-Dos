// Self-test for the link book (ReachBook): what counts as a link, the three sources, dedupe, cap, file handling.
using System;
using System.Collections.Generic;
using System.IO;

namespace MeshDos
{
    static class ReachTests
    {
        static TestLog t;
        static string K(int n) { return n.ToString("X12"); }
        static RouteStop S(int n) { return new RouteStop { Key = K(n), Name = "n" + n }; }
        static RouteStop G(int n) { return new RouteStop { Key = K(n), Guess = true }; }
        static RouteStop U() { return new RouteStop { Name = "unknown" }; }
        static List<RouteStop> L(params RouteStop[] s) { return new List<RouteStop>(s); }
        static ReachLink Find(ReachBook b, int x, int y)
        {
            string a = K(Math.Min(x, y)), c = K(Math.Max(x, y));
            foreach (ReachLink l in b.All()) if (l.A == a && l.B == c) return l;
            return null;
        }

        public static void Run(TestLog log)
        {
            t = log;
            string tmp = Path.Combine(Path.GetTempPath(), "meshdos-reach-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tmp);
                Heard(); Route(); Trace(); Cap();
                Files(tmp);
            }
            finally { try { Directory.Delete(tmp, true); } catch (Exception) { } }
        }

        static void Heard()
        {
            var b = new ReachBook(null);
            b.ObserveHeard(L(S(2), S(1), S(3)), "fp1", -4.5, 1000);
            Check("heard: two links", b.All().Count == 2);
            ReachLink l = Find(b, 1, 2);
            Check("heard: key order A<B", l != null && string.CompareOrdinal(l.A, l.B) < 0);
            Check("heard: first hop has no snr", l.Snr == null && l.Best == null);
            ReachLink last = Find(b, 1, 3);
            Check("heard: last link gets snr", last != null && last.Snr == -4.5 && last.Best == -4.5);
            Check("heard: src, times, time", last.Src == 1 && last.Times == 1 && last.First == 1000 && last.Last == 1000);
            Check("heard: certain keys, no guess", !last.Guess && !l.Guess);

            b.ObserveHeard(L(S(2), S(1), S(3)), "fp1", -1, 1001);
            Check("heard: same fingerprint counts once", Find(b, 1, 3).Times == 1);
            b.ObserveHeard(L(S(5), S(1), S(3)), "fp1", -2, 1002);
            Check("heard: same fingerprint, other link counts", Find(b, 1, 5).Times == 1 && Find(b, 1, 3).Times == 1);
            b.ObserveHeard(L(S(2), S(1), S(3)), "fp2", -9, 1010);
            last = Find(b, 1, 3);
            Check("heard: new fingerprint counts", last.Times == 2 && last.Last == 1010 && last.First == 1000);
            Check("heard: snr latest, best highest", last.Snr == -9 && last.Best == -4.5);

            b = new ReachBook(null);
            b.ObserveHeard(L(S(1), U(), S(3), S(4)), "x", 5, 10);
            Check("heard: unknown stop breaks the chain", b.All().Count == 1 && Find(b, 3, 4) != null && Find(b, 1, 3) == null);
            b.ObserveHeard(L(S(7), S(7), S(8)), "y", 1, 10);
            Check("heard: same key twice is no link", Find(b, 7, 7) == null && Find(b, 7, 8) != null);
            b.ObserveHeard(L(new RouteStop { Key = "abc" }, S(8), new RouteStop { Key = K(9).ToLowerInvariant() + "00" }), "z", 1, 10);
            Check("heard: bad key is no link", Find(b, 8, 9) == null);
            b.ObserveHeard(null, "n", 1, 1);
            b.ObserveHeard(L(S(1)), "n", 1, 1);
            b.ObserveHeard(L(null, S(1)), "n", 1, 1);
            Check("heard: null and short input are fine", true);

            b = new ReachBook(null);
            b.ObserveHeard(L(S(1), S(2)), "a", double.NaN, 5);
            Check("heard: NaN snr is never stored", Find(b, 1, 2).Snr == null && Find(b, 1, 2).Times == 1);
            b.ObserveHeard(L(S(1), S(2)), "b", double.PositiveInfinity, 6);
            Check("heard: infinite snr is never stored", Find(b, 1, 2).Snr == null && Find(b, 1, 2).Times == 2);

            b = new ReachBook(null);
            b.ObserveHeard(L(G(1), S(2)), "g", 1, 5);
            Check("guess: starts true when a stop is a guess", Find(b, 1, 2).Guess);
            b.ObserveHeard(L(G(1), S(2)), "g2", 1, 6);
            Check("guess: stays true on guesses", Find(b, 1, 2).Guess);
            b.ObserveHeard(L(S(1), S(2)), "g3", 1, 7);
            Check("guess: one certain sighting clears it", !Find(b, 1, 2).Guess);
            b.ObserveHeard(L(G(1), S(2)), "g4", 1, 8);
            Check("guess: never comes back", !Find(b, 1, 2).Guess);

            b = new ReachBook(null);
            b.ObserveHeard(L(S(1), S(2)), "c", 1, 5);
            Check("changes: new link reported", b.TakeChanges().Count == 1);
            Check("changes: nothing new", b.TakeChanges().Count == 0);
            b.ObserveHeard(L(S(1), S(2)), "d", 1, 6);
            Check("changes: changed link reported once", b.TakeChanges().Count == 1);
            ReachLink copy = b.All()[0];
            copy.Times = 99;
            Check("all: returns copies", b.All()[0].Times == 2);
        }

        static void Route()
        {
            var b = new ReachBook(null);
            var r = L(S(1), S(2), S(3));
            b.ObserveRoute(K(1), K(3), r, 5000);
            ReachLink l = Find(b, 1, 2);
            Check("route: links added", b.All().Count == 2 && l != null);
            Check("route: time not known, no times", l.First == 0 && l.Last == 0 && l.Times == 0 && l.Src == 2);
            b.ObserveRoute(K(1), K(3), r, 6000);
            Check("route: unchanged is a no-op", Find(b, 1, 2).Last == 0 && b.TakeChanges().Count == 2 && b.TakeChanges().Count == 0);

            b.ObserveHeard(L(S(1), S(2)), "h", 3, 7000);
            b.ObserveRoute(K(9), K(3), L(S(1), S(2)), 8000);
            l = Find(b, 1, 2);
            Check("route: first sight never touches Last of existing", l.Last == 7000 && l.First == 7000 && l.Src == 3 && l.Times == 1);

            b.ObserveRoute(K(1), K(3), L(S(1), S(2), S(4)), 9000);
            Check("route: changed route sets Last", Find(b, 2, 4).Last == 9000 && Find(b, 2, 4).First == 9000);
            Check("route: changed route also refreshes shared link", Find(b, 1, 2).Last == 9000 && Find(b, 1, 2).First == 7000);
            Check("route: never raises times", Find(b, 2, 4).Times == 0 && Find(b, 1, 2).Times == 1);
            b.ObserveRoute(K(1), K(3), L(S(1), S(2), S(4)), 9500);
            Check("route: same again, no change", Find(b, 2, 4).Last == 9000);

            b.ObserveRoute(K(1), K(3), null, 9600);
            Check("route: null route allowed", b.All().Count == 3);
            b.ObserveRoute(K(1), K(3), L(S(1), S(2), S(4)), 9700);
            Check("route: back to old route counts as change", Find(b, 2, 4).Last == 9700);

            b.ObserveRoute(K(1), K(5), L(S(1), U(), S(5)), 100);
            Check("route: unknown stop breaks chain", Find(b, 1, 5) == null);
            b.ObserveRoute(null, K(5), L(S(1), S(5)), 100);
            Check("route: null radio key ignored", Find(b, 1, 5) == null);

            b = new ReachBook(null);
            b.ObserveRoute(K(1), K(2), L(G(1), S(2)), 5);
            Check("route: guess carried", Find(b, 1, 2).Guess);
            b.ObserveRoute(K(1), K(2), L(S(1), S(2)), 6);
            Check("route: certain route clears guess", !Find(b, 1, 2).Guess);

            b.Clear();
            b.ObserveRoute(K(1), K(2), L(S(1), S(2)), 5);
            Check("route: an unchanged route stays forgotten after Clear", Find(b, 1, 2) == null);
            b.ObserveRoute(K(1), K(2), L(S(1), S(3), S(2)), 9);
            Check("route: a changed route is seen again after Clear", Find(b, 1, 3) != null && Find(b, 1, 3).Last == 9);
        }

        static void Trace()
        {
            var b = new ReachBook(null);
            var links = new List<TraceLink> { new TraceLink { Out = -3, Back = -8 }, new TraceLink { Out = 2, Back = null }, new TraceLink() };
            b.ObserveTrace(L(S(1), S(2), S(3), S(4)), links, 300);
            ReachLink l = Find(b, 1, 2);
            Check("trace: weaker of out and back", l.Snr == -8 && l.Best == -8 && l.Src == 4 && l.Times == 1 && l.Last == 300);
            Check("trace: one direction only", Find(b, 2, 3).Snr == 2);
            ReachLink empty = Find(b, 3, 4);
            Check("trace: no reading still counts as seen", empty != null && empty.Times == 1 && empty.Snr == null && empty.Last == 300);
            b.ObserveTrace(L(S(1), S(2)), new List<TraceLink> { new TraceLink { Out = -2, Back = -1 } }, 400);
            l = Find(b, 1, 2);
            Check("trace: best and latest", l.Snr == -2 && l.Best == -2 && l.Times == 2);
            b.ObserveTrace(L(S(1), S(2)), new List<TraceLink> { new TraceLink { Out = -20, Back = -30 } }, 500);
            l = Find(b, 1, 2);
            Check("trace: latest drops, best stays", l.Snr == -30 && l.Best == -2);
            b.ObserveTrace(L(S(1), S(2)), new List<TraceLink> { new TraceLink { Out = double.NaN, Back = double.NaN } }, 600);
            Check("trace: NaN readings ignored", Find(b, 1, 2).Snr == -30 && Find(b, 1, 2).Times == 4);
            b.ObserveTrace(L(S(1), S(2)), null, 700);
            Check("trace: null links fine", Find(b, 1, 2).Times == 5);
            b.ObserveTrace(L(S(1), U(), S(6)), links, 800);
            Check("trace: unknown stop breaks chain", Find(b, 1, 6) == null);
        }

        static void Cap()
        {
            var b = new ReachBook(null);
            for (int i = 0; i < ReachBook.MaxLinks; i++) b.ObserveHeard(L(S(1000 + i), S(900000)), null, 0, (uint)(2000 + i));
            Check("cap: full", b.All().Count == ReachBook.MaxLinks);
            b.ObserveRoute(K(1), K(2), L(S(1), S(2)), 1);
            Check("cap: new route link (no time) is kept, oldest known goes", b.All().Count == ReachBook.MaxLinks && Find(b, 1, 2) != null && Find(b, 1000, 900000) == null);
            b.ObserveHeard(L(S(5), S(6)), null, 0, 9999);
            Check("cap: unknown-time link goes before older known ones", Find(b, 1, 2) == null && Find(b, 5, 6) != null && Find(b, 1001, 900000) != null);
            b.ObserveHeard(L(S(7), S(8)), null, 0, 9999);
            Check("cap: then the oldest Last", b.All().Count == ReachBook.MaxLinks && Find(b, 1001, 900000) == null && Find(b, 1002, 900000) != null);
            Check("cap: evicted links are not reported as changes", b.TakeChanges().Count <= ReachBook.MaxLinks);
        }

        static void Files(string tmp)
        {
            string d1 = Path.Combine(tmp, "a");
            var b = new ReachBook(d1);
            b.ObserveHeard(L(S(2), S(1), S(3)), "f", -4.25, 1700000000);
            b.ObserveRoute(K(1), K(9), L(S(8), G(9)), 0 + 5);
            b.ObserveTrace(L(S(1), S(2)), new List<TraceLink> { new TraceLink { Out = 1.5, Back = 3 } }, 1700000100);
            Check("file: nothing written before save", !File.Exists(Path.Combine(d1, "reach.json")));
            b.Tick(1000);
            Check("file: tick saves", File.Exists(Path.Combine(d1, "reach.json")));
            string text = File.ReadAllText(Path.Combine(d1, "reach.json"));
            Check("file: compact, versioned", text.StartsWith("{\"v\":1,\"links\":[") && text.IndexOf('\n') < 0 && text.IndexOf("n1") < 0);
            var b2 = new ReachBook(d1);
            Check("file: round trip count", b2.All().Count == b.All().Count && b.All().Count == 3);
            bool same = true;
            foreach (ReachLink x in b.All())
            {
                ReachLink y = null;
                foreach (ReachLink z in b2.All()) if (z.A == x.A && z.B == x.B) y = z;
                same = same && y != null && y.First == x.First && y.Last == x.Last && y.Times == x.Times && y.Snr == x.Snr && y.Best == x.Best && y.Src == x.Src && y.Guess == x.Guess;
            }
            Check("file: round trip fields", same);
            Check("file: reloaded book has no pending changes", b2.TakeChanges().Count == 0);

            b.ObserveHeard(L(S(1), S(3)), "g", 1, 1700000200);
            b.Tick(1000 + 30000);
            Check("file: tick saves at most once a minute", !File.ReadAllText(Path.Combine(d1, "reach.json")).Contains("1700000200"));
            b.Tick(1000 + 61000);
            Check("file: tick saves after a minute", File.ReadAllText(Path.Combine(d1, "reach.json")).Contains("1700000200"));
            b.ObserveHeard(L(S(1), S(3)), "h", 1, 1700000300);
            b.Save();
            Check("file: Save saves now", File.ReadAllText(Path.Combine(d1, "reach.json")).Contains("1700000300"));

            // clear
            b.Clear();
            Check("file: clear saves the empty book at once", new ReachBook(d1).All().Count == 0 && b.All().Count == 0);

            // damaged
            string d2 = Path.Combine(tmp, "b");
            Directory.CreateDirectory(d2);
            File.WriteAllText(Path.Combine(d2, "reach.json"), "{this is not json");
            var bd = new ReachBook(d2);
            Check("damaged: starts empty", bd.All().Count == 0);
            Check("damaged: copy kept", File.Exists(Path.Combine(d2, "reach.damaged.json")) && File.ReadAllText(Path.Combine(d2, "reach.damaged.json")) == "{this is not json");
            File.WriteAllText(Path.Combine(d2, "reach.json"), "[1,2,3]");
            new ReachBook(d2);
            Check("damaged: copy made once only", File.ReadAllText(Path.Combine(d2, "reach.damaged.json")) == "{this is not json");
            bd.ObserveHeard(L(S(1), S(2)), "x", 1, 5);
            bd.Save();
            Check("damaged: book works and replaces the bad file", new ReachBook(d2).All().Count == 1);

            // hostile values
            string d3 = Path.Combine(tmp, "c");
            Directory.CreateDirectory(d3);
            string good = "{\"a\":\"" + K(1) + "\",\"b\":\"" + K(2) + "\",\"f\":100,\"l\":200,\"t\":3,\"s\":-5,\"bs\":2,\"src\":5,\"g\":false}";
            var bad = new List<string>
            {
                "{\"a\":\"" + K(2) + "\",\"b\":\"" + K(1) + "\",\"f\":1,\"l\":2,\"t\":1,\"src\":1}",
                "{\"a\":\"" + K(1) + "\",\"b\":\"" + K(1) + "\",\"f\":1,\"l\":2,\"t\":1,\"src\":1}",
                "{\"a\":\"xyz\",\"b\":\"" + K(2) + "\",\"f\":1,\"l\":2,\"t\":1,\"src\":1}",
                "{\"a\":\"" + K(3).ToLowerInvariant().Replace("0", "a") + "\",\"b\":\"" + K(4) + "\",\"f\":1,\"l\":2,\"t\":1,\"src\":1}",
                "{\"a\":\"" + K(5) + "\",\"b\":\"" + K(6) + "\",\"f\":1,\"l\":99999999999,\"t\":1,\"src\":1}",
                "{\"a\":\"" + K(5) + "\",\"b\":\"" + K(7) + "\",\"f\":-1,\"l\":2,\"t\":1,\"src\":1}",
                "{\"a\":\"" + K(5) + "\",\"b\":\"" + K(8) + "\",\"f\":1,\"l\":2,\"t\":-4,\"src\":1}",
                "{\"a\":\"" + K(5) + "\",\"b\":\"" + K(9) + "\",\"f\":1,\"l\":2,\"t\":1,\"src\":9}",
                "{\"a\":\"" + K(5) + "\",\"b\":\"" + K(10) + "\",\"f\":1,\"l\":2,\"t\":1,\"src\":1,\"s\":500}",
                "{\"a\":\"" + K(5) + "\",\"b\":\"" + K(11) + "\",\"f\":1,\"l\":2,\"t\":1,\"src\":1,\"bs\":\"loud\"}",
                "{\"a\":\"" + K(5) + "\",\"b\":\"" + K(12) + "\",\"f\":1.5,\"l\":2,\"t\":1,\"src\":1}",
                "{\"a\":7,\"b\":null}", "5", "null", "\"text\"", "[]"
            };
            File.WriteAllText(Path.Combine(d3, "reach.json"), "{\"v\":1,\"links\":[" + good + "," + string.Join(",", bad) + "," + good + "]}");
            var bh = new ReachBook(d3);
            Check("hostile: only the good entry, duplicate once", bh.All().Count == 1);
            ReachLink gl = Find(bh, 1, 2);
            Check("hostile: good entry intact", gl != null && gl.First == 100 && gl.Last == 200 && gl.Times == 3 && gl.Snr == -5 && gl.Best == 2 && gl.Src == 5 && !gl.Guess);
            Check("hostile: bad entries are not a damaged file", !File.Exists(Path.Combine(d3, "reach.damaged.json")));

            string d4 = Path.Combine(tmp, "d");
            Directory.CreateDirectory(d4);
            File.WriteAllText(Path.Combine(d4, "reach.json"), "{\"v\":2,\"links\":[]}");
            new ReachBook(d4);
            Check("hostile: unknown version is kept as damaged", File.Exists(Path.Combine(d4, "reach.damaged.json")));
            File.WriteAllText(Path.Combine(d4, "reach.json"), "{\"v\":1}");
            Check("hostile: no links array is damaged, empty", new ReachBook(d4).All().Count == 0);

            // failed save is retried
            string d5 = Path.Combine(tmp, "e");
            var bf = new ReachBook(d5);
            string blocker = d5;
            File.WriteAllText(blocker, "i am a file, not a folder");
            bf.ObserveHeard(L(S(1), S(2)), "x", 1, 5);
            bool threw = false;
            try { bf.Save(); bf.Tick(0); bf.Tick(100000); } catch (Exception) { threw = true; }
            Check("save: failure never throws", !threw);
            File.Delete(blocker);
            bf.Tick(100000 + 61000);
            Check("save: failed save is tried again later", File.Exists(Path.Combine(d5, "reach.json")) && new ReachBook(d5).All().Count == 1);

            // null dir
            string before = Directory.GetFiles(tmp, "*", SearchOption.AllDirectories).Length.ToString();
            var bn = new ReachBook(null);
            bn.ObserveHeard(L(S(1), S(2)), "x", 1, 5);
            bn.Save(); bn.Tick(999999); bn.Clear();
            Check("null dir: nothing written", Directory.GetFiles(tmp, "*", SearchOption.AllDirectories).Length.ToString() == before);
            var be = new ReachBook("");
            be.ObserveHeard(L(S(1), S(2)), "x", 1, 5);
            be.Save();
            Check("empty dir name is memory only", be.All().Count == 1);
        }

        static void Check(string name, bool ok) { t.Check("reach: " + name, ok); }
    }
}
