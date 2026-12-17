// Pure helpers that turn core data into what the web page needs: short route lists, trace links with signal grades,
// readable packet kinds and the book of "first seen" times for new repeaters. No JSON, no disk, no clock in here.
using System;
using System.Collections.Generic;

namespace MeshDos
{
    /// <summary>One stop on a route, ready to be shown. Name is null when nobody in the contact list has the id.</summary>
    public sealed class RouteStop
    {
        public string Name;
        public string Key;                      // 12 hex of the contact key, or null
        public string Hash;                     // hex of the short id as it appears on the air, or null (this radio, the target itself)
        public bool Guess;                      // several contacts fit this short id; Name is the best guess
        public bool Self;
        public bool HasPos;
        public double Lat, Lon;
    }

    /// <summary>One link of a trace. Out and Back are dB or null; Grade is strong, fair or weak (null when nothing is known).</summary>
    public sealed class TraceLink
    {
        public double? Out, Back;
        public string Grade;
    }

    public static class ViewKit
    {
        // ------------------------------------------------------------------ signal grades

        /// <summary>The lowest SNR (dB) at which a LoRa receiver still decodes, by spreading factor.</summary>
        public static double SnrLimit(int sf)
        {
            if (sf < 5) sf = 5;
            if (sf > 12) sf = 12;
            switch (sf)
            {
                case 5: return -2.5;
                case 6: return -5.0;
                case 7: return -7.5;
                case 8: return -10.0;
                case 9: return -12.5;
                case 10: return -15.0;
                case 11: return -17.5;
                default: return -20.0;
            }
        }

        /// <summary>strong: at least 10 dB above the limit of the spreading factor; fair: at least 4 dB; weak: less. Unknown SF counts as SF7.</summary>
        public static string Grade(double snr, int sf)
        {
            if (double.IsNaN(snr) || double.IsInfinity(snr)) return null;
            double margin = snr - SnrLimit(sf < 5 || sf > 12 ? 7 : sf);
            if (margin >= 10) return "strong";
            if (margin >= 4) return "fair";
            return "weak";
        }

        static int Rank(string g) { return g == "weak" ? 0 : g == "fair" ? 1 : g == "strong" ? 2 : 3; }

        /// <summary>A link is as good as its weaker direction.</summary>
        public static string WorseGrade(string a, string b)
        {
            if (a == null) return b;
            if (b == null) return a;
            return Rank(a) <= Rank(b) ? a : b;
        }

        static double? Val(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? (double?)null : v; }

        /// <summary>Links of a finished (or running) trace: link i joins node i and i + 1 of TraceNodes. Out = how well node i + 1 heard node i,
        /// Back = how well node i heard node i + 1 on the way home. Empty until the trace is Done.</summary>
        public static TraceLink[] TraceLinks(TraceRun run, int sf)
        {
            if (run == null || run.Hops == null) return new TraceLink[0];
            int links = run.Turn + 1;
            var res = new TraceLink[links];
            double[] snr = run.State == TraceState.Done ? run.Snr : null;
            bool ok = snr != null && snr.Length == run.Hops.Length + 1;
            for (int i = 0; i < links; i++)
            {
                var l = new TraceLink();
                if (ok)
                {
                    int bi = 2 * run.Turn + 1 - i;
                    if (i < snr.Length) l.Out = Val(snr[i]);
                    if (bi >= 0 && bi < snr.Length) l.Back = Val(snr[bi]);
                    string go = l.Out.HasValue ? Grade(l.Out.Value, sf) : null;
                    string gb = l.Back.HasValue ? Grade(l.Back.Value, sf) : null;
                    l.Grade = WorseGrade(go, gb);
                }
                res[i] = l;
            }
            return res;
        }

        // ------------------------------------------------------------------ names

        public static string TypeName(ContactType t)
        {
            switch (t)
            {
                case ContactType.Chat: return "person";
                case ContactType.Repeater: return "repeater";
                case ContactType.Room: return "room";
                case ContactType.Sensor: return "sensor";
            }
            return "unknown";
        }

        /// <summary>Plain lower-case name of a packet payload type.</summary>
        public static string Kind(int payloadType)
        {
            switch (payloadType)
            {
                case 0: return "request";
                case 1: return "response";
                case 2: return "message";
                case 3: return "ack";
                case 4: return "advert";
                case 5: return "channel message";
                case 6: return "channel data";
                case 7: return "anonymous request";
                case 8: return "path";
                case 9: return "trace";
                case 10: return "multipart";
                case 11: return "control";
                case 15: return "raw";
            }
            return "type " + payloadType;
        }

        // ------------------------------------------------------------------ routes

        static string HashHex(byte[] h) { return h == null || h.Length == 0 ? null : Util.Hex(h, 0, h.Length); }

