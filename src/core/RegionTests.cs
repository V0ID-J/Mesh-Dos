// Self-test for regions (scopes), joining and leaving channels and the location of this radio. Uses the fake radio of MsgTests.
// Known values: the hashtag key of #test is printed in MeshCore's docs/companion_protocol.md; the others were computed with OpenSSL.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace MeshDos
{
    static partial class MsgTests
    {
        static string HexOf(byte[] b) { return Util.Hex(b, 0, b.Length).ToLowerInvariant(); }
        static string RegionOf(string typed) { string n, w; return RegionKit.TryRegion(typed, out n, out w) ? n : "refused: " + (w.Length > 0); }
        static string TagOf(string typed) { string n, w; return RegionKit.TryHashtag(typed, out n, out w) ? n : "refused: " + (w.Length > 0); }

        static void RegionNames()
        {
            Eq("region: plain", "wny", RegionOf("wny"));
            Eq("region: capitals, spaces and # are cleaned", "us-ny", RegionOf("  #US-NY "));
            Eq("region: empty means everywhere", "*", RegionOf(""));
            Eq("region: null means everywhere", "*", RegionOf(null));
            Eq("region: star", "*", RegionOf("*"));
            Eq("region: 29 letters", new string('a', 29), RegionOf(new string('a', 29)));
            Eq("region: 30 letters", "refused: True", RegionOf(new string('a', 30)));
            foreach (string bad in new[] { "w ny", "wny!", "wný", "a_b", "a#b", "**", "a\u0000b" }) Eq("region: refused " + bad.Replace('\0', '0'), "refused: True", RegionOf(bad));
            Eq("region key: wny", "ad145f5860c081d04dadd28f7a0b3cde", HexOf(RegionKit.RegionKey("wny")));
            Eq("region key: us-ny", "03d12e51132f83e70a4648a10711ab09", HexOf(RegionKit.RegionKey("us-ny")));
            Eq("channel key: #test as in the MeshCore document", "9cd8fcf22a47333b591d96a2b848b73f", HexOf(RegionKit.HashtagSecret("#test")));
            Eq("transport code: HMAC of type and payload", 0xEE22, (int)RegionKit.TransportCode(RegionKit.RegionKey("wny"), 5, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }));
            Eq("channel name: # is added, lower case", "#wny", TagOf("WNY"));
            Eq("channel name: 31 in all", "#" + new string('x', 30), TagOf(new string('x', 30)));
            Eq("channel name: too long", "refused: True", TagOf(new string('x', 31)));
            Eq("channel name: empty", "refused: True", TagOf("#"));
            Eq("channel name: blank inside", "refused: True", TagOf("#w ny"));
            byte[] k;
            Ok("key: 32 hex digits", RegionKit.TryKey(" 9CD8fcf22a47333b591d96a2b848b73f ", out k) && k.Length == 16 && k[0] == 0x9c);
            Ok("key: base64", RegionKit.TryKey("izOH6cXN6mrJ5e26oRXNcg==", out k) && HexOf(k) == HexOf(RegionKit.PublicSecret()));
            foreach (string bad in new[] { "", null, "abc", new string('0', 32), new string('g', 32), "izOH6cXN6mrJ5e26oRXNc===", "AAAAAAAAAAAAAAAAAAAAAA==" }) Ok("key: refused " + bad, !RegionKit.TryKey(bad, out k) && k == null);
            int y, x;
            Ok("place: Buffalo", RegionKit.TryLocation(42.8864, -78.8784, out y, out x) && y == 42886400 && x == -78878400);
            Ok("place: the edges", RegionKit.TryLocation(-90, 180, out y, out x) && y == -90000000 && x == 180000000);
            foreach (double[] bad in new[] { new[] { 90.001, 0 }, new[] { -90.001, 0 }, new[] { 10, 180.001 }, new[] { 10, -180.001 }, new[] { double.NaN, 5 }, new[] { 5, double.PositiveInfinity }, new[] { 0.0, 0.0 } })
                Ok("place: refused " + bad[0] + " " + bad[1], !RegionKit.TryLocation(bad[0], bad[1], out y, out x));
        }

        static void RegionFrames()
        {
            byte[] key = RegionKit.RegionKey("wny");
            byte[] f = Proto.ScopeKey(key);
            Ok("frame: region", f.Length == 18 && f[0] == 54 && f[1] == 0 && f.Skip(2).SequenceEqual(key));
            Eq("frame: back to the default", "3600", HexOf(Proto.ScopeDefault()));
            Eq("frame: everywhere", "3601", HexOf(Proto.ScopeEverywhere()));
            f = Proto.SetDefaultRegion("wny", key);
            Ok("frame: default region", f.Length == 48 && f[0] == 63 && Encoding.ASCII.GetString(f, 1, 3) == "wny" && f[4] == 0 && f.Skip(32).SequenceEqual(key));
            string name;
            Ok("frame: default region read back", Proto.TryDefaultRegion(new byte[] { 28 }.Concat(f.Skip(1)).ToArray(), out name) && name == "wny");
            Ok("frame: no default region", Proto.TryDefaultRegion(new byte[] { 28 }, out name) && name == null);
            f = Proto.SetChannel(3, "#wny", RegionKit.HashtagSecret("#wny"));
            Ok("frame: channel", f.Length == 50 && f[0] == 32 && f[1] == 3 && Encoding.ASCII.GetString(f, 2, 4) == "#wny" && f[6] == 0 && f.Skip(34).SequenceEqual(key));
            Eq("frame: location is signed and little endian", "0e0000000160797fff".Length, HexOf(Proto.SetLocation(1, -1)).Length);
            f = Proto.SetLocation(42886400, -78878400);
            Ok("frame: location", f.Length == 9 && f[0] == 14 && BitConverter.ToInt32(f, 1) == 42886400 && BitConverter.ToInt32(f, 5) == -78878400);
            string v;
            Ok("frame: gps setting", Proto.TryCustomVar(new byte[] { 21 }.Concat(Encoding.ASCII.GetBytes("a:2,gps:1")).ToArray(), "gps", out v) && v == "1");
            // keys never show up in the packet list
            foreach (byte[] secret in new[] { Proto.ScopeKey(key), Proto.SetDefaultRegion("wny", key), Proto.SetChannel(3, "#wny", key) })
            {
                PacketEntry e = Proto.Describe(secret, true);
                Ok("packet list: no key in command " + secret[0], e.Redacted && e.Data.Length >= 16 && e.Data.Skip(e.Data.Length - 16).All(b => b == 0) && !HexOf(e.Data).Contains(HexOf(key).Substring(0, 8)));
            }
        }

        static Env Scoped(byte code, string scope)
        {
            var e = new Env();
            e.D.Code = code;
            e.D.Add("Dana", 0x10, 1);
            e.S.ScopeOf = delegate(Conversation c) { return scope; };
            e.Connect();
            e.S.ReadExtras(); e.L.Pump();
            e.L.Sent.Clear();
            return e;
        }
        static string Codes(Env e) { return string.Join(" ", e.L.Sent.Select(f => f[0] == 54 ? (f.Length > 2 ? "region" : f[1] == 1 ? "everywhere" : "reset") : f[0] == 3 ? "channel" : f[0] == 2 ? "person" : f[0].ToString())); }

        static void RegionSending()
        {
            var e = Scoped(14, "wny");
            Conversation pub = e.S.Conversations.First(c => c.IsChannel);
            e.S.SendText(pub, "hi wny"); e.L.Pump();
            Eq("scope: set, send, take back", "region channel reset", Codes(e));
            Ok("scope: the right key", e.L.Sent[0].Skip(2).SequenceEqual(RegionKit.RegionKey("wny")));
            Eq("scope: the message is sent", MsgState.Sent, pub.Messages.Last().State);

            // two messages and one to a person at the same moment never mix
            e.L.Sent.Clear();
            Conversation dana = e.S.ForContact(e.Contact("Dana"));
            e.S.SendText(pub, "one"); e.S.SendText(dana, "private"); e.S.SendText(pub, "two"); e.L.Pump();
            Eq("scope: a private message is never inside a channel's region", "region channel reset person region channel reset", Codes(e));

            e.L.Sent.Clear();
            e.S.Retry(pub, pub.Messages.Last()); e.L.Pump();
            Eq("scope: send again uses the region, too", "region channel reset", Codes(e));

            // the radio refuses the region: nothing may go out
            e.L.Sent.Clear(); e.D.ErrOn.Add(54);
            e.S.SendText(pub, "must not leave"); e.L.Pump();
            Ok("scope: without its region a message is not sent", e.L.Count(3) == 0 && pub.Messages.Last().State == MsgState.Failed && pub.Messages.Last().Error.Contains("region"));
            e.D.ErrOn.Clear(); e.L.Sent.Clear();
            e.S.SendText(dana, "after trouble"); e.L.Pump();
            Eq("scope: a doubtful region is taken back before the next message", "reset person", Codes(e));
            e.L.Sent.Clear();
            e.S.SendText(dana, "all good"); e.L.Pump();
            Eq("scope: once is enough", "person", Codes(e));

            e = Scoped(14, null); pub = e.S.Conversations.First(c => c.IsChannel);
            e.S.SendText(pub, "x"); e.L.Pump();
            Eq("scope: not chosen sends nothing extra", "channel", Codes(e));
            e = Scoped(14, "*"); pub = e.S.Conversations.First(c => c.IsChannel);
            e.S.SendText(pub, "x"); e.L.Pump();
            Eq("scope: everywhere without a default sends nothing extra", "channel", Codes(e));

            e = Scoped(7, "wny"); pub = e.S.Conversations.First(c => c.IsChannel);
            Ok("scope: old firmware is known", !e.S.RegionsSupported);
            e.S.SendText(pub, "x"); e.L.Pump();
            Ok("scope: old firmware does not send to everybody instead", e.L.Sent.Count == 0 && pub.Messages.Last().State == MsgState.Failed && pub.Messages.Last().Error.Contains("too old"));

            // a region that a phone app or a broken connection left on the radio is taken back before the first message
            e = new Env(); e.D.Code = 14; e.S.ScopeOf = delegate(Conversation c) { return null; }; e.Connect(); e.L.Sent.Clear();
            e.S.ReadExtras(); e.S.SendText(e.S.Conversations.First(c => c.IsChannel), "first"); e.L.Pump();
            string order = Codes(e);
            Ok("scope: a fresh connection starts without a left-over region (" + order + ")", order.StartsWith("reset", StringComparison.Ordinal) && order.IndexOf("reset", StringComparison.Ordinal) < order.IndexOf("channel", StringComparison.Ordinal));

            // the radio falls silent in the middle
            e = Scoped(14, "wny"); pub = e.S.Conversations.First(c => c.IsChannel);
            e.D.Silent.Add(54);
            e.S.SendText(pub, "x"); e.L.Pump();
            for (int i = 0; i < 12; i++) e.Advance(1000);
            Ok("scope: no answer, no message", e.L.Count(3) == 0 && pub.Messages.Last().State == MsgState.Failed);
        }

        static void RegionDefaults()
        {
            var e = Scoped(14, "*");
            Conversation pub = e.S.Conversations.First(c => c.IsChannel);
            Ok("default: read after connecting", e.S.RegionKnown && e.S.RegionDefaultSupported && e.S.RegionDefault == null && e.S.GpsOn == false);
            var r = new Result();
            e.S.SetDefaultRegion("WNY", r.Cb); e.L.Pump();
            Ok("default: stored", r.Ok && r.Calls == 1 && e.S.RegionDefault == "wny" && e.L.Last(63).Length == 48);
            e.L.Sent.Clear();
            e.S.SendText(pub, "x"); e.L.Pump();
            Eq("default: a channel set to everywhere skips it", "everywhere channel reset", Codes(e));
            e.S.ReadExtras(); e.L.Pump();
            Eq("default: the radio kept it", "wny", e.S.RegionDefault);
            r = new Result(); e.S.SetDefaultRegion("no good", r.Cb); e.L.Pump();
            Ok("default: a bad name is refused", !r.Ok && e.S.RegionDefault == "wny");
            r = new Result(); e.S.SetDefaultRegion(null, r.Cb); e.L.Pump();
            Ok("default: cleared", r.Ok && e.S.RegionDefault == null && e.L.Last(63).Length == 1);
            e = new Env(); e.D.ErrOn.Add(64); e.D.ErrOn.Add(40); e.Connect(); e.S.ReadExtras(); e.L.Pump();
            Ok("default: an older radio says no", e.S.RegionKnown && !e.S.RegionDefaultSupported && e.S.GpsOn == null);
            r = new Result(); e.S.SetDefaultRegion("wny", r.Cb);
            Ok("default: not possible there", !r.Ok && r.Text.Contains("too old") && e.L.Count(63) == 0);
        }

        static void JoinLeave()
        {
            var e = Scoped(14, null);
            var r = new Result();
            e.S.JoinChannel("WNY", null, r.Cb); e.L.Pump();
            Eq("join: the id of the chat", "g:1:#wny", r.Text);
            Ok("join: on the radio with the key of its name", r.Ok && r.Calls == 1 && e.D.Slots[1] == "#wny" && e.L.Last(32).Skip(34).SequenceEqual(RegionKit.HashtagSecret("#wny")));
            Conversation w = e.S.Find("g:1:#wny");
            Ok("join: the channel can be used, Public stays", w != null && w.Available && e.S.Channels.Count == 2 && e.D.Slots[0] == "Public");
            r = new Result(); e.S.JoinChannel("#wny", null, r.Cb); e.L.Pump();
            Ok("join: twice is refused", !r.Ok && e.L.Count(32) == 1);
            e.S.SendText(w, "hello wny"); e.L.Pump();
            Ok("join: sending works", e.L.Last(3)[2] == 1 && w.Messages.Count == 1);
            r = new Result(); e.S.LeaveChannel(w, r.Cb); e.L.Pump();
            Ok("leave: empty name and key", r.Ok && e.D.Slots[1] == "" && e.L.Last(32).Skip(2).All(b => b == 0) && e.L.Last(32)[1] == 1);
            Ok("leave: the messages stay", !w.Available && w.Messages.Count == 1 && e.S.Channels.Count == 1);
            r = new Result(); e.S.LeaveChannel(w, r.Cb);
            Ok("leave: twice is refused", !r.Ok);
            // somebody used the phone app meanwhile: another channel took the place the PC thinks is free
            e.D.Slots[1] = "Secret club";
            r = new Result(); e.S.JoinChannel("#ny", null, r.Cb); e.L.Pump();
            Ok("join: never over a channel that is there", r.Ok && e.D.Slots[1] == "Secret club" && e.D.Slots[2] == "#ny");
            e.D.Slots[2] = "Changed";
            r = new Result(); e.S.LeaveChannel(e.S.Find("g:2:#ny"), r.Cb); e.L.Pump();
            Ok("leave: never the wrong channel", !r.Ok && e.D.Slots[2] == "Changed");
            // coming back: the same place, so the old messages are found
            e = Scoped(14, null);
            e.S.JoinChannel("#a", null, null); e.L.Pump(); e.S.JoinChannel("#b", null, null); e.L.Pump();
            Conversation b2 = e.S.Find("g:2:#b");
            e.S.SendText(b2, "kept"); e.L.Pump();
            e.S.LeaveChannel(e.S.Find("g:1:#a"), null); e.L.Pump(); e.S.LeaveChannel(b2, null); e.L.Pump();
            r = new Result(); e.S.JoinChannel("#b", null, r.Cb); e.L.Pump();
            Ok("join: back in its old place with its messages", r.Text == "g:2:#b" && e.S.Find("g:2:#b").Available && e.S.Find("g:2:#b").Messages.Count == 1);
            r = new Result(); e.S.JoinChannel("Meshcore716", new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 }, r.Cb); e.L.Pump();
            Ok("join: a channel with its own key", r.Ok && e.D.Slots[1] == "Meshcore716" && e.L.Last(32)[34] == 1 && e.L.Last(32)[49] == 16);
            e.S.JoinChannel("#c", null, null); e.L.Pump();
            r = new Result(); e.S.JoinChannel("#d", null, r.Cb); e.L.Pump();
            Ok("join: a full radio says so", !r.Ok && r.Text.Contains("taken"));
        }

        static byte[] Air(int route, byte type, string region, byte[] payload, params byte[] path)
        {
            var o = new List<byte> { 0x88, 20, 0xB0, (byte)((type << 2) | route) };
            if (route == 0 || route == 3)
            {
                int code = region == null ? 0 : RegionKit.TransportCode(RegionKit.RegionKey(region), type, payload);
                o.Add((byte)code); o.Add((byte)(code >> 8)); o.Add(0); o.Add(0);
            }
            o.Add((byte)path.Length); o.AddRange(path); o.AddRange(payload);
            return o.ToArray();
        }

        static byte[] ChannelMsg(int index, uint ts, string text)
        {
            var o = new List<byte> { 17, 20, 0, 0, (byte)index, 1, 0 };
            U32(o, ts); o.AddRange(Encoding.UTF8.GetBytes(text));
            return o.ToArray();
        }

        static void ReceivedScope()
        {
            byte[] text = Encoding.UTF8.GetBytes("Jay: hi wny"), wny = RegionKit.HashtagSecret("#wny");
            // computed with OpenSSL: channel hash, HMAC, AES-128-ECB
            byte[] packet = RegionKit.MakeChannelText(wny, 1700000000, 0, text);
            Eq("channel packet: the same bytes as the firmware's recipe", "809c1f9febe9d7ecbf6de1a5ff63d6b5f05277", HexOf(packet));
            string[] names = RegionKit.Published;
            Eq("scope of a packet: none", "*", RegionKit.PacketScope(Air(1, 5, null, packet, 1, 2), names));
            Eq("scope of a packet: code 0 counts as none", "*", RegionKit.PacketScope(Air(0, 5, null, packet), names));
            foreach (string n in names) Eq("scope of a packet: " + n, n, RegionKit.PacketScope(Air(0, 5, n, packet, 7), names));
            Eq("scope of a packet: works for announcements, too", "yyz", RegionKit.PacketScope(Air(0, 4, "yyz", new byte[110], 7, 8, 9), names));
            Eq("scope of a packet: a name that is not in the list", "?", RegionKit.PacketScope(Air(0, 5, "secret-valley", packet), names));
            Eq("scope of a packet: direct packets have none", null, RegionKit.PacketScope(Air(2, 5, null, packet), names));
            Eq("scope of a packet: direct with codes", null, RegionKit.PacketScope(Air(3, 5, "wny", packet), names));
            foreach (byte[] bad in new[] { null, new byte[0], new byte[] { 0x88, 1, 2, 0x14 }, new byte[] { 0x88, 1, 2, 0x14, 1, 2, 3, 4, 0xC1, 1 }, new byte[] { 0x88, 1, 2, 0x15, 63, 1 } }) Eq("scope of a packet: damaged", null, RegionKit.PacketScope(bad, names));

            var e = new Env(); e.D.Code = 14; e.D.Slots[1] = "#wny"; e.D.Slots[2] = "Club"; e.Connect();
            Func<int, string, ChatMessage> last = delegate(int i, string name) { return e.S.Find("g:" + i + ":" + name).Messages.Last(); };
            uint ts = 1700000000;
            Action<byte[], byte[]> arrive = delegate(byte[] air, byte[] msg) { if (air != null) e.L.Push(air); e.D.Inbox.Enqueue(msg); e.L.Push(new byte[] { 0x83 }); e.L.Pump(); };
            arrive(Air(0, 5, "wny", packet, 1), ChannelMsg(1, ts, "Jay: hi wny"));
            Eq("message: region proven", "wny", last(1, "#wny").Scope);
            packet = RegionKit.MakeChannelText(wny, ts + 1, 0, text);
            arrive(Air(1, 5, null, packet, 1), ChannelMsg(1, ts + 1, "Jay: hi wny"));
            Eq("message: sent without a region", "*", last(1, "#wny").Scope);
            packet = RegionKit.MakeChannelText(wny, ts + 2, 0, Encoding.UTF8.GetBytes("Ann: Grüße \U0001F44D from the other side of the lake"));
            arrive(Air(0, 5, "yyz", packet), ChannelMsg(1, ts + 2, "Ann: Grüße \U0001F44D from the other side of the lake"));
            Eq("message: long text with signs from other languages", "yyz", last(1, "#wny").Scope);
            arrive(Air(0, 5, "wny", RegionKit.MakeChannelText(wny, ts + 3, 0, text)), ChannelMsg(1, ts + 3, "Jay: hi wnz"));
            Eq("message: another text at the same time is not taken for it", null, last(1, "#wny").Scope);
            arrive(Air(0, 5, "wny", RegionKit.MakeChannelText(wny, ts + 4, 0, text)), ChannelMsg(1, ts + 5, "Jay: hi wny"));
            Eq("message: another time is not taken for it", null, last(1, "#wny").Scope);
            arrive(null, ChannelMsg(1, ts + 6, "Jay: waited on the radio"));
            Eq("message: no packet overheard, no claim", null, last(1, "#wny").Scope);
            byte[] pub = RegionKit.MakeChannelText(RegionKit.PublicSecret(), ts + 7, 0, text);
            arrive(Air(0, 5, "can", pub, 3), ChannelMsg(0, ts + 7, "Jay: hi wny"));
            Eq("message: Public", "can", last(0, "Public").Scope);
            arrive(Air(0, 5, "wny", RegionKit.MakeChannelText(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 }, ts + 8, 0, text)), ChannelMsg(2, ts + 8, "Jay: hi wny"));
            Eq("message: a channel with its own key stays unknown", null, last(2, "Club").Scope);
            e.S.KnownRegions = delegate { return new[] { "wny", "secret-valley" }; };
            arrive(Air(0, 5, "secret-valley", RegionKit.MakeChannelText(wny, ts + 9, 0, text)), ChannelMsg(1, ts + 9, "Jay: hi wny"));
            Eq("message: a name the owner added", "secret-valley", last(1, "#wny").Scope);
        }

        static void MyLocation()
        {
            var e = Scoped(14, null);
            var r = new Result();
            e.S.SetLocation(42886400, -78878400, r.Cb); e.L.Pump();
            Ok("location: saved", r.Ok && e.S.Self.LatE6 == 42886400 && e.S.Self.LonE6 == -78878400 && e.L.Count(14) == 1);
            r = new Result(); e.S.SetLocation(90000001, 0, r.Cb);
            Ok("location: out of range never leaves the PC", !r.Ok && e.L.Count(14) == 1);
            r = new Result(); e.S.SetLocation(0, 0, r.Cb); e.L.Pump();
            Ok("location: cleared", r.Ok && e.S.Self.LatE6 == 0 && e.L.Last(14).Skip(1).All(b => b == 0));
            e.S.Self.ManualAdd = 1; e.S.Self.TelemetryModes = 0x15; e.S.Self.MultiAcks = 2;
            r = new Result(); e.S.ShareLocation(true, r.Cb); e.L.Pump();
            Ok("location: sharing changes only the sharing", r.Ok && e.S.Self.AdvertLocPolicy == 1 && HexOf(e.L.Last(38)) == "2601150102");
            r = new Result(); e.S.ShareLocation(false, r.Cb); e.L.Pump();
            Ok("location: private again", r.Ok && e.S.Self.AdvertLocPolicy == 0 && HexOf(e.L.Last(38)) == "2601150002");
            e.D.ErrOn.Add(14); r = new Result(); e.S.SetLocation(1000000, 1000000, r.Cb); e.L.Pump();
            Ok("location: a refusal changes nothing here", !r.Ok && e.S.Self.LatE6 == 0);
        }
    }
}