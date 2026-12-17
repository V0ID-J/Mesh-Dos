// Self-test for ViewKit: signal grades, trace links, short routes, packet kinds and the first-seen book.
using System;
using System.Collections.Generic;
using System.Linq;

namespace MeshDos
{
    public static class ViewKitTests
    {
        static TestLog t;
        static void Ok(string name, bool cond) { t.Check(name, cond); }
        static void Eq(string name, object expected, object actual) { t.Equal(name, expected, actual); }

        public static void Run(TestLog log)
        {
            t = log;
            Section("grades", Grades);
            Section("trace links", Links);
            Section("routes", Routes);
            Section("names", Names);
            Section("first seen", FirstSeen);
        }

        static void Section(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { t.Check("viewkit test section '" + name + "' threw " + ex.GetType().Name + ": " + ex.Message, false); }
        }

        static byte[] Key(int b0, int b1)
        {
            var k = new byte[32];
            for (int i = 0; i < 32; i++) k[i] = (byte)(i + 3);
            k[0] = (byte)b0; k[1] = (byte)b1;
            return k;
        }

        static Contact C(string name, ContactType type, int b0, int b1, int lat, int lon)
        {
            var c = new Contact();
            c.PublicKey = Key(b0, b1); c.Name = name; c.Type = type; c.PathLen = 0xFF; c.Path = new byte[0];
            c.LatE6 = lat; c.LonE6 = lon;
            return c;
        }

        static void Grades()
        {
            Eq("grade: SF7 +10 dB is strong", "strong", ViewKit.Grade(10, 7));
            Eq("grade: SF7 +3 dB is strong (margin 10.5)", "strong", ViewKit.Grade(3, 7));
            Eq("grade: SF7 -3 dB is fair (margin 4.5)", "fair", ViewKit.Grade(-3, 7));
            Eq("grade: SF7 -4 dB is weak (margin 3.5)", "weak", ViewKit.Grade(-4, 7));
            Eq("grade: SF7 -7 dB is weak", "weak", ViewKit.Grade(-7, 7));
            Eq("grade: SF12 -10 dB is strong (margin 10)", "strong", ViewKit.Grade(-10, 12));
            Eq("grade: the same -10 dB is weak at SF7", "weak", ViewKit.Grade(-10, 7));
            Eq("grade: SF10 -9.5 is fair", "fair", ViewKit.Grade(-9.5, 10));
            Eq("grade: NaN has no grade", null, ViewKit.Grade(double.NaN, 7));
            Eq("grade: odd SF counts as 7", "strong", ViewKit.Grade(3, 99));
            Ok("snr limits fall by 2.5 dB per step", ViewKit.SnrLimit(8) == -10 && ViewKit.SnrLimit(11) == -17.5 && ViewKit.SnrLimit(12) == -20);
            Eq("worse grade picks the weaker", "weak", ViewKit.WorseGrade("strong", "weak"));
            Eq("worse grade with one unknown", "fair", ViewKit.WorseGrade(null, "fair"));
        }

        static void Links()
        {
            // route r1 r2, target repeater: hops r1 r2 T r2 r1, turn 2, snr has 6 values
            var run = new TraceRun();
            run.Hops = new[] { new byte[] { 1 }, new byte[] { 2 }, new byte[] { 3 }, new byte[] { 2 }, new byte[] { 1 } };
            run.Turn = 2; run.State = TraceState.Done;
            run.Snr = new[] { 9.0, 5.5, -2.0, 6.0, 4.0, 8.0 };
            TraceLink[] l = ViewKit.TraceLinks(run, 7);
            Eq("links: three links for turn 2", 3, l.Length);
            Eq("links: link 0 out is snr 0", 9.0, l[0].Out);
            Eq("links: link 0 back is the last snr", 8.0, l[0].Back);
            Eq("links: link 1 out", 5.5, l[1].Out);
            Eq("links: link 1 back", 4.0, l[1].Back);
            Eq("links: link 2 out is the farthest hearing", -2.0, l[2].Out);
            Eq("links: link 2 back", 6.0, l[2].Back);
            Eq("links: strong when both are strong", "strong", l[0].Grade);
            Eq("links: weaker direction decides", "fair", l[2].Grade);
            run.State = TraceState.Waiting;
            Eq("links: values only when done", null, ViewKit.TraceLinks(run, 7)[0].Out);
            run.State = TraceState.Done; run.Snr = new[] { 1.0, 2.0 };
            Eq("links: a wrong snr count gives nulls", null, ViewKit.TraceLinks(run, 7)[1].Back);
            Eq("links: null run", 0, ViewKit.TraceLinks(null, 7).Length);
            // non repeater: route r1 r2 r3 -> r1 r2 r3 r2 r1, turn 2
            run = new TraceRun { Hops = new[] { new byte[] { 1 }, new byte[] { 2 }, new byte[] { 3 }, new byte[] { 2 }, new byte[] { 1 } }, Turn = 2, State = TraceState.Done };
            run.Snr = new[] { 1.0, 2.0, 3.0, 4.0, 5.0, 6.0 };
            Eq("links: back of link 1 is snr 4", 5.0, ViewKit.TraceLinks(run, 7)[1].Back);
        }