        public static RouteStop Stop(RouteNode n, SelfInfo self)
        {
            var s = new RouteStop();
            if (n == null) return s;
            s.Self = n.IsSelf;
            s.Hash = HashHex(n.Hash);
            s.HasPos = n.HasPos; s.Lat = n.Lat; s.Lon = n.Lon;
            if (n.IsSelf)
            {
                s.Name = self != null && !string.IsNullOrEmpty(self.Name) ? self.Name : null;
                if (self != null && self.PublicKey != null && self.PublicKey.Length >= 6) s.Key = Util.Hex(self.PublicKey, 0, 6);
            }
            else if (n.Contact != null)
            {
                s.Name = string.IsNullOrEmpty(n.Contact.Name) ? null : n.Contact.Name;
                s.Key = n.Contact.PublicKey != null && n.Contact.PublicKey.Length >= 6 ? n.Contact.KeyHex : null;
                s.Guess = n.Matches > 1;
            }
            return s;
        }

        public static List<RouteStop> Stops(IList<RouteNode> nodes, SelfInfo self)
        {
            var r = new List<RouteStop>();
            if (nodes == null) return r;
            foreach (RouteNode n in nodes) r.Add(Stop(n, self));
            return r;
        }

        /// <summary>This radio, the repeaters of the saved route of c, and c. Null when no route is known.</summary>
        public static List<RouteStop> ShortRoute(Contact c, SelfInfo self, IList<Contact> contacts)
        {
            List<RouteNode> nodes = RouteKit.SavedRoute(c, self, contacts);
            return nodes == null ? null : Stops(nodes, self);
        }

        /// <summary>This radio, then every node of the trace up to the farthest one. For a repeater the last node is the target itself.</summary>
        public static List<RouteNode> TraceNodes(TraceRun run, SelfInfo self, IList<Contact> contacts)
        {
            if (run == null || run.Hops == null || run.Turn < 0 || run.Turn >= run.Hops.Length) return new List<RouteNode>();
            int n = run.ReachesTarget ? run.Turn : run.Turn + 1;
            var go = new byte[n][];
            for (int i = 0; i < n; i++) go[i] = run.Hops[i];
            RouteNode last = run.ReachesTarget && run.Target != null ? RouteKit.ContactNode(run.Target) : null;
            return RouteKit.Resolve(go, RouteKit.SelfNode(self), last, contacts);
        }

        /// <summary>The path of an overheard packet: sender side first (known for adverts), this radio last.</summary>
        public static List<RouteNode> HeardNodes(HeardPath h, SelfInfo self, IList<Contact> contacts)
        {
            RouteNode first = null;
            if (h != null && h.OriginKey != null && h.OriginKey.Length == 32)
            {
                Contact origin = null;
                if (contacts != null)
                    foreach (Contact c in contacts)
                        if (c != null && c.PublicKey != null && c.PublicKey.Length == 32 && SameKey(c.PublicKey, h.OriginKey)) { origin = c; break; }
                first = origin != null ? RouteKit.ContactNode(origin) : new RouteNode { Hash = Slice(h.OriginKey, 1) };
            }
            return RouteKit.Resolve(h == null ? null : h.Hops, first, RouteKit.SelfNode(self), contacts);
        }

        static bool SameKey(byte[] a, byte[] b)
        {
            for (int i = 0; i < 32; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static byte[] Slice(byte[] b, int n) { var r = new byte[n]; Array.Copy(b, r, n); return r; }
    }

    /// <summary>When each node was first seen by this PC, per own radio, so the map can mark new repeaters.
    /// The first complete contact list of a radio only sets the starting point (time 0 = known before we started to watch).</summary>
    public sealed class FirstSeenBook
    {
        const int MaxPerRadio = 5000;
        readonly Dictionary<string, Dictionary<string, uint>> radios = new Dictionary<string, Dictionary<string, uint>>();

        public IDictionary<string, Dictionary<string, uint>> Data { get { return radios; } }

        public void Load(string radio, string key, uint when)
        {
            Dictionary<string, uint> d;
            if (!radios.TryGetValue(radio, out d)) { d = new Dictionary<string, uint>(); radios[radio] = d; }
            if (d.Count < MaxPerRadio) d[key] = when;
        }

        public bool Knows(string radio) { return radio != null && radios.ContainsKey(radio); }

        /// <summary>Records keys not seen before. baseline = the contact list is complete (the session is ready), which allows a
        /// radio that has no entry yet to be seeded. Returns true when anything changed.</summary>
        public bool Observe(string radio, IEnumerable<string> keys, bool baseline, uint now)
        {
            if (radio == null || keys == null) return false;
            Dictionary<string, uint> d;
            bool changed = false;
            if (!radios.TryGetValue(radio, out d))
            {
                if (!baseline) return false;
                d = new Dictionary<string, uint>();
                radios[radio] = d;
                foreach (string k in keys) if (d.Count < MaxPerRadio && !d.ContainsKey(k)) d[k] = 0;
                return true;
            }
            foreach (string k in keys)
                if (d.Count < MaxPerRadio && !d.ContainsKey(k)) { d[k] = now; changed = true; }
            return changed;
        }

        /// <summary>Unix time the node was first seen, or null when unknown. 0 means: known before watching began.</summary>
        public uint? Get(string radio, string key)
        {
            Dictionary<string, uint> d;
            uint v;
            if (radio != null && radios.TryGetValue(radio, out d) && d.TryGetValue(key, out v)) return v;
            return null;
        }
    }
}
