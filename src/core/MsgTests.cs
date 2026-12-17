// Self-test for the messaging additions: send again on channels, room login and logout, add contact, the packet log
// for those commands, and the room password vault. Its own small fake radio, so SessionTests stays as it is.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MeshDos
{
    static partial class MsgTests
    {
        static DateTime clk;
        static TestLog t;

        static void Ok(string name, bool cond) { t.Check(name, cond); }
        static void Eq(string name, object expected, object actual) { t.Equal(name, expected, actual); }

        // ------------------------------------------------------------------ fake radio

        static void U32(List<byte> o, uint v) { o.Add((byte)v); o.Add((byte)(v >> 8)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 24)); }
        static void Str(List<byte> o, string s, int n)
        {
            byte[] b = Encoding.UTF8.GetBytes(s);
            for (int i = 0; i < n; i++) o.Add(i < b.Length ? b[i] : (byte)0);
        }

        static byte[] Key(int seed) { var k = new byte[32]; for (int i = 0; i < 32; i++) k[i] = (byte)(seed + i); return k; }

        static byte[] ContactFrame(byte[] key, int type, string name)
        {
            var o = new List<byte> { 3 };
            o.AddRange(key); o.Add((byte)type); o.Add(0); o.Add(0xFF);
            for (int i = 0; i < 64; i++) o.Add(0);
            Str(o, name, 32);
            U32(o, 1000); U32(o, 0); U32(o, 0); U32(o, 7);
            return o.ToArray();
        }

        static byte[] Sent(uint ack, uint tmo) { var o = new List<byte> { 6, 1 }; U32(o, ack); U32(o, tmo); return o.ToArray(); }

        static byte[] LoginPush(byte code, byte[] key, byte admin)
        {
            var o = new List<byte> { code, admin };
            o.AddRange(key.Take(6));
            if (code == 0x85) { U32(o, 5); o.Add(0); o.Add(1); }
            return o.ToArray();
        }

        sealed class Dev
        {
            public byte[] Key = Enumerable.Range(0, 32).Select(i => (byte)(0xA0 + i)).ToArray();
            public readonly List<byte[]> Contacts = new List<byte[]>();
            public readonly HashSet<byte> ErrOn = new HashSet<byte>();      // answers these commands with "table full"
            public readonly HashSet<byte> Silent = new HashSet<byte>();
            public uint NextAck = 7000;
            public int ChannelSends;
            public byte Code = 9;                                           // firmware code
            public readonly string[] Slots = { "Public", "", "", "" };
            public byte[] Default = { 28 };                                 // answer to "which default region"
            public string Vars = "gps:0";
            public readonly Queue<byte[]> Inbox = new Queue<byte[]>();      // messages waiting on the radio

            public byte[] Add(string name, int seed, int type) { byte[] k = Key32(seed); Contacts.Add(ContactFrame(k, type, name)); return k; }
            static byte[] Key32(int seed) { return MsgTests.Key(seed); }

            public List<byte[]> Handle(byte[] f)
            {
                var r = new List<byte[]>();
                if (Silent.Contains(f[0])) return r;
                if (ErrOn.Contains(f[0])) { r.Add(new byte[] { 1, 3 }); return r; }
                switch (f[0])
                {
                    case 1:
                        {
                            var o = new List<byte> { 5, 1, 14, 22 };
                            o.AddRange(Key); U32(o, 0); U32(o, 0); o.Add(0); o.Add(0); o.Add(0); o.Add(0);
                            U32(o, 869618); U32(o, 62500); o.Add(8); o.Add(5); o.AddRange(Encoding.UTF8.GetBytes("Kestrel"));
                            r.Add(o.ToArray()); break;
                        }
                    case 22:
                        {
                            var o = new List<byte> { 13, Code, 50, (byte)Slots.Length, 0x39, 0x30, 0, 0 };
                            Str(o, "15 Dec 2026", 12); Str(o, "Test board", 40); Str(o, "v1.19.0", 20);
                            r.Add(o.ToArray()); break;
                        }
                    case 5: { var o = new List<byte> { 9 }; U32(o, Util.ToUnix(clk)); r.Add(o.ToArray()); break; }
                    case 4:
                        {
                            var s = new List<byte> { 2 }; U32(s, (uint)Contacts.Count); r.Add(s.ToArray());
                            r.AddRange(Contacts);
                            var e = new List<byte> { 4 }; U32(e, 7); r.Add(e.ToArray()); break;
                        }
                    case 30:
                        {
                            byte[] hit = Contacts.FirstOrDefault(c => c.Skip(1).Take(32).SequenceEqual(f.Skip(1).Take(32)));
                            r.Add(hit ?? new byte[] { 1, 2 }); break;
                        }
                    case 31:
                        if (f[1] < Slots.Length)
                        {
                            var o = new List<byte> { 18, f[1] };
                            Str(o, Slots[f[1]], 32);
                            for (int i = 0; i < 16; i++) o.Add(0x77);
                            r.Add(o.ToArray());
                        }
                        else r.Add(new byte[] { 1, 2 });
                        break;
                    case 10: r.Add(Inbox.Count > 0 ? Inbox.Dequeue() : new byte[] { 10 }); break;
                    case 20: { var o = new List<byte> { 12, 0x6E, 0x0F }; U32(o, 1); U32(o, 2); r.Add(o.ToArray()); break; }
                    case 56:
                        {
                            var o = new List<byte> { 24, f[1] };
                            for (int i = 0; i < 28; i++) o.Add(0);
                            r.Add(o.ToArray()); break;
                        }
                    case 66: r.Add(new byte[] { 29, (byte)'>', (byte)' ', (byte)'o', (byte)'n' }); break;
                    case 2: r.Add(Sent(NextAck++, 3000)); break;
                    case 3: ChannelSends++; r.Add(new byte[] { 0 }); break;
                    case 26: r.Add(Sent(0x11223344, 4000)); break;
                    case 9:
                        {
                            byte[] k = f.Skip(1).Take(32).ToArray();
                            var rec = new List<byte> { 3 };
                            rec.AddRange(k); rec.Add(f[33]); rec.Add(0); rec.Add(0xFF);
                            for (int i = 0; i < 64; i++) rec.Add(0);
                            rec.AddRange(f.Skip(100).Take(32)); U32(rec, 0); U32(rec, 0); U32(rec, 0); U32(rec, 9);
                            Contacts.Add(rec.ToArray());
                            r.Add(new byte[] { 0 }); break;
                        }
                    case 32: Slots[f[1]] = Encoding.UTF8.GetString(f, 2, 32).TrimEnd((char)0); r.Add(new byte[] { 0 }); break;
                    case 63:
                        Default = new byte[] { 28 };
                        if (f.Length == 48) Default = Default.Concat(f.Skip(1)).ToArray();
                        r.Add(new byte[] { 0 }); break;
                    case 64: r.Add(Default); break;
                    case 40: r.Add(new byte[] { 21 }.Concat(Encoding.UTF8.GetBytes(Vars)).ToArray()); break;
                    case 14: case 38: case 54: r.Add(new byte[] { 0 }); break;
                    case 29: case 15: case 13: r.Add(new byte[] { 0 }); break;
                }
                return r;
            }
        }

        sealed class FakeLink : ILink
        {
            readonly Dev dev;
            readonly Queue<byte[]> inbox = new Queue<byte[]>();
            bool pendingOpen;
            public string Name { get; set; }
            public bool IsDemo { get; set; }
            public readonly List<byte[]> Sent = new List<byte[]>();
            public event Action<byte[]> FrameReceived;
            public event Action<LinkState, string> StateChanged;
            public FakeLink(Dev d) { dev = d; Name = "Test radio"; }
            public void Open() { pendingOpen = true; }
            public void Send(byte[] frame) { Sent.Add((byte[])frame.Clone()); foreach (byte[] x in dev.Handle(frame)) inbox.Enqueue(x); }
            public void Close() { }
            public void Dispose() { }
            public void Push(byte[] f) { inbox.Enqueue(f); }
            public void Pump()
            {
                for (int guard = 0; guard < 5000 && (pendingOpen || inbox.Count > 0); guard++)
                {
                    if (pendingOpen) { pendingOpen = false; Action<LinkState, string> h = StateChanged; if (h != null) h(LinkState.Open, ""); }
                    else { Action<byte[]> g = FrameReceived; if (g != null) g(inbox.Dequeue()); }
                }
            }
            public int Count(byte code) { return Sent.Count(x => x[0] == code); }
            public byte[] Last(byte code) { return Sent.LastOrDefault(x => x[0] == code); }
        }

        sealed class Env
        {
            public Session S = new Session(delegate(Action a) { a(); }, new Store(null), new Settings());
            public Dev D = new Dev();
            public FakeLink L;
            public Env() { }
            public void Connect() { L = new FakeLink(D); S.Connect(L); L.Pump(); }
            public void Advance(int ms) { clk = clk.AddMilliseconds(ms); S.Tick(); L.Pump(); }
            public Contact Contact(string name) { return S.Contacts.First(c => c.Name == name); }
        }

        sealed class Result
        {
            public int Calls; public bool Ok; public string Text = "";
            public Action<bool, string> Cb { get { return delegate(bool ok, string s) { Calls++; Ok = ok; Text = s ?? ""; }; } }
        }

        // ------------------------------------------------------------------ entry

        public static void Run(TestLog log)
        {
            t = log;
            Func<DateTime> saved = Session.Clock;
            clk = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
            Session.Clock = delegate { return clk; };
            string tmp = Path.Combine(Path.GetTempPath(), "meshdos-msg-" + Guid.NewGuid().ToString("N"));
            try
            {
                Section("send again", SendAgain);
                Section("room login", RoomLoginTests);
                Section("room logout", RoomLogoutTests);
                Section("add contact", AddContactTests);
                Section("packet log", PacketLog);
                Section("region names and keys", RegionNames);
                Section("region frames", RegionFrames);
                Section("region around a message", RegionSending);
                Section("default region", RegionDefaults);
                Section("join and leave", JoinLeave);
                Section("region of received packets", ReceivedScope);
                Section("my location", MyLocation);
                Section("room vault", delegate { Vault(tmp); });
            }
            finally
            {
                Session.Clock = saved;
                try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (Exception) { }
            }
        }

        static void Section(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { t.Check("message test section '" + name + "' threw " + ex.GetType().Name + ": " + ex.Message, false); }
        }

        static Env Ready()
        {
            var e = new Env();
            e.D.Add("Dana", 0x10, 1);
            e.D.Add("Lodge", 0x40, 3);
            e.D.Add("Hill", 0x60, 2);
            e.Connect();
            return e;
        }

        // ------------------------------------------------------------------ send again

        static void SendAgain()
        {
            var e = Ready();
            Eq("send again: ready", SessionState.Ready, e.S.State);
            Conversation pub = e.S.Conversations.First(c => c.IsChannel);
            e.S.SendText(pub, "hello all");
            e.L.Pump();
            ChatMessage m = pub.Messages[pub.Messages.Count - 1];
            Eq("send again: channel message is sent", MsgState.Sent, m.State);
            uint ts0 = m.Timestamp;
            e.S.Retry(pub, m);
            e.L.Pump();
            Eq("send again: second channel packet", 2, e.L.Count(3));
            Eq("send again: state sent again", MsgState.Sent, m.State);
            Ok("send again: new timestamp", m.Timestamp > ts0);
            Eq("send again: still one message", 1, pub.Messages.Count(x => x.Text == "hello all"));
            uint tsFrame = BitConverter.ToUInt32(e.L.Last(3), 3);
            Eq("send again: packet carries the new timestamp", m.Timestamp, tsFrame);

            // not allowed: delivered or received messages, and messages waiting for a contact receipt
            m.State = MsgState.Delivered; e.S.Retry(pub, m); e.L.Pump();
            Eq("send again: delivered is not repeated", 2, e.L.Count(3));
            m.State = MsgState.Received; e.S.Retry(pub, m); e.L.Pump();
            Eq("send again: received is not repeated", 2, e.L.Count(3));
            m.State = MsgState.Sending; e.S.Retry(pub, m); e.L.Pump();
            Eq("send again: sending is not repeated", 2, e.L.Count(3));
            m.State = MsgState.Sent;
            var other = new ChatMessage(); other.Outgoing = false; other.State = MsgState.Sent; other.Text = "theirs";
            e.S.Retry(pub, other); e.L.Pump();
            Eq("send again: not for other people's messages", 2, e.L.Count(3));

            Conversation dana = e.S.ForContact(e.Contact("Dana"));
            e.S.SendText(dana, "private");
            e.L.Pump();
            ChatMessage pm = dana.Messages[dana.Messages.Count - 1];
            Eq("send again: contact message waits for receipt", MsgState.Sent, pm.State);
            e.S.Retry(dana, pm); e.L.Pump();
            Eq("send again: contact message in state sent is not repeated", 1, e.L.Count(2));

            // a failed channel message can be repeated, too
            e.D.ErrOn.Add(3);
            e.S.SendText(pub, "will fail");
            e.L.Pump();
            ChatMessage fm = pub.Messages[pub.Messages.Count - 1];
            Eq("send again: failed", MsgState.Failed, fm.State);
            e.D.ErrOn.Remove(3);
            e.S.Retry(pub, fm); e.L.Pump();
            Eq("send again: failed one goes out", MsgState.Sent, fm.State);
        }

        // ------------------------------------------------------------------ rooms

        static void RoomLoginTests()
        {
            var e = Ready();
            Contact room = e.Contact("Lodge");
            var r = new Result();
            Ok("login: not open at first", !e.S.RoomOpen(room));
            e.S.RoomLogin(room, "hunter2", r.Cb);
            e.L.Pump();
            byte[] fr = e.L.Last(26);
            Ok("login: packet sent", fr != null);
            Eq("login: packet length", 33 + 7, fr.Length);
            Ok("login: packet has key and password", fr.Skip(1).Take(32).SequenceEqual(room.PublicKey) && Encoding.UTF8.GetString(fr, 33, 7) == "hunter2");
            Eq("login: waits for the push", 0, r.Calls);

            var r2 = new Result();
            e.S.RoomLogin(room, "x", r2.Cb);
            Eq("login: only one at a time", 1, r2.Calls);
            Ok("login: second one refused", !r2.Ok);
            Eq("login: second one sent no packet", 1, e.L.Count(26));

            e.L.Push(LoginPush(0x85, Key(0x99), 1)); e.L.Pump();
            Eq("login: push of another room is ignored", 0, r.Calls);
            e.L.Push(new byte[] { 0x85, 0, 1, 2 }); e.L.Pump();
            Eq("login: short push is ignored", 0, r.Calls);
            e.L.Push(LoginPush(0x85, room.PublicKey, 1)); e.L.Pump();
            Eq("login: done once", 1, r.Calls);
            Ok("login: good password", r.Ok);
            Ok("login: room is open", e.S.RoomOpen(room));
            e.L.Push(LoginPush(0x86, room.PublicKey, 0)); e.L.Pump();
            Eq("login: late push does nothing", 1, r.Calls);
            Ok("login: still open after a stray push", e.S.RoomOpen(room));

            // wrong password: the failed login closes the room
            var r3 = new Result();
            e.S.RoomLogin(room, "nope", r3.Cb); e.L.Pump();
            e.L.Push(LoginPush(0x86, room.PublicKey, 0)); e.L.Pump();
            Eq("login: wrong password answered", 1, r3.Calls);
            Ok("login: wrong password fails", !r3.Ok && r3.Text.Length > 0);
            Ok("login: failed login clears room open", !e.S.RoomOpen(room));
            Ok("login: texts do not contain the password", !r3.Text.Contains("nope") && !r.Text.Contains("hunter2") && !e.S.StatusText.Contains("nope"));

            // nobody answers
            var r4 = new Result();
            e.S.RoomLogin(room, "late", r4.Cb); e.L.Pump();
            e.Advance(5000);
            Eq("login: not yet timed out", 0, r4.Calls);
            e.Advance(60000);
            Eq("login: no answer ends it once", 1, r4.Calls);
            Ok("login: no answer text", !r4.Ok && r4.Text.StartsWith("No answer", StringComparison.Ordinal));
            e.L.Push(LoginPush(0x85, room.PublicKey, 0)); e.L.Pump();
            Eq("login: answer after the timeout is ignored", 1, r4.Calls);
            Ok("login: not open after timeout", !e.S.RoomOpen(room));

            // the radio refuses
            e.D.ErrOn.Add(26);
            var r5 = new Result();
            e.S.RoomLogin(room, "abc", r5.Cb); e.L.Pump();
            Ok("login: radio error is reported", r5.Calls == 1 && !r5.Ok && r5.Text.Length > 0);
            e.D.ErrOn.Remove(26);

            // bad input sends nothing
            int before = e.L.Count(26);
            var r6 = new Result();
            e.S.RoomLogin(room, "0123456789abcdefg", r6.Cb);
            Ok("login: 16 bytes are refused", r6.Calls == 1 && !r6.Ok);
            var r7 = new Result();
            e.S.RoomLogin(room, "a\nb", r7.Cb);
            Ok("login: control characters are refused", r7.Calls == 1 && !r7.Ok);
            var r8 = new Result();
            e.S.RoomLogin(null, "a", r8.Cb);
            Ok("login: no contact is refused", r8.Calls == 1 && !r8.Ok);
            Eq("login: refused ones sent nothing", before, e.L.Count(26));
            var r9 = new Result();
            e.S.RoomLogin(room, "012345678901234", r9.Cb); e.L.Pump();
            Eq("login: 15 bytes are fine", before + 1, e.L.Count(26));
            Eq("login: 15 byte packet", 33 + 15, e.L.Last(26).Length);

            // login in progress ends when the connection drops; an open room is forgotten
            e.L.Push(LoginPush(0x85, room.PublicKey, 0)); e.L.Pump();
            Ok("login: open before drop", e.S.RoomOpen(room));
            var r10 = new Result();
            e.S.RoomLogin(room, "again", r10.Cb); e.L.Pump();
            e.S.Disconnect();
            Eq("login: drop ends the waiting login", 1, r10.Calls);
            Ok("login: drop fails it", !r10.Ok);
            Ok("login: drop clears room open", !e.S.RoomOpen(room));
            e.Connect();
            Ok("login: new connection starts closed", !e.S.RoomOpen(e.Contact("Lodge")));

            // not connected
            e.S.Disconnect();
            var r11 = new Result();
            e.S.RoomLogin(room, "a", r11.Cb);
            Ok("login: offline is refused", r11.Calls == 1 && !r11.Ok);
        }

        static void RoomLogoutTests()
        {
            var e = Ready();
            Contact room = e.Contact("Lodge");
            var r = new Result();
            e.S.RoomLogin(room, "pw", r.Cb); e.L.Pump();
            e.L.Push(LoginPush(0x85, room.PublicKey, 0)); e.L.Pump();
            Ok("logout: open", e.S.RoomOpen(room));
            var o = new Result();
            e.S.RoomLogout(room, o.Cb); e.L.Pump();
            Eq("logout: packet", 33, e.L.Last(29).Length);
            Ok("logout: key", e.L.Last(29).Skip(1).SequenceEqual(room.PublicKey));
            Ok("logout: done", o.Calls == 1 && o.Ok);
            Ok("logout: closed", !e.S.RoomOpen(room));
            var x = new Result();
            e.S.RoomLogout(null, x.Cb);
            Ok("logout: no contact is refused", x.Calls == 1 && !x.Ok);
        }

        // ------------------------------------------------------------------ add contact

        static void AddContactTests()
        {
            var e = Ready();
            byte[] nk = Key(0x70);
            var r = new Result();
            e.S.AddContact(nk, "New Person\n", ContactType.Chat, r.Cb); e.L.Pump();
            Ok("add: done", r.Calls == 1 && r.Ok);
            byte[] fr = e.L.Last(9);
            Ok("add: packet", fr != null && fr.Length == 144 && fr.Skip(132).All(b => b == 0));
            Ok("add: key", fr.Skip(1).Take(32).SequenceEqual(nk));
            Eq("add: type", (byte)1, fr[33]);
            Eq("add: flags", (byte)0, fr[34]);
            Eq("add: path length", (byte)0xFF, fr[35]);
            Ok("add: empty path", fr.Skip(36).Take(64).All(b => b == 0));
            Eq("add: name", "New Person", Encoding.UTF8.GetString(fr, 100, 10));
            Ok("add: name is padded", fr.Skip(110).Take(22).All(b => b == 0));
            Ok("add: last advert is 0", fr.Skip(132).Take(4).All(b => b == 0));
            Contact c = e.S.Contacts.FirstOrDefault(x => x.PublicKey.SequenceEqual(nk));
            Ok("add: contact is in Contacts", c != null && c.OnDevice && c.Type == ContactType.Chat);
            Eq("add: contact name", "New Person", c == null ? "" : c.Name);

            var again = new Result();
            e.S.AddContact(nk, "New Person", ContactType.Chat, again.Cb);
            Ok("add: contact already there is refused", again.Calls == 1 && !again.Ok);
            var own = new Result();
            e.S.AddContact(e.D.Key, "Me", ContactType.Chat, own.Cb);
            Ok("add: own key is refused", own.Calls == 1 && !own.Ok);
            var bad = new Result();
            e.S.AddContact(new byte[5], "Short", ContactType.Chat, bad.Cb);
            Ok("add: bad key is refused", bad.Calls == 1 && !bad.Ok);
            var noname = new Result();
            e.S.AddContact(Key(0x20), " \n ", ContactType.Chat, noname.Cb);
            Ok("add: empty name is refused", noname.Calls == 1 && !noname.Ok);
            var none = new Result();
            e.S.AddContact(Key(0x20), "X", ContactType.None, none.Cb);
            Ok("add: unknown type is refused", none.Calls == 1 && !none.Ok);
            Eq("add: refused ones sent nothing", 1, e.L.Count(9));

            var long1 = new Result();
            e.S.AddContact(Key(0x30), new string('W', 60), ContactType.Repeater, long1.Cb); e.L.Pump();
            Ok("add: long name is cut", long1.Ok && e.L.Last(9)[100 + 31] == 0 && e.L.Last(9)[100 + 30] == (byte)'W');

            e.D.ErrOn.Add(9);
            var full = new Result();
            e.S.AddContact(Key(0x50), "Full", ContactType.Room, full.Cb); e.L.Pump();
            Ok("add: radio error is reported", full.Calls == 1 && !full.Ok && full.Text.Length > 0);
            Ok("add: not in Contacts after an error", !e.S.Contacts.Any(x => x.Name == "Full"));
        }

        // ------------------------------------------------------------------ packet log

        static void PacketLog()
        {
            var e = Ready();
            Contact room = e.Contact("Lodge");
            var r = new Result();
            e.S.RoomLogin(room, "TopSecret1", r.Cb); e.L.Pump();
            PacketEntry p = e.S.Packets.Last(x => x.Tx && x.Code == 26);
            Ok("log: login is marked hidden", p.Redacted);
            Eq("log: login logged in full length", 33 + 10, p.Data.Length);
            Ok("log: key kept", p.Data.Skip(1).Take(32).SequenceEqual(room.PublicKey));
            Ok("log: everything after the key is zero", p.Data.Skip(33).All(b => b == 0));
            Ok("log: summary hides the password", !p.Summary.Contains("TopSecret1") && p.Summary.Contains("password hidden"));
            Ok("log: nothing in the packets shows the password", e.S.Packets.All(x => Encoding.UTF8.GetString(x.Data).IndexOf("TopSecret1", StringComparison.Ordinal) < 0 && x.Summary.IndexOf("TopSecret1", StringComparison.Ordinal) < 0));
            Ok("log: nothing in the status shows the password", e.S.StatusText.IndexOf("TopSecret1", StringComparison.Ordinal) < 0);
            // the frame builder cannot hide it, only Describe: a direct check on the redaction itself
            PacketEntry d = Proto.Describe(Proto.Login(room.PublicKey, "abc"), true);
            Ok("log: Describe zeroes the password", d.Redacted && d.Data.Skip(33).All(b => b == 0) && d.Data.Length == 36);

            PacketEntry out29 = Proto.Describe(Proto.Logout(room.PublicKey), true);
            Ok("log: logout summary", out29.Summary.StartsWith("Log out of ", StringComparison.Ordinal) && !out29.Redacted);
            Ok("log: logout name", out29.Name == "Log out");
            byte[] add = Proto.AddContact(Key(3), ContactType.Room, "Lodge Two");
            PacketEntry d9 = Proto.Describe(add, true);
            Ok("log: add contact summary", d9.Summary == "Add Lodge Two (Room) to the radio");
            Ok("log: add contact short frame", Proto.Describe(new byte[] { 9, 1, 2 }, true).Summary == "Incomplete");
            Ok("log: logout short frame", Proto.Describe(new byte[] { 29 }, true).Summary == "Incomplete");
            PacketEntry ok = Proto.Describe(LoginPush(0x85, room.PublicKey, 1), false);
            Ok("log: login ok summary", ok.Summary.StartsWith("Logged in as admin to ", StringComparison.Ordinal));
            PacketEntry bad = Proto.Describe(LoginPush(0x86, room.PublicKey, 0), false);
            Ok("log: login failed summary", bad.Summary.StartsWith("Login refused by ", StringComparison.Ordinal));
            Ok("log: login push too short", Proto.Describe(new byte[] { 0x85, 0 }, false).Summary == "Incomplete");
            // a CLI reply is still a CLI reply, not a logout
            Ok("log: reply 29 is a CLI reply", Proto.Describe(new byte[] { 29, (byte)'o', (byte)'k' }, false).Summary == "ok");
            Ok("log: login builder cuts at 15 bytes", Proto.Login(room.PublicKey, "0123456789abcdefgh").Length == 33 + 15);
            bool threw = false;
            try { Proto.Login(new byte[3], "x"); } catch (ArgumentException ex) { threw = true; Ok("log: exception does not carry the password", !ex.Message.Contains("x ")); }
            Ok("log: bad key throws ArgumentException", threw);
            bool ok2; bool adm; byte[] pf;
            Ok("log: TryLoginPush rejects other codes", !Proto.TryLoginPush(new byte[] { 0x82, 0, 1, 2, 3, 4, 5, 6 }, out ok2, out adm, out pf));
            Ok("log: TryLoginPush reads prefix", Proto.TryLoginPush(LoginPush(0x85, Key(5), 1), out ok2, out adm, out pf) && ok2 && adm && pf.SequenceEqual(Key(5).Take(6)));
        }

        // ------------------------------------------------------------------ vault

        static void Vault(string tmp)
        {
            string dir = Path.Combine(tmp, "vault");
            var v = new RoomVault(dir);
            Ok("vault: empty at first", !v.Has("AABBCCDDEEFF") && v.Get("AABBCCDDEEFF") == null);
            Ok("vault: set", v.Set("aabbccddeeff", "Sup3r Secret"));
            Ok("vault: has (any case)", v.Has("AABBCCDDEEFF") && v.Has("aabbccddeeff"));
            Eq("vault: get", "Sup3r Secret", v.Get("AABBCCDDEEFF"));
            string file = Path.Combine(dir, "rooms.json");
            Ok("vault: file written", File.Exists(file));
            string raw = File.ReadAllText(file);
            Ok("vault: file does not contain the password", raw.IndexOf("Sup3r", StringComparison.Ordinal) < 0 && raw.IndexOf("Secret", StringComparison.Ordinal) < 0);
            string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("Sup3r Secret"));
            Ok("vault: file does not contain it as base64 either", raw.IndexOf(b64, StringComparison.Ordinal) < 0);
            Ok("vault: file is JSON with the key", raw.Contains("AABBCCDDEEFF"));
            var v2 = new RoomVault(dir);
            Eq("vault: round trip from the file", "Sup3r Secret", v2.Get("AABBCCDDEEFF"));
            Ok("vault: replace", v2.Set("AABBCCDDEEFF", "other") && v2.Get("AABBCCDDEEFF") == "other");
            Ok("vault: second room", v2.Set("112233445566", "pw2") && v2.Has("112233445566"));
            v2.Remove("AABBCCDDEEFF");
            Ok("vault: removed", !v2.Has("AABBCCDDEEFF") && v2.Has("112233445566"));
            var v3 = new RoomVault(dir);
            Ok("vault: removal is saved", !v3.Has("AABBCCDDEEFF") && v3.Get("112233445566") == "pw2");
            Ok("vault: long key text uses its first 12 digits", v3.Has("112233445566AABB"));
            Ok("vault: bad key is refused", !v3.Set("zz", "a") && !v3.Set("11223344556g", "a") && !v3.Has("") && !v3.Has(null));
            Ok("vault: empty password is refused", !v3.Set("AABBCCDDEEFF", "") && !v3.Set("AABBCCDDEEFF", null));
            Ok("vault: huge password is refused", !v3.Set("AABBCCDDEEFF", new string('x', 500)));
            v3.Remove("nothing"); v3.Remove(null);

            File.WriteAllText(file, "{ this is not json");
            var bad = new RoomVault(dir);
            Ok("vault: damaged file gives an empty vault", !bad.Has("112233445566") && bad.Get("112233445566") == null);
            Ok("vault: can write again after damage", bad.Set("112233445566", "fresh") && new RoomVault(dir).Get("112233445566") == "fresh");
            File.WriteAllText(file, "{\"v\":1,\"rooms\":{\"112233445566\":\"not-base64-at-all!\"}}");
            var junk = new RoomVault(dir);
            Ok("vault: unreadable entry gives null, no throw", junk.Has("112233445566") && junk.Get("112233445566") == null);

            var mem = new RoomVault(null);
            Ok("vault: memory only works", mem.Set("AABBCCDDEEFF", "m") && mem.Get("AABBCCDDEEFF") == "m");
            mem.Remove("AABBCCDDEEFF");
            Ok("vault: memory only remove", !mem.Has("AABBCCDDEEFF"));
            var blocked = new RoomVault(Path.Combine(file, "sub"));       // a folder below a file cannot be made
            Ok("vault: unwritable folder fails softly and keeps nothing", !blocked.Set("AABBCCDDEEFF", "x") && !blocked.Has("AABBCCDDEEFF"));
        }
    }
}
