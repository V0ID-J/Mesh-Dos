// Self-test for RouteKit and for the demo radio's trace: overheard paths, trace plans, id matching, 10000 random frames,
// and a trace through the real DemoLink on its own thread (so this part takes a few seconds of real time).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace MeshDos
{
    public static class RouteTests
    {
        static TestLog t;

        static void Ok(string name, bool cond) { t.Check(name, cond); }
        static void Eq(string name, object expected, object actual) { t.Equal(name, expected, actual); }

        public static void Run(TestLog log)
        {
            t = log;
            Section("heard", Heard);
            Section("plan", Plan);
            Section("resolve", ResolveIds);
            Section("saved route", Saved);
            Section("fuzz", Fuzz);
            Section("demo contacts", DemoContacts);
            Section("demo trace frames", DemoTraceFrames);
            Section("demo trace end to end", DemoEndToEnd);
        }

        static void Section(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { t.Check("route test section '" + name + "' threw " + ex.GetType().Name + ": " + ex.Message, false); }
        }

        // ------------------------------------------------------------------ builders

        static byte[] Seq(int start, int n) { var b = new byte[n]; for (int i = 0; i < n; i++) b[i] = (byte)(start + i); return b; }

        static byte[] Cat(params byte[][] parts)
        {
            var o = new List<byte>();
            foreach (byte[] p in parts) o.AddRange(p);
            return o.ToArray();
        }

        /// <summary>0x88 frame: snr x4, rssi, header, [transport], path_len, path, payload.</summary>
        static byte[] Raw88(int type, int route, int pathLen, byte[] path, int payloadLen)
        {
            var o = new List<byte> { 0x88, 20, 0xA0, (byte)((type << 2) | route) };
            if (route == 0 || route == 3) o.AddRange(new byte[] { 9, 9, 9, 9 });
            o.Add((byte)pathLen);
            o.AddRange(path);
            for (int i = 0; i < payloadLen; i++) o.Add((byte)(0x40 + i));
            return o.ToArray();
        }

        static Contact C(string name, ContactType type, int b0, int b1, double lat, double lon, int pathLen, byte[] path, uint advert)
        {
            var c = new Contact();
            c.PublicKey = Seq(b1 + 10, 32); c.PublicKey[0] = (byte)b0; c.PublicKey[1] = (byte)b1;
            c.Name = name; c.Type = type; c.PathLen = (byte)pathLen; c.Path = path ?? new byte[0]; c.LastAdvert = advert;
            if (lat != 0 || lon != 0) { c.LatE6 = (int)Math.Round(lat * 1e6); c.LonE6 = (int)Math.Round(lon * 1e6); }
            return c;
        }

        static string HexIds(byte[][] ids)
        {
            if (ids == null) return "null";
            return string.Join(" ", ids.Select(i => Util.Hex(i, 0, i.Length)).ToArray());
        }

        // ------------------------------------------------------------------ overheard packets

        static void Heard()
        {
            DateTime when = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
            HeardPath h;

            // an advert that came through two repeaters
            byte[] adv = Raw88(4, 1, 2, new byte[] { 0x11, 0x22 }, 101);
            Ok("heard advert: read", RouteKit.TryHeard(adv, when, out h) && h != null);
            Eq("heard advert: payload type", 4, h.PayloadType);
            Eq("heard advert: hash size", 1, h.HashSize);
            Eq("heard advert: hops in travel order", "11 22", HexIds(h.Hops));
            Eq("heard advert: snr", 5.0, h.Snr);
            Eq("heard advert: rssi", -96, h.Rssi);
            Ok("heard advert: time kept", h.Utc == when);
            Ok("heard advert: origin key is the first 32 payload bytes", h.OriginKey != null && h.OriginKey.Length == 32 && h.OriginKey[0] == 0x40 && h.OriginKey[31] == 0x5F);

            // the payload must hold key, time, signature and a flags byte
            Ok("heard advert: 100 payload bytes give no key", RouteKit.TryHeard(Raw88(4, 1, 0, new byte[0], 100), when, out h) && h.OriginKey == null);
            Ok("heard advert: 101 payload bytes give a key", RouteKit.TryHeard(Raw88(4, 1, 0, new byte[0], 101), when, out h) && h.OriginKey != null);
            Ok("heard text: no origin key even with a long payload", RouteKit.TryHeard(Raw88(2, 1, 1, new byte[] { 5 }, 150), when, out h) && h.OriginKey == null && h.PayloadType == 2);

            // heard directly
            Ok("heard direct: no hops", RouteKit.TryHeard(Raw88(5, 1, 0, new byte[0], 10), when, out h) && h.Hops.Length == 0 && h.HashSize == 1);

            // repeats of one packet differ only in the path
            RouteKit.TryHeard(Raw88(5, 1, 1, new byte[] { 0x11 }, 19), when, out h); string fp1 = h.Fingerprint;
            RouteKit.TryHeard(Raw88(5, 1, 3, new byte[] { 0x11, 0x22, 0x33 }, 19), when, out h); string fp2 = h.Fingerprint;
            byte[] changedPacket = Raw88(5, 1, 1, new byte[] { 0x11 }, 19); changedPacket[changedPacket.Length - 1] ^= 1;
            RouteKit.TryHeard(changedPacket, when, out h);
            Ok("heard: a fingerprint has 16 characters", fp1 != null && fp1.Length == 16);
            Eq("heard: repeats of one packet share the fingerprint", fp1, fp2);
            Ok("heard: another payload has another fingerprint", h.Fingerprint != fp1);

            // bigger ids
            Ok("heard 2-byte ids", RouteKit.TryHeard(Raw88(5, 1, 0x42, new byte[] { 1, 2, 3, 4 }, 10), when, out h) && h.HashSize == 2 && HexIds(h.Hops) == "0102 0304");
            Ok("heard 3-byte ids", RouteKit.TryHeard(Raw88(5, 1, 0x81, new byte[] { 1, 2, 3 }, 10), when, out h) && h.HashSize == 3 && HexIds(h.Hops) == "010203");
            Ok("heard 63 one-byte ids", RouteKit.TryHeard(Raw88(5, 1, 63, Seq(0, 63), 5), when, out h) && h.Hops.Length == 63 && h.Hops[62][0] == 62);
            Ok("heard 32 two-byte ids (64 bytes)", RouteKit.TryHeard(Raw88(5, 1, 0x40 | 32, Seq(0, 64), 5), when, out h) && h.Hops.Length == 32);
            Ok("heard 33 two-byte ids are too many", !RouteKit.TryHeard(Raw88(5, 1, 0x40 | 33, Seq(0, 66), 5), when, out h) && h == null);
            Ok("heard 4-byte id size is not valid", !RouteKit.TryHeard(Raw88(5, 1, 0xC0 | 1, Seq(0, 4), 5), when, out h));

            // transport flood has 4 more bytes before the path
            Ok("heard transport flood", RouteKit.TryHeard(Raw88(4, 0, 1, new byte[] { 0x77 }, 101), when, out h) && HexIds(h.Hops) == "77" && h.OriginKey != null);

            // the version bits do not matter
            byte[] ver = Raw88(5, 1, 1, new byte[] { 0x33 }, 5); ver[3] |= 0xC0;
            Ok("heard: version bits ignored", RouteKit.TryHeard(ver, when, out h) && h.PayloadType == 5);

            // direct packets and traces say nothing about links
            Ok("heard: direct route is not taken", !RouteKit.TryHeard(Raw88(2, 2, 1, new byte[] { 1 }, 20), when, out h) && h == null);
            Ok("heard: transport direct route is not taken", !RouteKit.TryHeard(Raw88(2, 3, 1, new byte[] { 1 }, 20), when, out h));
            Ok("heard: trace packets are never taken", !RouteKit.TryHeard(Raw88(9, 1, 1, new byte[] { 1 }, 20), when, out h));
            Ok("heard: trace packets on the transport route are never taken", !RouteKit.TryHeard(Raw88(9, 0, 1, new byte[] { 1 }, 20), when, out h));

            // broken frames
            Ok("heard: null", !RouteKit.TryHeard(null, when, out h) && h == null);
            Ok("heard: empty", !RouteKit.TryHeard(new byte[0], when, out h));
            Ok("heard: wrong code", !RouteKit.TryHeard(Cat(new byte[] { 0x89 }, Raw88(5, 1, 0, new byte[0], 5).Skip(1).ToArray()), when, out h));
            Ok("heard: no payload after the path", !RouteKit.TryHeard(Raw88(5, 1, 2, new byte[] { 1, 2 }, 0), when, out h));
            Ok("heard: path cut short", !RouteKit.TryHeard(Raw88(5, 1, 5, new byte[] { 1, 2 }, 0), when, out h));
            Ok("heard: nothing after the header", !RouteKit.TryHeard(new byte[] { 0x88, 1, 2, 0x15 }, when, out h));
            Ok("heard: transport bytes cut short", !RouteKit.TryHeard(new byte[] { 0x88, 1, 2, 0x14, 1, 2 }, when, out h));
            Ok("heard: more than 176 bytes", !RouteKit.TryHeard(Raw88(5, 1, 0, new byte[0], 173), when, out h));
            Ok("heard: exactly 176 bytes", RouteKit.TryHeard(Raw88(5, 1, 0, new byte[0], 171), when, out h));
            for (int cut = 0; cut < adv.Length; cut++)
            {
                var part = new byte[cut]; Array.Copy(adv, part, cut);
                if (RouteKit.TryHeard(part, when, out h) && cut < 7) { Ok("heard: a frame cut to " + cut + " bytes is not a packet", false); break; }
            }
        }

        // ------------------------------------------------------------------ planning a trace

        static string PlanText(Contact c, out byte[][] hops, out int turn, out bool reaches, out string why)
        {
            bool ok = RouteKit.PlanTrace(c, out hops, out turn, out reaches, out why);
            return ok ? "ok" : "no";
        }

        static void Plan()
        {
            byte[][] hops; int turn; bool reaches; string why;

            Ok("plan: null contact", !RouteKit.PlanTrace(null, out hops, out turn, out reaches, out why) && hops == null && why.Length > 0);
            var shortKey = C("Short", ContactType.Repeater, 1, 1, 0, 0, 0, null, 1); shortKey.PublicKey = new byte[31];
            Ok("plan: key of 31 bytes", !RouteKit.PlanTrace(shortKey, out hops, out turn, out reaches, out why) && why.Length > 0);
            var noKey = C("None", ContactType.Repeater, 1, 1, 0, 0, 0, null, 1); noKey.PublicKey = null;
            Ok("plan: no key", !RouteKit.PlanTrace(noKey, out hops, out turn, out reaches, out why) && why.Length > 0);

            // unknown route
            var unk = C("Unknown", ContactType.Repeater, 0x40, 0x41, 0, 0, 0xFF, null, 1);
            Ok("plan: unknown route", !RouteKit.PlanTrace(unk, out hops, out turn, out reaches, out why) && hops == null && why.ToLowerInvariant().Contains("route"));
            var unkP = C("UnknownP", ContactType.Chat, 0x40, 0x41, 0, 0, 0xFF, null, 1);
            Ok("plan: unknown route of a person", !RouteKit.PlanTrace(unkP, out hops, out turn, out reaches, out why) && why.ToLowerInvariant().Contains("route"));

            // repeater, no hops: its own id only
            var r0 = C("R0", ContactType.Repeater, 0xA1, 0xA2, 0, 0, 0, null, 1);
            Ok("plan: repeater with 0 hops", RouteKit.PlanTrace(r0, out hops, out turn, out reaches, out why) && HexIds(hops) == "A1" && turn == 0 && reaches && why == "");
            var r0b = C("R0b", ContactType.Repeater, 0xA1, 0xA2, 0, 0, 0x40, null, 1);
            Ok("plan: repeater with 0 hops and a 2-byte route size uses 2 bytes", RouteKit.PlanTrace(r0b, out hops, out turn, out reaches, out why) && HexIds(hops) == "A1A2" && turn == 0);
            var r0c = C("R0c", ContactType.Repeater, 0xA1, 0xA2, 0, 0, 0x80, null, 1);
            Ok("plan: repeater with 0 hops and a 3-byte route size uses 2 bytes", RouteKit.PlanTrace(r0c, out hops, out turn, out reaches, out why) && HexIds(hops) == "A1A2");

            // repeater, two hops: r1 r2 target r2 r1
            var r2 = C("R2", ContactType.Repeater, 0xB1, 0xB2, 0, 0, 2, new byte[] { 0x11, 0x22 }, 1);
            Ok("plan: repeater with 2 hops", RouteKit.PlanTrace(r2, out hops, out turn, out reaches, out why) && HexIds(hops) == "11 22 B1 22 11" && turn == 2 && reaches);
            foreach (ContactType ty in new ContactType[] { ContactType.Room, ContactType.Sensor })
            {
                var x = C("X", ty, 0xB1, 0xB2, 0, 0, 1, new byte[] { 0x11 }, 1);
                x.PathLen = 1;
                Ok("plan: " + ty + " turns at the last repeater", RouteKit.PlanTrace(x, out hops, out turn, out reaches, out why) && HexIds(hops) == "11" && turn == 0 && !reaches);
            }

            // ids of 2 bytes, and of 3 bytes cut to 2
            var r2b = C("R2b", ContactType.Repeater, 0xB1, 0xB2, 0, 0, 0x40 | 2, new byte[] { 1, 2, 3, 4 }, 1);
            Ok("plan: 2-byte ids", RouteKit.PlanTrace(r2b, out hops, out turn, out reaches, out why) && HexIds(hops) == "0102 0304 B1B2 0304 0102" && turn == 2);
            var r2c = C("R2c", ContactType.Repeater, 0xB1, 0xB2, 0, 0, 0x80 | 2, new byte[] { 1, 2, 3, 4, 5, 6 }, 1);
            Ok("plan: 3-byte ids become 2 bytes", RouteKit.PlanTrace(r2c, out hops, out turn, out reaches, out why) && HexIds(hops) == "0102 0405 B1B2 0405 0102" && turn == 2 && hops.All(i => i.Length == 2));

            // people: turn at the last repeater
            var p3 = C("P3", ContactType.Chat, 0xC1, 0xC2, 0, 0, 3, new byte[] { 0x11, 0x22, 0x33 }, 1);
            Ok("plan: person with 3 hops", RouteKit.PlanTrace(p3, out hops, out turn, out reaches, out why) && HexIds(hops) == "11 22 33 22 11" && turn == 2 && !reaches);
            var p1 = C("P1", ContactType.Chat, 0xC1, 0xC2, 0, 0, 1, new byte[] { 0x11 }, 1);
            Ok("plan: person with 1 hop", RouteKit.PlanTrace(p1, out hops, out turn, out reaches, out why) && HexIds(hops) == "11" && turn == 0 && !reaches);
            var p0 = C("P0", ContactType.Chat, 0xC1, 0xC2, 0, 0, 0, null, 1);
            Ok("plan: person with 0 hops has nothing to trace", !RouteKit.PlanTrace(p0, out hops, out turn, out reaches, out why) && hops == null && why.ToLowerInvariant().Contains("nothing to trace"));
            var pn = C("PN", ContactType.None, 0xC1, 0xC2, 0, 0, 2, new byte[] { 0x11, 0x22 }, 1);
            Ok("plan: type none counts as a person", RouteKit.PlanTrace(pn, out hops, out turn, out reaches, out why) && HexIds(hops) == "11 22 11" && !reaches);
            var pw = C("PW", ContactType.Chat, 0xC1, 0xC2, 0, 0, 0x80 | 2, new byte[] { 1, 2, 3, 4, 5, 6 }, 1);
            Ok("plan: person with 3-byte ids", RouteKit.PlanTrace(pw, out hops, out turn, out reaches, out why) && HexIds(hops) == "0102 0405 0102" && turn == 1);

            // limits: fewer than 64 ids, and the answer has to fit in 176 bytes
            Ok("plan: repeater with 31 hops is 63 ids", RouteKit.PlanTrace(C("L", ContactType.Repeater, 1, 2, 0, 0, 31, Seq(0, 31), 1), out hops, out turn, out reaches, out why) && hops.Length == 63 && turn == 31);
            Ok("plan: repeater with 32 hops is too long", !RouteKit.PlanTrace(C("L", ContactType.Repeater, 1, 2, 0, 0, 32, Seq(0, 32), 1), out hops, out turn, out reaches, out why) && hops == null && why.ToLowerInvariant().Contains("too long"));
            Ok("plan: person with 32 hops is 63 ids", RouteKit.PlanTrace(C("L", ContactType.Chat, 1, 2, 0, 0, 32, Seq(0, 32), 1), out hops, out turn, out reaches, out why) && hops.Length == 63);
            Ok("plan: person with 33 hops is too long", !RouteKit.PlanTrace(C("L", ContactType.Chat, 1, 2, 0, 0, 33, Seq(0, 33), 1), out hops, out turn, out reaches, out why) && why.ToLowerInvariant().Contains("too long"));
            Ok("plan: 26 hops of 2 bytes still fit", RouteKit.PlanTrace(C("L", ContactType.Repeater, 1, 2, 0, 0, 0x40 | 26, Seq(0, 52), 1), out hops, out turn, out reaches, out why) && hops.Length == 53);
            Ok("plan: 27 hops of 2 bytes do not", !RouteKit.PlanTrace(C("L", ContactType.Repeater, 1, 2, 0, 0, 0x40 | 27, Seq(0, 54), 1), out hops, out turn, out reaches, out why));
            Ok("plan: 63 hops are too long", !RouteKit.PlanTrace(C("L", ContactType.Chat, 1, 2, 0, 0, 63, Seq(0, 63), 1), out hops, out turn, out reaches, out why));

            // broken saved routes
            Ok("plan: id size 4 is not valid", !RouteKit.PlanTrace(C("B", ContactType.Repeater, 1, 2, 0, 0, 0xC0 | 1, Seq(0, 4), 1), out hops, out turn, out reaches, out why) && why.Length > 0);
            Ok("plan: path shorter than announced", !RouteKit.PlanTrace(C("B", ContactType.Repeater, 1, 2, 0, 0, 3, new byte[] { 1, 2 }, 1), out hops, out turn, out reaches, out why) && why.Length > 0);
            var np = C("B", ContactType.Repeater, 1, 2, 0, 0, 2, null, 1); np.Path = null;
            Ok("plan: no path bytes", !RouteKit.PlanTrace(np, out hops, out turn, out reaches, out why) && why.Length > 0);

            // every plan can be sent and its answer fits one frame
            bool allFit = true;
            var kinds = new ContactType[] { ContactType.Chat, ContactType.Repeater, ContactType.Room, ContactType.Sensor, ContactType.None };
            for (int size = 1; size <= 3; size++)
                for (int count = 0; count <= 40; count++)
                    foreach (ContactType ty in kinds)
                    {
                        var c = C("F", ty, 7, 8, 0, 0, ((size - 1) << 6) | count, Seq(1, count * size), 1);
                        if (!RouteKit.PlanTrace(c, out hops, out turn, out reaches, out why)) continue;
                        int id = hops[0].Length;
                        var ids = new byte[hops.Length * id];
                        for (int i = 0; i < hops.Length; i++) Array.Copy(hops[i], 0, ids, i * id, id);
                        try
                        {
                            byte[] cmd = Proto.TraceRoute(1, id == 1 ? 0 : 1, ids);
                            if (12 + ids.Length + hops.Length + 1 > Proto.MaxFrame || turn < 0 || turn >= hops.Length) allFit = false;
                        }
                        catch (ArgumentException) { allFit = false; }
                    }
            Ok("plan: every plan builds a command and its reply fits 176 bytes", allFit);
        }

        // ------------------------------------------------------------------ matching ids to contacts

        static void ResolveIds()
        {
            // positions: Des Moines is "this radio"
            var self = new SelfInfo(); self.LatE6 = 41600000; self.LonE6 = -93610000;
            RouteNode me = RouteKit.SelfNode(self);
            Ok("resolve: self node", me.IsSelf && me.HasPos && Math.Abs(me.Lat - 41.6) < 1e-9 && me.Contact == null && me.Hash == null);
            Ok("resolve: self without a position", !RouteKit.SelfNode(new SelfInfo()).HasPos && !RouteKit.SelfNode(null).HasPos && RouteKit.SelfNode(null).IsSelf);

            var ames = C("Ames", ContactType.Repeater, 0x11, 1, 42.03, -93.63, 0, null, 100);
            var cedar = C("Cedar Rapids", ContactType.Repeater, 0x22, 1, 41.98, -91.67, 0, null, 100);
            var kc = C("Kansas City", ContactType.Repeater, 0x22, 2, 39.10, -94.58, 0, null, 100);
            var dav = C("Davenport", ContactType.Repeater, 0x33, 1, 41.52, -90.58, 0, null, 100);
            var all = new List<Contact> { ames, cedar, kc, dav };

            // one match: certain
            List<RouteNode> r = RouteKit.Resolve(new byte[][] { new byte[] { 0x11 } }, me, null, all);
            Ok("resolve: unique id", r.Count == 2 && r[0] == me && r[1].Contact == ames && r[1].Matches == 1 && r[1].HasPos && Math.Abs(r[1].Lat - 42.03) < 1e-9 && Util.Hex(r[1].Hash, 0, 1) == "11");

            // nobody
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x99 } }, me, null, all);
            Ok("resolve: unknown id", r[1].Contact == null && r[1].Matches == 0 && !r[1].HasPos);

            // two repeaters share the id: the one near the next certain node wins, and the doubt stays visible
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x11 }, new byte[] { 0x22 }, new byte[] { 0x33 } }, me, null, all);
            Ok("resolve: ambiguous id between Ames and Davenport picks Cedar Rapids", r[2].Matches == 2 && r[2].Contact == cedar && r[2].HasPos);
            Ok("resolve: the neighbours stay certain", r[1].Matches == 1 && r[3].Matches == 1 && r[3].Contact == dav);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x22 } }, me, RouteKit.ContactNode(kc), all);
            Ok("resolve: the end node decides when it is the next certain one", r.Count == 3 && r[1].Contact == kc && r[1].Matches == 2 && r[2].Contact == kc);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x22 } }, me, RouteKit.ContactNode(dav), all);
            Ok("resolve: Davenport at the end points to Cedar Rapids", r[1].Contact == cedar && r[1].Matches == 2);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x22 } }, null, RouteKit.ContactNode(kc), all);
            Ok("resolve: first may be null", r.Count == 2 && r[0].Contact == kc && r[0].Matches == 2);

            // the previous node counts too, also when it was itself a guess
            var a1 = C("A1", ContactType.Repeater, 0x55, 1, 45.0, -100.0, 0, null, 100);
            var a2 = C("A2", ContactType.Repeater, 0x55, 2, 41.7, -93.0, 0, null, 100);
            var b1 = C("B1", ContactType.Repeater, 0x66, 1, 45.1, -100.1, 0, null, 100);
            var b2 = C("B2", ContactType.Repeater, 0x66, 2, 41.8, -92.8, 0, null, 100);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x55 }, new byte[] { 0x66 } }, me, null, new List<Contact> { a1, a2, b1, b2 });
            Ok("resolve: two doubtful ids in a row follow the radio", r[1].Contact == a2 && r[2].Contact == b2 && r[1].Matches == 2 && r[2].Matches == 2);

            // no positions: the most recently heard
            var o1 = C("Old", ContactType.Repeater, 0x77, 1, 0, 0, 0, null, 100);
            var o2 = C("New", ContactType.Repeater, 0x77, 2, 0, 0, 0, null, 900);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x77 } }, me, null, new List<Contact> { o1, o2 });
            Ok("resolve: without positions the newest advert wins", r[1].Contact == o2 && r[1].Matches == 2 && !r[1].HasPos);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x77 } }, null, null, new List<Contact> { o2, o1 });
            Ok("resolve: list order does not matter", r[0].Contact == o2);
            // neighbours without position do not help either
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x77 } }, RouteKit.SelfNode(null), null, new List<Contact> { o1, o2 });
            Ok("resolve: a radio without a position does not help", r[1].Contact == o2);
            // a candidate with a position beats one without when there is a neighbour to measure against
            var p1 = C("Placed", ContactType.Repeater, 0x78, 1, 41.7, -93.5, 0, null, 10);
            var p2 = C("Unplaced", ContactType.Repeater, 0x78, 2, 0, 0, 0, null, 999);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x78 } }, me, null, new List<Contact> { p1, p2 });
            Ok("resolve: a known position beats a newer advert", r[1].Contact == p1 && r[1].Matches == 2);

            // repeaters, rooms and sensors first; people only when none of those fit
            var rep = C("Rep", ContactType.Repeater, 0x88, 1, 41.0, -92.0, 0, null, 10);
            var person = C("Person", ContactType.Chat, 0x88, 2, 41.0, -92.0, 0, null, 900);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x88 } }, me, null, new List<Contact> { person, rep });
            Ok("resolve: a repeater is preferred over a person", r[1].Contact == rep && r[1].Matches == 1);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x88 } }, me, null, new List<Contact> { person });
            Ok("resolve: a person is used when no repeater fits", r[1].Contact == person && r[1].Matches == 2);
            var person2 = C("Person2", ContactType.Chat, 0x88, 3, 0, 0, 0, null, 50);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x88 } }, me, null, new List<Contact> { person2, person });
            Ok("resolve: two people are a guess", r[1].Matches == 2 && r[1].Contact == person);
            var room = C("Room", ContactType.Room, 0x99, 1, 41.0, -92.0, 0, null, 10);
            var sensor = C("Sensor", ContactType.Sensor, 0x99, 2, 41.1, -92.0, 0, null, 10);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x99 } }, me, null, new List<Contact> { room, sensor, person });
            Ok("resolve: rooms and sensors count as repeaters", r[1].Matches == 2 && (r[1].Contact == room || r[1].Contact == sensor));

            // a contact without a 32-byte key is never matched
            var bad = C("Bad", ContactType.Repeater, 0xAA, 1, 41.0, -92.0, 0, null, 10); bad.PublicKey = new byte[31]; bad.PublicKey[0] = 0xAA;
            var nokey = C("NoKey", ContactType.Repeater, 0xAA, 2, 41.0, -92.0, 0, null, 10); nokey.PublicKey = null;
            var longKey = C("Long", ContactType.Repeater, 0xAA, 3, 41.0, -92.0, 0, null, 10); longKey.PublicKey = new byte[33]; longKey.PublicKey[0] = 0xAA;
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0xAA } }, me, null, new List<Contact> { bad, nokey, longKey, null });
            Ok("resolve: contacts without a 32-byte key never match", r[1].Matches == 0 && r[1].Contact == null);

            // longer ids tell contacts apart
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x22, 0x02 } }, me, null, all);
            Ok("resolve: a 2-byte id picks one of two", r[1].Contact == kc && r[1].Matches == 1);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x22, 0x07 } }, me, null, all);
            Ok("resolve: a 2-byte id nobody has", r[1].Matches == 0);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x22, 0x02, 0x0A } }, me, null, all);
            Ok("resolve: 3-byte ids compare the first 3 bytes", r[1].Matches == 0 && RouteKit.Resolve(new byte[][] { new byte[] { 0x22, 0x02, 0x0E } }, me, null, all)[1].Matches == 1);

            // odd input
            r = RouteKit.Resolve(null, me, RouteKit.ContactNode(ames), all);
            Ok("resolve: no hops gives first and last", r.Count == 2 && r[0] == me && r[1].Contact == ames);
            r = RouteKit.Resolve(new byte[0][], null, null, all);
            Ok("resolve: nothing at all gives an empty list", r != null && r.Count == 0);
            r = RouteKit.Resolve(new byte[][] { null, new byte[0] }, me, null, all);
            Ok("resolve: null and empty ids match nobody", r.Count == 3 && r[1].Matches == 0 && r[2].Matches == 0);
            r = RouteKit.Resolve(new byte[][] { new byte[] { 0x11 } }, me, null, null);
            Ok("resolve: no contact list", r.Count == 2 && r[1].Matches == 0);
            byte[] keep = { 0x11 };
            r = RouteKit.Resolve(new byte[][] { keep }, me, null, all);
            keep[0] = 0x00;
            Ok("resolve: the hash is a copy", Util.Hex(r[1].Hash, 0, 1) == "11");
            Ok("resolve: contact node", RouteKit.ContactNode(ames).Matches == 1 && RouteKit.ContactNode(ames).Contact == ames && RouteKit.ContactNode(ames).Hash == null && RouteKit.ContactNode(o1).HasPos == false);
            Ok("resolve: null contact node", RouteKit.ContactNode(null).Contact == null && RouteKit.ContactNode(null).Matches == 0);
        }

        static void Saved()
        {
            var self = new SelfInfo(); self.LatE6 = 41600000; self.LonE6 = -93610000;
            var rep = C("Hop", ContactType.Repeater, 0x11, 1, 42.0, -93.0, 0, null, 100);
            var target = C("Target", ContactType.Chat, 0x44, 1, 40.8, -96.7, 2, new byte[] { 0x11, 0x77 }, 100);
            var list = new List<Contact> { rep, target };
            List<RouteNode> n = RouteKit.SavedRoute(target, self, list);
            Ok("saved route: self, two hops, target", n != null && n.Count == 4 && n[0].IsSelf && n[1].Contact == rep && n[2].Matches == 0 && n[3].Contact == target);
            Ok("saved route: target has no hash, hops have", n[3].Hash == null && n[1].Hash.Length == 1);
            var direct = C("Direct", ContactType.Chat, 0x45, 1, 40.8, -96.7, 0, null, 100);
            n = RouteKit.SavedRoute(direct, self, list);
            Ok("saved route: direct is self and target", n != null && n.Count == 2 && n[0].IsSelf && n[1].Contact == direct);
            Ok("saved route: unknown route is null", RouteKit.SavedRoute(C("U", ContactType.Chat, 0x46, 1, 0, 0, 0xFF, null, 1), self, list) == null);
            Ok("saved route: null contact is null", RouteKit.SavedRoute(null, self, list) == null);
            Ok("saved route: short path is null", RouteKit.SavedRoute(C("S", ContactType.Chat, 0x47, 1, 0, 0, 3, new byte[] { 1 }, 1), self, list) == null);
            Ok("saved route: bad id size is null", RouteKit.SavedRoute(C("S", ContactType.Chat, 0x47, 1, 0, 0, 0xC1, new byte[] { 1, 2, 3, 4 }, 1), self, list) == null);
            n = RouteKit.SavedRoute(C("W", ContactType.Chat, 0x48, 1, 0, 0, 0x81, new byte[] { 0x11, 0x01, 0x0D }, 1), self, list);
            Ok("saved route: 3-byte ids keep all 3 bytes for matching", n != null && n.Count == 3 && n[1].Hash.Length == 3 && n[1].Contact == rep);
            n = RouteKit.SavedRoute(target, null, null);
            Ok("saved route: no self and no list", n != null && n.Count == 4 && n[0].IsSelf && !n[0].HasPos && n[1].Matches == 0);
        }

        // ------------------------------------------------------------------ random input

        static void Fuzz()
        {
            var rnd = new Random(20261215);
            int bad = 0, heard = 0, trace = 0, plans = 0;
            string first = "";
            DateTime when = DateTime.UtcNow;
            for (int n = 0; n < 10000; n++)
            {
                byte[] f;
                int kind = rnd.Next(6);
                if (kind == 0) { f = new byte[rnd.Next(0, 200)]; rnd.NextBytes(f); }
                else if (kind == 1)
                {
                    // a plausible 0x89
                    int exp = rnd.Next(0, 4), size = 1 << exp, ids = rnd.Next(0, 70);
                    int bytes = ids * size;
                    f = new byte[12 + bytes + ids + 1 + rnd.Next(-1, 2)];
                    rnd.NextBytes(f);
                    f[0] = 0x89; if (f.Length > 3) { f[2] = (byte)bytes; f[3] = (byte)((f[3] & 0xFC) | exp); }
                }
                else if (kind == 2)
                {
                    // a plausible 0x88
                    int route = rnd.Next(4), size = rnd.Next(1, 5), count = rnd.Next(0, 64);
                    f = new byte[3 + 1 + (route == 0 || route == 3 ? 4 : 0) + 1 + count * size + rnd.Next(0, 130)];
                    rnd.NextBytes(f);
                    f[0] = 0x88; f[3] = (byte)((f[3] & 0xFC) | route);
                    int pi = 4 + (route == 0 || route == 3 ? 4 : 0);
                    if (pi < f.Length) f[pi] = (byte)(((size - 1) << 6) | count);
                }
                else if (kind == 3) { f = null; }
                else if (kind == 4) { f = new byte[rnd.Next(0, 6)]; rnd.NextBytes(f); if (f.Length > 0) f[0] = (byte)(rnd.Next(2) == 0 ? 0x88 : 0x89); }
                else { f = new byte[rnd.Next(150, 400)]; rnd.NextBytes(f); f[0] = (byte)(0x88 + rnd.Next(2)); }
                try
                {
                    uint tag; int sz; byte[][] ids; double[] snr; HeardPath h;
                    if (RouteKit.TryHeard(f, when, out h))
                    {
                        heard++;
                        if (h == null || h.Hops == null || h.HashSize < 1 || h.HashSize > 3 || h.Hops.Length * h.HashSize > 64) throw new InvalidOperationException("bad heard path");
                        foreach (byte[] x in h.Hops) if (x.Length != h.HashSize) throw new InvalidOperationException("bad hop");
                    }
                    else if (h != null) throw new InvalidOperationException("false with a result");
                    if (Proto.TryTrace(f, out tag, out sz, out ids, out snr))
                    {
                        trace++;
                        if (ids.Length == 0 || snr.Length != ids.Length + 1 || f.Length != 12 + ids.Length * sz + ids.Length + 1) throw new InvalidOperationException("bad trace");
                    }
                    else if (ids != null || snr != null) throw new InvalidOperationException("false with a result");
                    Proto.Describe(f, false); Proto.Describe(f, true);
                    // random contacts through the planner
                    var c = new Contact();
                    c.Type = (ContactType)rnd.Next(0, 6);
                    c.PathLen = (byte)rnd.Next(256);
                    c.PublicKey = rnd.Next(5) == 0 ? new byte[rnd.Next(0, 40)] : Seq(rnd.Next(256), 32);
                    c.Path = rnd.Next(8) == 0 ? null : Seq(rnd.Next(256), rnd.Next(0, 70));
                    byte[][] hops; int turn; bool reaches; string why;
                    if (RouteKit.PlanTrace(c, out hops, out turn, out reaches, out why)) { plans++; if (hops.Length > 63 || turn < 0 || turn >= hops.Length) throw new InvalidOperationException("bad plan"); }
                    else if (hops != null || why.Length == 0) throw new InvalidOperationException("bad refusal");
                    RouteKit.Resolve(hops, RouteKit.SelfNode(null), RouteKit.ContactNode(c), new List<Contact> { c });
                    RouteKit.SavedRoute(c, null, new List<Contact> { c });
                }
                catch (Exception ex) { bad++; if (first.Length == 0) first = ex.GetType().Name + ": " + ex.Message + " (case " + n + ")"; }
            }
            Ok("fuzz: 10000 random frames and contacts never throw" + (bad > 0 ? " (" + first + ")" : ""), bad == 0);
            Ok("fuzz: some random frames were accepted as heard paths (" + heard + ")", heard > 100);
            Ok("fuzz: some random frames were accepted as traces (" + trace + ")", trace > 100);
            Ok("fuzz: some random contacts could be planned (" + plans + ")", plans > 100);
        }

        // ------------------------------------------------------------------ the demo radio

        sealed class Raw
        {
            public readonly DemoLink L = new DemoLink();
            public readonly List<byte[]> Frames = new List<byte[]>();
            public readonly List<long> Times = new List<long>();
            readonly Stopwatch sw = Stopwatch.StartNew();
            volatile bool open;

            public Raw()
            {
                L.FrameReceived += delegate(byte[] f) { lock (Frames) { Frames.Add(f); Times.Add(sw.ElapsedMilliseconds); } };
                L.StateChanged += delegate(LinkState s, string text) { if (s == LinkState.Open) open = true; };
            }

            public bool Start() { L.Open(); return Wait(delegate { return open; }, 4000); }
            public long Now() { return sw.ElapsedMilliseconds; }
            public int Count() { lock (Frames) return Frames.Count; }

            public bool Wait(Func<bool> cond, int ms)
            {
                long end = sw.ElapsedMilliseconds + ms;
                while (sw.ElapsedMilliseconds < end) { if (cond()) return true; Thread.Sleep(5); }
                return cond();
            }

            /// <summary>Frames that arrived after index 'from' with this code.</summary>
            public List<byte[]> Since(int from, byte code)
            {
                var r = new List<byte[]>();
                lock (Frames) for (int i = from; i < Frames.Count; i++) if (Frames[i][0] == code) r.Add(Frames[i]);
                return r;
            }

            public long TimeOf(int from, byte code)
            {
                lock (Frames) for (int i = from; i < Frames.Count; i++) if (Frames[i][0] == code) return Times[i];
                return -1;
            }

            public List<Contact> Contacts()
            {
                int from = Count();
                L.Send(new byte[] { 4 });
                Wait(delegate { return Since(from, 4).Count > 0; }, 4000);
                var r = new List<Contact>();
                foreach (byte[] f in Since(from, 3)) { Contact c; if (Proto.TryContact(f, out c)) r.Add(c); }
                return r;
            }
        }

        static List<Contact> DemoList;

        static void DemoContacts()
        {
            var raw = new Raw();
            try
            {
                Ok("demo: the link opens", raw.Start());
                List<Contact> cs = raw.Contacts();
                DemoList = cs;
                Eq("demo: contacts (the bigger demo mesh)", 40, cs.Count);
                Func<string, Contact> by = delegate(string n) { return cs.FirstOrDefault(c => c.Name == n); };
                Ok("demo: names that tests and the capture script rely on", by("Nick (KC)") != null && by("José (Peoria)") != null && by("Cedar Rapids Rptr") != null && by("Sam 😄 Springfield") != null && by("Zoë in Fargo") != null && by("Prairie Chat Room") != null);
                Ok("demo: types are kept", by("Cedar Rapids Rptr").Type == ContactType.Repeater && by("Prairie Chat Room").Type == ContactType.Room && by("WX Station Kearney").Type == ContactType.Sensor && by("Nick (KC)").Type == ContactType.Chat);
                Eq("demo: Cedar Rapids Rptr is direct", 0, by("Cedar Rapids Rptr").Hops);
                Eq("demo: Lakeshore Lou has no route", -1, by("Lakeshore Lou").Hops);
                Eq("demo: Priya K has 4 hops", 4, by("Priya K").Hops);
                Eq("demo: first key bytes are all different", cs.Count, cs.Select(c => c.PublicKey[0]).Distinct().Count());
                int reps = cs.Count(c => c.Type == ContactType.Repeater);
                Ok("demo: 24 new repeaters were added (" + reps + " repeaters in all)", reps >= 4 + 24 && reps <= 4 + 24);
                Ok("demo: every repeater has a position", cs.Where(c => c.Type == ContactType.Repeater).All(c => c.LatE6 != 0 && c.LonE6 != 0));
                string[] nb = { "Davenport", "Council Bluffs", "Bethany", "Kirksville", "Albert Lea", "Rochester", "Madison" };
                int found = nb.Count(n => cs.Any(c => c.Type == ContactType.Repeater && c.Name.StartsWith(n)));
                Eq("demo: repeaters in the neighbouring states", nb.Length, found);
                Ok("demo: one of them uses 2-byte ids", cs.Any(c => c.PathLen != 0xFF && (c.PathLen >> 6) == 1));

                // saved routes follow the map
                var self = new SelfInfo(); self.LatE6 = 41600000; self.LonE6 = -93610000;
                int hopsTotal = 0, unknown = 0, ambiguous = 0, far = 0, routes = 0;
                foreach (Contact c in cs)
                {
                    List<RouteNode> n = RouteKit.SavedRoute(c, self, cs);
                    if (n == null) continue;
                    routes++;
                    bool placed = c.LatE6 != 0 || c.LonE6 != 0;
                    for (int i = 1; i < n.Count - 1; i++)
                    {
                        hopsTotal++;
                        if (n[i].Matches == 0) { unknown++; continue; }
                        if (n[i].Matches > 1) ambiguous++;
                        if (n[i].Contact.Type == ContactType.Chat) far += 100;       // a person as a repeater makes no sense
                        if (placed && n[i].HasPos)
                        {
                            double d0 = RouteKit.Km(41.6, -93.61, c.LatE6 / 1e6, c.LonE6 / 1e6);
                            double d1 = RouteKit.Km(41.6, -93.61, n[i].Lat, n[i].Lon) + RouteKit.Km(n[i].Lat, n[i].Lon, c.LatE6 / 1e6, c.LonE6 / 1e6);
                            if (d1 > 1.6 * d0 + 300) far++;
                        }
                    }
                }
                Ok("demo: saved routes exist (" + routes + ")", routes >= 15);
                Ok("demo: every known hop is a repeater, room or sensor, and lies on the way (" + far + " wrong)", far == 0);
                Ok("demo: no first byte is shared, so no id is ambiguous", ambiguous == 0);
                Ok("demo: about one hop in twelve is unknown (" + unknown + " of " + hopsTotal + ")", unknown >= 1 && unknown * 4 <= hopsTotal);
                Ok("demo: routes have hops to resolve", hopsTotal >= 30);
            }
            finally { raw.L.Dispose(); }
        }

        static byte[] TraceCmd(uint tag, int exp, params byte[] ids) { return Proto.TraceRoute(tag, exp, ids); }

        static void DemoTraceFrames()
        {
            if (DemoList == null) { Ok("demo trace: needs the contact list", false); return; }
            int savedLoss = DemoLink.TraceLossOneIn;
            DemoLink.TraceLossOneIn = 0;
            var raw = new Raw();
            try
            {
                Ok("demo trace: the link opens", raw.Start());
                Contact ames = DemoList.First(c => c.Name == "Hilltop Repeater Ames");
                Contact cb = DemoList.First(c => c.Name == "Council Bluffs Rptr");
                Contact dana = DemoList.First(c => c.Name == "Dana - Dubuque");
                byte a = ames.PublicKey[0], b = cb.PublicKey[0];

                // one repeater there and back
                int from = raw.Count();
                long t0 = raw.Now();
                raw.L.Send(TraceCmd(0x01020304, 0, a));
                Ok("demo trace: SENT reply", raw.Wait(delegate { return raw.Since(from, 6).Count > 0; }, 2000));
                bool fl; uint ack, est;
                Ok("demo trace: SENT carries the tag and a timeout", Proto.TrySent(raw.Since(from, 6)[0], out fl, out ack, out est) && !fl && ack == 0x01020304 && est > 500 && est < 20000);
                Ok("demo trace: the answer comes", raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 3000));
                long dOne = raw.TimeOf(from, 0x89) - raw.TimeOf(from, 6);
                uint tag; int sz; byte[][] ids; double[] snr;
                Ok("demo trace: the push is a valid trace result", Proto.TryTrace(raw.Since(from, 0x89)[0], out tag, out sz, out ids, out snr) && tag == 0x01020304 && sz == 1 && ids.Length == 1 && ids[0][0] == a && snr.Length == 2);
                Ok("demo trace: SNR values are within -7.25 and +12", snr.All(s => s >= -7.25 && s <= 12));
                Ok("demo trace: about 350 ms for one node (" + dOne + " ms)", dOne >= 200 && dOne <= 1000);
                Ok("demo trace: a near node is heard well", snr[0] > 3 && snr[1] > 3);
                double nearSnr = snr[0];

                // a far node is heard worse
                from = raw.Count();
                raw.L.Send(TraceCmd(7, 0, b));
                Ok("demo trace: far node answers", raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 3000) && Proto.TryTrace(raw.Since(from, 0x89)[0], out tag, out sz, out ids, out snr));
                Ok("demo trace: a far node is heard worse than a near one (" + snr[0] + " against " + nearSnr + ")", snr[0] < nearSnr - 5 && snr.All(s => s >= -7.25 && s <= 12));

                // three nodes take longer
                from = raw.Count();
                raw.L.Send(TraceCmd(8, 0, a, b, a));
                Ok("demo trace: 3 nodes answer", raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 4000));
                long dThree = raw.TimeOf(from, 0x89) - raw.TimeOf(from, 6);
                Ok("demo trace: about 350 ms per node (" + dThree + " ms)", dThree >= 750 && dThree <= 1700);
                Ok("demo trace: 3 ids, 4 snr values", Proto.TryTrace(raw.Since(from, 0x89)[0], out tag, out sz, out ids, out snr) && ids.Length == 3 && snr.Length == 4 && tag == 8);

                // 2-byte ids
                from = raw.Count();
                raw.L.Send(TraceCmd(9, 1, a, ames.PublicKey[1]));
                Ok("demo trace: 2-byte ids work", raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 3000) && Proto.TryTrace(raw.Since(from, 0x89)[0], out tag, out sz, out ids, out snr) && sz == 2 && ids.Length == 1);
                from = raw.Count();
                raw.L.Send(TraceCmd(10, 1, a, (byte)(ames.PublicKey[1] ^ 0x55)));
                Ok("demo trace: a 2-byte id that does not fit gets no answer", raw.Wait(delegate { return raw.Since(from, 6).Count > 0; }, 2000) && !raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 1000));

                // a chat radio does not pass a trace on
                from = raw.Count();
                raw.L.Send(TraceCmd(11, 0, dana.PublicKey[0]));
                Ok("demo trace: a chat radio does not forward (SENT, then silence)", raw.Wait(delegate { return raw.Since(from, 6).Count > 0; }, 2000) && !raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 900));
                // a path through a node that does not forward breaks too
                from = raw.Count();
                raw.L.Send(TraceCmd(12, 0, a, dana.PublicKey[0], a));
                Ok("demo trace: one chat radio on the path stops the trace", raw.Wait(delegate { return raw.Since(from, 6).Count > 0; }, 2000) && !raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 900));

                // an id nobody has
                byte nobody = 0;
                for (int i = 1; i < 256; i++) if (!DemoList.Any(c => c.PublicKey[0] == i)) { nobody = (byte)i; break; }
                from = raw.Count();
                raw.L.Send(TraceCmd(13, 0, nobody));
                Ok("demo trace: an unknown id gets no answer", raw.Wait(delegate { return raw.Since(from, 6).Count > 0; }, 2000) && !raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 900));

                // lost
                DemoLink.TraceLossOneIn = 1;
                from = raw.Count();
                raw.L.Send(TraceCmd(14, 0, a));
                Ok("demo trace: a lost trace still gets SENT, but no answer", raw.Wait(delegate { return raw.Since(from, 6).Count > 0; }, 2000) && !raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 900));
                DemoLink.TraceLossOneIn = 0;

                // about one in eight is lost with the normal setting
                DemoLink.TraceLossOneIn = 8;
                int start = raw.Count();
                for (int i = 0; i < 160; i++) raw.L.Send(TraceCmd((uint)(100 + i), 0, a));
                raw.Wait(delegate { return raw.Since(start, 6).Count >= 160; }, 5000);
                raw.Wait(delegate { return false; }, 1000);
                int sent = raw.Since(start, 6).Count, answered = raw.Since(start, 0x89).Count, lost = sent - answered;
                Ok("demo trace: about one in eight is lost (" + lost + " of " + sent + ")", sent == 160 && lost >= 8 && lost <= 40);
                DemoLink.TraceLossOneIn = 0;

                // malformed commands
                from = raw.Count();
                raw.L.Send(new byte[] { 36, 1, 0, 0, 0, 0, 0, 0, 0, 0 });
                Ok("demo trace: no ids is refused", raw.Wait(delegate { return raw.Since(from, 1).Count > 0; }, 2000));
                from = raw.Count();
                raw.L.Send(new byte[] { 36, 1, 0, 0, 0, 0, 0, 0, 0, 1, 1, 2, 3 });
                Ok("demo trace: 3 bytes of 2-byte ids is refused", raw.Wait(delegate { return raw.Since(from, 1).Count > 0; }, 2000) && raw.Since(from, 1)[0][1] == 6);
                from = raw.Count();
                raw.L.Send(Cat(new byte[] { 36, 1, 0, 0, 0, 0, 0, 0, 0, 0 }, new byte[100]));
                Ok("demo trace: 100 one-byte ids are refused as the firmware does", raw.Wait(delegate { return raw.Since(from, 1).Count > 0; }, 2000) && raw.Since(from, 1)[0][1] == 6);
                // 60 two-byte ids are allowed, but the answer (193 bytes) would not fit one frame: SENT, then silence
                var long2 = new List<byte>();
                for (int i = 0; i < 60; i++) { long2.Add(a); long2.Add(DemoList.First(c => c.Name == "Hilltop Repeater Ames").PublicKey[1]); }
                from = raw.Count();
                raw.L.Send(Cat(new byte[] { 36, 1, 0, 0, 0, 0, 0, 0, 0, 1 }, long2.ToArray()));
                Ok("demo trace: an answer that would not fit one frame is never sent", raw.Wait(delegate { return raw.Since(from, 6).Count > 0; }, 2000) && !raw.Wait(delegate { return raw.Since(from, 0x89).Count > 0; }, 900));
            }
            finally { DemoLink.TraceLossOneIn = savedLoss; raw.L.Dispose(); }
        }

        // ------------------------------------------------------------------ session on the demo radio

        sealed class Pump
        {
            public readonly Queue<Action> Q = new Queue<Action>();
            public Session S;
            public void Post(Action a) { lock (Q) Q.Enqueue(a); }
            public bool Until(Func<bool> cond, int ms)
            {
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < ms)
                {
                    Action a = null;
                    lock (Q) if (Q.Count > 0) a = Q.Dequeue();
                    if (a != null) { a(); continue; }
                    S.Tick();
                    if (cond()) return true;
                    Thread.Sleep(4);
                }
                return cond();
            }
        }

        static void DemoEndToEnd()
        {
            Func<DateTime> savedClock = Session.Clock;
            int savedLoss = DemoLink.TraceLossOneIn;
            Session.Clock = delegate { return DateTime.UtcNow; };
            DemoLink.TraceLossOneIn = 0;
            var p = new Pump();
            p.S = new Session(p.Post, new Store(null), new Settings());
            try
            {
                p.S.Connect(new DemoLink());
                Ok("demo end to end: ready", p.Until(delegate { return p.S.State == SessionState.Ready; }, 30000));
                if (p.S.State != SessionState.Ready) return;
                IList<Contact> cs = p.S.Contacts;
                Eq("demo end to end: contacts arrived (the bigger demo mesh)", 40, cs.Count);

                // pick contacts whose whole route is made of known repeaters
                Func<Contact, bool> good = delegate(Contact c)
                {
                    byte[][] hops; int turn; bool reaches; string why;
                    if (!RouteKit.PlanTrace(c, out hops, out turn, out reaches, out why)) return false;
                    foreach (RouteNode n in RouteKit.Resolve(hops, null, null, cs)) if (n.Matches != 1) return false;
                    return true;
                };
                Contact rep = cs.Where(c => c.Type == ContactType.Repeater && c.Hops >= 2 && good(c)).OrderBy(c => c.Hops).FirstOrDefault();
                Contact person = cs.Where(c => c.Type == ContactType.Chat && c.Hops >= 1 && good(c)).OrderBy(c => c.Hops).FirstOrDefault();
                Ok("demo end to end: a repeater and a person with a clear route exist", rep != null && person != null);
                if (rep == null || person == null) return;

                // a repeater, in real time
                int calls = 0; bool ok = false; string text = null;
                Action<bool, string> cb = delegate(bool o, string s) { calls++; ok = o; text = s; };
                Eq("demo end to end: a trace can start", "", p.S.WhyNoTrace(rep));
                p.S.TraceRoute(rep, cb);
                Ok("demo end to end: the trace is under way", p.S.Trace != null && (p.S.Trace.State == TraceState.Sending || p.S.Trace.State == TraceState.Waiting));
                Ok("demo end to end: the trace to " + rep.Name + " finishes", p.Until(delegate { return calls > 0; }, 20000));
                TraceRun run = p.S.Trace;
                Ok("demo end to end: ok and done", ok && run != null && run.State == TraceState.Done && calls == 1);
                if (run != null && run.Snr != null)
                {
                    Eq("demo end to end: snr count is hops + 1", run.Hops.Length + 1, run.Snr.Length);
                    Ok("demo end to end: every SNR is within -7.25 and +12", run.Snr.All(s => s >= -7.25 && s <= 12));
                    Ok("demo end to end: the repeater itself was reached", run.ReachesTarget && run.Hops.Length == 2 * rep.Hops + 1 && run.Turn == rep.Hops);
                    int expect = run.Hops.Length * 350;
                    Ok("demo end to end: trip time is about 350 ms per node (" + run.TripMs + " ms for " + run.Hops.Length + ")", run.TripMs >= expect * 0.5 && run.TripMs <= expect + 1500);
                    List<RouteNode> names = RouteKit.Resolve(run.Hops.Take(rep.Hops).ToArray(), RouteKit.SelfNode(p.S.Self), RouteKit.ContactNode(rep), cs);
                    Ok("demo end to end: every node of the trace has a name", names.All(n => n.IsSelf || n.Contact != null));
                }
                Ok("demo end to end: overheard paths arrive", p.Until(delegate { return p.S.HeardTotal > 0; }, 15000) && p.S.Heard.Count > 0);
                int hopsSeen = 0, hopsKnown = 0;
                foreach (HeardPath h in p.S.Heard.ToArray())
                    foreach (RouteNode n in RouteKit.Resolve(h.Hops, null, null, cs)) { hopsSeen++; if (n.Matches >= 1) hopsKnown++; }
                Ok("demo end to end: most overheard hops are repeaters of the list (" + hopsKnown + " of " + hopsSeen + ")", hopsSeen == 0 || hopsKnown * 2 >= hopsSeen);

                // from here on the session's clock runs 4 times faster, so that the 5 s gap and the time-out pass quickly
                DateTime c0 = DateTime.UtcNow;
                var sw = Stopwatch.StartNew();
                Session.Clock = delegate { return c0.AddMilliseconds(sw.ElapsedMilliseconds * 4.0); };
                Ok("demo end to end: the gap passes", p.Until(delegate { return p.S.WhyNoTrace(person).Length == 0; }, 5000));

                // a person: the trace turns at the last repeater
                calls = 0;
                p.S.TraceRoute(person, cb);
                Ok("demo end to end: the trace to " + person.Name + " finishes", p.Until(delegate { return calls > 0; }, 15000));
                run = p.S.Trace;
                Ok("demo end to end: a person gives a result that turns at the last repeater", ok && run.State == TraceState.Done && !run.ReachesTarget && run.Hops.Length == 2 * person.Hops - 1 && run.Turn == person.Hops - 1);
                Ok("demo end to end: the gap passes again", p.Until(delegate { return p.S.WhyNoTrace(rep).Length == 0; }, 5000));

                // lost on the way: nothing comes back, the time-out ends it
                DemoLink.TraceLossOneIn = 1;
                calls = 0;
                p.S.TraceRoute(rep, cb);
                Ok("demo end to end: a lost trace ends with no answer", p.Until(delegate { return calls > 0; }, 15000) && !ok && p.S.Trace.State == TraceState.NoAnswer && text.Length > 0);
                DemoLink.TraceLossOneIn = 0;
                Ok("demo end to end: the gap passes once more", p.Until(delegate { return p.S.WhyNoTrace(rep).Length == 0; }, 5000));

                // a route with an id nobody has: no repeater passes it on
                // (no MeshCore key starts with 00; a repeater that is merely missing from the list may well pass it on)
                var broken = new Contact { Name = rep.Name, Type = rep.Type, PublicKey = rep.PublicKey, PathLen = 1, Path = new byte[] { 0 }, OnDevice = true };
                {
                    calls = 0;
                    p.S.TraceRoute(broken, cb);
                    Ok("demo end to end: a route with an unknown repeater (" + broken.Name + ") ends with no answer", p.Until(delegate { return calls > 0; }, 25000) && !ok && p.S.Trace.State == TraceState.NoAnswer);
                }


                p.S.Disconnect();
                Ok("demo end to end: disconnecting clears the map data", p.S.Trace == null && p.S.Heard.Count == 0);
            }
            finally
            {
                try { p.S.Disconnect(); } catch (Exception) { }
                Session.Clock = savedClock;
                DemoLink.TraceLossOneIn = savedLoss;
            }
        }

    }
}
