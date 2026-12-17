// Pure helpers for the radio map: read overheard packets, plan a trace, match short repeater ids to contacts.
// Nothing here touches the radio, the disk or the clock. No function throws on any input.
using System;
using System.Collections.Generic;

namespace MeshDos
{
    public static class RouteKit
    {
        const int AdvertMin = 32 + 4 + 64 + 1;      // key, time, signature, flags

        static int S8(byte b) { return unchecked((sbyte)b); }

        /// <summary>Distance in km between two points (haversine).</summary>
        public static double Km(double lat1, double lon1, double lat2, double lon2)
        {
            const double R = 6371.0, D = Math.PI / 180.0;
            double dl = (lat2 - lat1) * D, dn = (lon2 - lon1) * D;
            double a = Math.Sin(dl / 2) * Math.Sin(dl / 2) + Math.Cos(lat1 * D) * Math.Cos(lat2 * D) * Math.Sin(dn / 2) * Math.Sin(dn / 2);
            return 2 * R * Math.Asin(Math.Min(1.0, Math.Sqrt(Math.Max(0.0, a))));
        }

        // ------------------------------------------------------------ overheard packets

        /// <summary>PUSH_CODE_LOG_RX_DATA 0x88: [0x88][snr x4][rssi][header][4 transport bytes when route 0][path_len][path][payload].
        /// Only flood routes (0 and 1) are taken: their path lists repeater ids in travel order. Direct packets only list what is still ahead,
        /// and a TRACE packet holds SNR values in its path, so neither says anything about a link.</summary>
        public static bool TryHeard(byte[] frame, DateTime utc, out HeardPath h)
        {
            h = null;
            if (frame == null || frame.Length < 6 || frame.Length > Proto.MaxFrame || frame[0] != 0x88) return false;
            int hd = frame[3], route = hd & 3, type = (hd >> 2) & 15;
            if (route > 1 || type == 9) return false;
            int i = 4 + (route == 0 ? 4 : 0);
            if (i >= frame.Length) return false;
            int pl = frame[i++], count = pl & 63, size = (pl >> 6) + 1;
            if (size > 3 || count * size > 64) return false;
            int pathBytes = count * size;
            if (i + pathBytes >= frame.Length) return false;       // the payload needs at least one byte
            var r = new HeardPath();
            r.Utc = utc; r.PayloadType = type; r.HashSize = size;
            r.Snr = S8(frame[1]) / 4.0; r.Rssi = S8(frame[2]);
            r.Hops = new byte[count][];
            for (int k = 0; k < count; k++)
            {
                r.Hops[k] = new byte[size];
                Array.Copy(frame, i + k * size, r.Hops[k], 0, size);
            }
            i += pathBytes;
            ulong fnv = 14695981039346656037UL;                    // FNV-1a, 64 bit
            for (int k = i; k < frame.Length; k++) fnv = unchecked((fnv ^ frame[k]) * 1099511628211UL);
            r.Fingerprint = fnv.ToString("x16");
            if (type == 4 && frame.Length - i >= AdvertMin)
            {
                r.OriginKey = new byte[32];
                Array.Copy(frame, i, r.OriginKey, 0, 32);
            }
            h = r;
            return true;
        }

        // ------------------------------------------------------------ planning a trace

        // Rooms and sensors can repeat too, but their firmware ships with it switched off, so a trace never counts on them.
        static bool Forwards(ContactType t) { return t == ContactType.Repeater; }
        static bool Infra(ContactType t) { return t == ContactType.Repeater || t == ContactType.Room || t == ContactType.Sensor; }