        static void Routes()
        {
            var self = new SelfInfo { Name = "ME", PublicKey = Key(0xEE, 0x01), LatE6 = 41000000, LonE6 = -93000000 };
            var rep1 = C("Hill Repeater", ContactType.Repeater, 0x10, 0x01, 41500000, -93500000);
            var rep2 = C("Barn Repeater", ContactType.Repeater, 0x20, 0x02, 42000000, -94000000);
            var twinA = C("Twin A", ContactType.Repeater, 0x30, 0x03, 42100000, -94100000);
            var twinB = C("Twin B", ContactType.Repeater, 0x30, 0x04, 40000000, -90000000);
            var bob = C("Bob", ContactType.Chat, 0x40, 0x05, 0, 0);
            bob.PathLen = 3; bob.Path = new byte[] { 0x10, 0x30, 0x20 };
            var all = new List<Contact> { rep1, rep2, twinA, twinB, bob };
            List<RouteStop> r = ViewKit.ShortRoute(bob, self, all);
            Ok("route: found", r != null);
            Eq("route: self + 3 repeaters + target", 5, r.Count);
            Ok("route: first is this radio", r[0].Self && r[0].Name == "ME" && r[0].Key == self.PublicKey.Take(6).Select(x => x.ToString("X2")).Aggregate((a, b) => a + b));
            Eq("route: certain repeater name", "Hill Repeater", r[1].Name);
            Eq("route: certain repeater hash", "10", r[1].Hash);
            Ok("route: certain is no guess", !r[1].Guess);
            Ok("route: ambiguous id is a guess", r[2].Guess);
            Ok("route: ambiguous still has a name", r[2].Name != null && r[2].Hash == "30");
            Eq("route: guess prefers the nearer one", "Twin A", r[2].Name);
            Eq("route: third", "Barn Repeater", r[3].Name);
            Eq("route: target last", "Bob", r[4].Name);
            Eq("route: target key", bob.KeyHex, r[4].Key);
            Ok("route: target has no hash", r[4].Hash == null);
            Ok("route: positions travel", r[1].HasPos && Math.Abs(r[1].Lat - 41.5) < 1e-9 && !r[4].HasPos);
            var direct = C("Near", ContactType.Chat, 0x50, 0x06, 0, 0);
            direct.PathLen = 0; direct.Path = new byte[0];
            Eq("route: direct has two stops", 2, ViewKit.ShortRoute(direct, self, all).Count);
            Eq("route: unknown route is null", null, ViewKit.ShortRoute(C("Far", ContactType.Chat, 0x60, 0x07, 0, 0), self, all));
            Eq("route: null contact is null", null, ViewKit.ShortRoute(null, self, all));
            bob.Path = new byte[] { 0x99, 0x30, 0x20 };
            r = ViewKit.ShortRoute(bob, self, all);
            Ok("route: unknown id has no name but a hash", r[1].Name == null && r[1].Hash == "99" && r[1].Key == null);

            // trace nodes: repeater target ends on the target
            var run = new TraceRun();
            run.Target = rep2; run.ReachesTarget = true; run.Turn = 1;
            run.Hops = new[] { new byte[] { 0x10 }, new byte[] { 0x20 }, new byte[] { 0x10 } };
            List<RouteNode> tn = ViewKit.TraceNodes(run, self, all);
            Eq("trace nodes: self, one repeater, target", 3, tn.Count);
            Ok("trace nodes: target is last", tn[2].Contact == rep2);
            run.Target = bob; run.ReachesTarget = false; run.Turn = 1;
            run.Hops = new[] { new byte[] { 0x10 }, new byte[] { 0x20 }, new byte[] { 0x10 } };
            Eq("trace nodes: turn at last repeater", 3, ViewKit.TraceNodes(run, self, all).Count);
            Eq("trace nodes: empty run", 0, ViewKit.TraceNodes(null, self, all).Count);

            // heard: advert with a known origin, then an unknown one
            var h = new HeardPath { Hops = new[] { new byte[] { 0x10 } }, OriginKey = bob.PublicKey, PayloadType = 4, HashSize = 1 };
            List<RouteNode> hn = ViewKit.HeardNodes(h, self, all);
            Eq("heard: origin, repeater, this radio", 3, hn.Count);
            Ok("heard: origin is the contact", hn[0].Contact == bob);
            Ok("heard: this radio last", hn[2].IsSelf);
            h = new HeardPath { Hops = new byte[0][], OriginKey = Key(0x77, 0x77), PayloadType = 4, HashSize = 1 };
            hn = ViewKit.HeardNodes(h, self, all);
            Ok("heard: unknown origin is kept with its id", hn.Count == 2 && hn[0].Contact == null && hn[0].Hash != null && hn[0].Hash[0] == 0x77);
            h = new HeardPath { Hops = new[] { new byte[] { 0x10 } }, PayloadType = 2, HashSize = 1 };
            Eq("heard: no origin means no first node", 2, ViewKit.HeardNodes(h, self, all).Count);
            Eq("heard: null", 1, ViewKit.HeardNodes(null, self, all).Count);
        }