        /// <summary>Plans the ids of a trace along the saved route of c and back. Only a known route can be traced.
        /// Repeaters pass a trace on: route, the node itself, route backwards (turn = the node, reachesTarget true).
        /// Others normally do not: route and back, turning at the last repeater (reachesTarget false).
        /// Ids have the size of the saved route; 3-byte ids are cut to their first 2 bytes. On false, why is plain text.</summary>
        public static bool PlanTrace(Contact c, out byte[][] hops, out int turn, out bool reachesTarget, out string why)
        {
            hops = null; turn = 0; reachesTarget = false; why = "";
            if (c == null || c.PublicKey == null || c.PublicKey.Length != 32)
            {
                why = "This contact has no complete key, so it cannot be traced.";
                return false;
            }
            byte pl = c.PathLen;
            if (pl == 0xFF)
            {
                why = "No route to this contact is known yet. Send it a message first, then try again.";
                return false;
            }
            int count = pl & 63, saved = (pl >> 6) + 1;
            if (saved > 3 || count * saved > 64 || c.Path == null || c.Path.Length < count * saved)
            {
                why = "The saved route of this contact cannot be read, so it cannot be traced.";
                return false;
            }
            int size = saved == 3 ? 2 : saved;
            bool fwd = Forwards(c.Type);
            if (!fwd && count == 0)
            {
                why = "This contact is reached directly, with no repeater in between. There is nothing to trace.";
                return false;
            }
            var route = new List<byte[]>();
            for (int i = 0; i < count; i++)
            {
                var id = new byte[size];
                Array.Copy(c.Path, i * saved, id, 0, size);
                route.Add(id);
            }
            var all = new List<byte[]>(route);
            if (fwd)
            {
                var own = new byte[size];
                Array.Copy(c.PublicKey, own, size);
                all.Add(own);
                turn = count;
                for (int i = count - 1; i >= 0; i--) all.Add(route[i]);
            }
            else
            {
                turn = count - 1;
                for (int i = count - 2; i >= 0; i--) all.Add(route[i]);
            }
            if (all.Count > 63 || 13 + all.Count * (size + 1) > Proto.MaxFrame)
            {
                why = "The route is too long to trace in one go.";
                return false;
            }
            hops = all.ToArray();
            reachesTarget = fwd;
            return true;
        }

        // ------------------------------------------------------------ matching ids to contacts

        static bool HasPos(Contact c) { return c != null && (c.LatE6 != 0 || c.LonE6 != 0); }

        static bool StartsWith(byte[] key, byte[] hash)
        {
            if (key == null || hash == null || hash.Length == 0 || key.Length != 32 || hash.Length > 32) return false;
            for (int i = 0; i < hash.Length; i++) if (key[i] != hash[i]) return false;
            return true;
        }

        /// <summary>Contacts whose key starts with the id. Repeaters, rooms and sensors first; people only when none of those fit.</summary>
        static List<Contact> Candidates(byte[] hash, IList<Contact> contacts)
        {
            var infra = new List<Contact>();
            var people = new List<Contact>();
            if (contacts == null || hash == null || hash.Length == 0) return infra;
            for (int i = 0; i < contacts.Count; i++)
            {
                Contact c = contacts[i];
                if (c == null || !StartsWith(c.PublicKey, hash)) continue;
                if (Infra(c.Type)) infra.Add(c); else people.Add(c);
            }
            return infra.Count > 0 ? infra : people;
        }

        static RouteNode MakeNode(Contact c)
        {
            var n = new RouteNode();
            n.Contact = c;
            if (c != null) { n.Matches = 1; SetPos(n, c); }
            return n;
        }

        static void SetPos(RouteNode n, Contact c)
        {
            if (!HasPos(c)) return;
            n.HasPos = true; n.Lat = c.LatE6 / 1e6; n.Lon = c.LonE6 / 1e6;
        }

        public static RouteNode SelfNode(SelfInfo s)
        {
            var n = new RouteNode();
            n.IsSelf = true;
            if (s != null && (s.LatE6 != 0 || s.LonE6 != 0)) { n.HasPos = true; n.Lat = s.LatE6 / 1e6; n.Lon = s.LonE6 / 1e6; }
            return n;
        }

        public static RouteNode ContactNode(Contact c) { return MakeNode(c); }

        /// <summary>first + one node per id + last (first and last may be null). A node with Matches == 1 is certain. With Matches &gt; 1 Contact is a guess:
        /// the candidate nearest to the neighbours already known (the node before, and the next certain one), else the one heard most recently.
        /// Matches == 0: nobody in the list has that id. A contact without a 32-byte key is never matched.</summary>
        public static List<RouteNode> Resolve(byte[][] hops, RouteNode first, RouteNode last, IList<Contact> contacts)
        {
            var res = new List<RouteNode>();
            if (first != null) res.Add(first);
            int n = hops == null ? 0 : hops.Length;
            var nodes = new RouteNode[n];
            var cands = new List<Contact>[n];
            for (int i = 0; i < n; i++)
            {
                var node = new RouteNode();
                byte[] h = hops[i];
                node.Hash = h == null ? new byte[0] : (byte[])h.Clone();
                cands[i] = Candidates(node.Hash, contacts);
                node.Matches = cands[i].Count;
                // people hardly ever repeat: a 1-byte id that fits only a person is more likely an unlisted repeater
                if (node.Matches == 1 && node.Hash.Length == 1 && !Infra(cands[i][0].Type)) node.Matches = 2;
                if (node.Matches == 1) { node.Contact = cands[i][0]; SetPos(node, node.Contact); }
                nodes[i] = node;
            }
            for (int i = 0; i < n; i++)
            {
                if (nodes[i].Matches < 2) continue;
                RouteNode prev = null;
                for (int j = i - 1; j >= 0 && prev == null; j--) if (nodes[j].HasPos) prev = nodes[j];
                if (prev == null && first != null && first.HasPos) prev = first;
                RouteNode next = null;
                for (int j = i + 1; j < n && next == null; j++) if (nodes[j].Matches == 1 && nodes[j].HasPos) next = nodes[j];
                if (next == null && last != null && last.HasPos) next = last;
                Contact best = null;
                double bestScore = 0;
                foreach (Contact c in cands[i])
                {
                    double score = 1e9;
                    if (HasPos(c) && (prev != null || next != null))
                    {
                        score = 0;
                        double la = c.LatE6 / 1e6, lo = c.LonE6 / 1e6;
                        if (prev != null) score += Km(prev.Lat, prev.Lon, la, lo);
                        if (next != null) score += Km(next.Lat, next.Lon, la, lo);
                    }
                    if (best == null || score < bestScore || (score == bestScore && MoreRecent(c, best))) { best = c; bestScore = score; }
                }
                nodes[i].Contact = best;
                if (best != null) SetPos(nodes[i], best);
            }
            res.AddRange(nodes);
            if (last != null) res.Add(last);
            return res;
        }

        static bool MoreRecent(Contact a, Contact b)
        {
            if (a.LastAdvert != b.LastAdvert) return a.LastAdvert > b.LastAdvert;
            if (a.LastMod != b.LastMod) return a.LastMod > b.LastMod;
            return string.CompareOrdinal(a.Name ?? "", b.Name ?? "") < 0;
        }

        /// <summary>This radio, the repeaters of the saved route of c, and c. Null when the route is unknown or cannot be read.</summary>
        public static List<RouteNode> SavedRoute(Contact c, SelfInfo self, IList<Contact> contacts)
        {
            if (c == null || c.PathLen == 0xFF) return null;
            int count = c.PathLen & 63, size = (c.PathLen >> 6) + 1;
            if (size > 3 || count * size > 64 || c.Path == null || c.Path.Length < count * size) return null;
            var ids = new byte[count][];
            for (int i = 0; i < count; i++)
            {
                ids[i] = new byte[size];
                Array.Copy(c.Path, i * size, ids[i], 0, size);
            }
            return Resolve(ids, SelfNode(self), ContactNode(c), contacts);
        }
    }
}