        static void Names()
        {
            Eq("type: person", "person", ViewKit.TypeName(ContactType.Chat));
            Eq("type: repeater", "repeater", ViewKit.TypeName(ContactType.Repeater));
            Eq("type: room", "room", ViewKit.TypeName(ContactType.Room));
            Eq("type: sensor", "sensor", ViewKit.TypeName(ContactType.Sensor));
            Eq("type: none", "unknown", ViewKit.TypeName(ContactType.None));
            Eq("kind: advert", "advert", ViewKit.Kind(4));
            Eq("kind: group", "channel message", ViewKit.Kind(5));
            Eq("kind: unknown", "type 12", ViewKit.Kind(12));
        }

        static void FirstSeen()
        {
            var b = new FirstSeenBook();
            var keys = new List<string> { "A", "B" };
            Ok("first seen: no baseline while syncing", !b.Observe("R1", keys, false, 1000) && !b.Knows("R1"));
            Ok("first seen: baseline seeds", b.Observe("R1", keys, true, 1000) && b.Knows("R1"));
            Eq("first seen: seeded value is 0", (uint?)0, b.Get("R1", "A"));
            Ok("first seen: nothing new, nothing changed", !b.Observe("R1", keys, true, 2000));
            keys.Add("C");
            Ok("first seen: a new node is recorded", b.Observe("R1", keys, true, 3000));
            Eq("first seen: new node has the time", (uint?)3000, b.Get("R1", "C"));
            keys.Add("D");
            Ok("first seen: also recorded while not baseline when the radio is known", b.Observe("R1", keys, false, 4000));
            Eq("first seen: D time", (uint?)4000, b.Get("R1", "D"));
            Eq("first seen: unknown key", null, b.Get("R1", "Z"));
            Eq("first seen: unknown radio", null, b.Get("R9", "A"));
            Ok("first seen: other radios are separate", b.Observe("R2", new[] { "A" }, true, 5000) && b.Get("R2", "A") == 0);
            Ok("first seen: null radio is ignored", !b.Observe(null, keys, true, 1));
            b.Load("R3", "K", 77);
            Eq("first seen: loaded value", (uint?)77, b.Get("R3", "K"));
        }
    }
}
