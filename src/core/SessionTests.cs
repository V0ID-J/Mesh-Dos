// Self-test for Session and Store: a scripted fake radio on a fake link, a fake clock and a temp folder.
// The fake radio builds its frames by hand from the firmware layouts, so Proto is tested from the other side too.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace MeshDos
{
    static class SessionTests
    {
        static DateTime clk;
        static TestLog t;

        // ------------------------------------------------------------------ fake frames (device side)

        static class F
        {
            public static readonly byte[] Err6 = { 1, 6 };
            public static readonly byte[] Ok = { 0 };
            public static readonly byte[] NoMore = { 10 };

            static void U32(List<byte> o, uint v) { o.Add((byte)v); o.Add((byte)(v >> 8)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 24)); }
            static void U16(List<byte> o, int v) { o.Add((byte)v); o.Add((byte)(v >> 8)); }
            static void Str(List<byte> o, string s, int n)
            {
                byte[] b = Encoding.UTF8.GetBytes(s);
                for (int i = 0; i < n; i++) o.Add(i < b.Length ? b[i] : (byte)0);
            }

            public static byte[] SelfInfo(byte[] key, string name, uint freqKHz, uint bwHz, int sf, int cr)
            {
                var o = new List<byte> { 5, 1, 14, 22 };
                o.AddRange(key);
                U32(o, 0); U32(o, 0);
                o.Add(0); o.Add(0); o.Add(0); o.Add(0);
                U32(o, freqKHz); U32(o, bwHz); o.Add((byte)sf); o.Add((byte)cr);
                o.AddRange(Encoding.UTF8.GetBytes(name));
                return o.ToArray();
            }

            public static byte[] DeviceInfo(bool repeatKnown, bool repeat, int maxChannels)
            {
                var o = new List<byte> { 13, 9, 50, (byte)maxChannels, 0x39, 0x30, 0, 0 };     // bytes 4-7 hold a PIN
                Str(o, "15 Dec 2026", 12); Str(o, "Test board", 40); Str(o, "v1.19.0", 20);
                if (repeatKnown) { o.Add((byte)(repeat ? 1 : 0)); o.Add(0); }
                return o.ToArray();
            }

            public static byte[] Time(uint v) { var o = new List<byte> { 9 }; U32(o, v); return o.ToArray(); }

            public static byte[] Contact(byte[] key, int type, string name, uint lastAdvert, byte code)
            {
                var o = new List<byte> { code };
                o.AddRange(key); o.Add((byte)type); o.Add(0); o.Add(0xFF);
                for (int i = 0; i < 64; i++) o.Add(0);
                Str(o, name, 32);
                U32(o, lastAdvert); U32(o, 0); U32(o, 0); U32(o, 7);
                return o.ToArray();
            }

            public static byte[] ContactsStart(int n) { var o = new List<byte> { 2 }; U32(o, (uint)n); return o.ToArray(); }
            public static byte[] ContactsEnd() { var o = new List<byte> { 4 }; U32(o, 7); return o.ToArray(); }

            public static byte[] Channel(int idx, string name)
            {
                var o = new List<byte> { 18, (byte)idx };
                Str(o, name, 32);
                for (int i = 0; i < 16; i++) o.Add(0x77);                                     // the channel secret
                return o.ToArray();
            }

            public static byte[] Msg(byte[] prefix6, int pathLen, byte txt, uint ts, string text, byte[] signer4)
            {
                var o = new List<byte> { 16, 20, 0, 0 };
                for (int i = 0; i < 6; i++) o.Add(prefix6[i]);
                o.Add((byte)pathLen); o.Add(txt); U32(o, ts);
                if (txt == 2) o.AddRange(signer4);
                o.AddRange(Encoding.UTF8.GetBytes(text));
                return o.ToArray();
            }

            public static byte[] ChanMsg(int idx, uint ts, string text)
            {
                var o = new List<byte> { 17, 20, 0, 0, (byte)idx, 0xFF, 0 };
                U32(o, ts);
                o.AddRange(Encoding.UTF8.GetBytes(text));
                return o.ToArray();
            }

            public static byte[] Sent(bool flood, uint ack, uint timeoutMs)
            {
                var o = new List<byte> { 6, (byte)(flood ? 1 : 0) };
                U32(o, ack); U32(o, timeoutMs);
                return o.ToArray();
            }

            public static byte[] Confirmed(uint ack, uint trip) { var o = new List<byte> { 0x82 }; U32(o, ack); U32(o, trip); return o.ToArray(); }

            public static byte[] KeyPush(byte code, byte[] key) { var o = new List<byte> { code }; o.AddRange(key); return o.ToArray(); }

            public static byte[] Battery(int mv, uint used, uint total) { var o = new List<byte> { 12 }; U16(o, mv); U32(o, used); U32(o, total); return o.ToArray(); }

            public static byte[] Stats(int type)
            {
                var o = new List<byte> { 24, (byte)type };
                if (type == 0) { U16(o, 3950); U32(o, 4000); U16(o, 0); o.Add(0); }
                else if (type == 1) { U16(o, -110); o.Add(unchecked((byte)(sbyte)-90)); o.Add(20); U32(o, 10); U32(o, 20); }
                else for (int i = 0; i < 7; i++) U32(o, (uint)(i + 1));
                return o.ToArray();
            }

            public static byte[] Cli(string s) { var o = new List<byte> { 29 }; o.AddRange(Encoding.UTF8.GetBytes(s)); return o.ToArray(); }
        }

        // ------------------------------------------------------------------ fake radio and link

        sealed class Dev
        {
            public byte[] Key = Enumerable.Range(0, 32).Select(i => (byte)(0xA0 + i)).ToArray();
            public string Name = "Kestrel";
            public uint DevTime;
            public int MaxChannels = 4;
            public string[] ChannelNames = { "Public", "", "Hikers", "" };
            public readonly List<byte[]> ContactFrames = new List<byte[]>();
            public readonly Queue<byte[]> Messages = new Queue<byte[]>();
            public bool RepeatKnown = true, Repeat;
            public string BuzzerReply = "> on";
            public bool SilentAll;
            public readonly HashSet<byte> Silent = new HashSet<byte>();
            public readonly HashSet<byte> ErrOn = new HashSet<byte>();
            public uint NextAck = 5000, AckTimeout = 3000;
            public bool AckZero;
            public readonly List<uint> Acks = new List<uint>();
            public Func<byte[], List<byte[]>> Hook;
            public bool Noisy;                                  // radio-packet and "message waiting" pushes between the reply frames

            public byte[] AddContact(string name, byte seed, int type)
            {
                byte[] key = new byte[32];
                for (int i = 0; i < 32; i++) key[i] = (byte)(seed + i);
                ContactFrames.Add(F.Contact(key, type, name, 1000, 3));
                return key;
            }

            static byte[] Prefix(byte[] key) { return key.Take(6).ToArray(); }
            public void QueueFrom(byte[] key, string text, uint ts) { Messages.Enqueue(F.Msg(Prefix(key), 0xFF, 0, ts, text, null)); }

            public List<byte[]> Handle(byte[] f)
            {
                if (Hook != null) { List<byte[]> h = Hook(f); if (h != null) return h; }
                if (SilentAll || Silent.Contains(f[0])) return null;
                var r = new List<byte[]>();
                if (ErrOn.Contains(f[0])) { r.Add(F.Err6); return r; }
                switch (f[0])
                {
                    case 1: r.Add(F.SelfInfo(Key, Name, 869618, 62500, 8, 5)); break;
                    case 22: r.Add(F.DeviceInfo(RepeatKnown, Repeat, MaxChannels)); break;
                    case 5: r.Add(F.Time(DevTime)); break;
                    case 6:
                        {
                            uint v = BitConverter.ToUInt32(f, 1);
                            if (v >= DevTime) { DevTime = v; r.Add(F.Ok); }
                            else r.Add(F.Err6);                         // the firmware answers ERR_CODE_ILLEGAL_ARG for an earlier time
                            break;
                        }
                    case 4:
                        r.Add(F.ContactsStart(ContactFrames.Count));
                        r.AddRange(ContactFrames);
                        r.Add(F.ContactsEnd());
                        break;
                    case 30:
                        {
                            byte[] hit = ContactFrames.FirstOrDefault(c => c.Skip(1).Take(32).SequenceEqual(f.Skip(1).Take(32)));
                            if (hit != null) r.Add(hit); else r.Add(new byte[] { 1, 2 });
                            break;
                        }
                    case 31:
                        // any slot below the maximum answers; an unused slot has an empty name
                        if (f[1] < MaxChannels) r.Add(F.Channel(f[1], f[1] < ChannelNames.Length ? ChannelNames[f[1]] : ""));
                        else r.Add(new byte[] { 1, 2 });
                        break;
                    case 10: r.Add(Messages.Count > 0 ? Messages.Dequeue() : F.NoMore); break;
                    case 20: r.Add(F.Battery(3950, 120, 1024)); break;
                    case 56: r.Add(F.Stats(f[1])); break;
                    case 66:
                        {
                            string s = Encoding.ASCII.GetString(f, 1, f.Length - 1);
                            r.Add(F.Cli(s == "get buzzer" ? BuzzerReply : "OK"));
                            break;
                        }
                    case 2:
                        {
                            uint ack = AckZero ? 0 : NextAck++;
                            Acks.Add(ack);
                            r.Add(F.Sent(true, ack, AckTimeout));
                            break;
                        }
                    case 3: r.Add(F.Ok); break;
                    case 7: case 8: case 11: case 12: case 13: case 15: r.Add(F.Ok); break;
                    case 19: break;                                     // restarts without a reply
                }
                if (Noisy && r.Count > 0)
                {
                    var mixed = new List<byte[]>();
                    for (int i = 0; i < r.Count; i++)
                    {
                        mixed.Add(r[i]);
                        if (i % 7 == 3 || r.Count == 1) mixed.Add(new byte[] { 0x88, 40, 0xF6, 1, 2, 3, 4 });
                        if (i % 50 == 25) mixed.Add(new byte[] { 0x83 });
                        if (r.Count == 1 && f[0] == 31 && f[1] == 10) mixed.Add(new byte[] { 0x83 });
                    }
                    return mixed;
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
            public bool Opened, Closed, Disposed, ThrowOnSend;
            public Action<byte[]> OnSend;
            public event Action<byte[]> FrameReceived;
            public event Action<LinkState, string> StateChanged;

            public FakeLink(Dev d) { dev = d; Name = "Test radio"; }
            public void Open() { Opened = true; pendingOpen = true; }
            public void Send(byte[] frame)
            {
                if (ThrowOnSend) throw new IOException("gone");
                Sent.Add((byte[])frame.Clone());
                if (OnSend != null) OnSend(frame);
                List<byte[]> r = dev == null ? null : dev.Handle(frame);
                if (r != null) foreach (byte[] x in r) inbox.Enqueue(x);
            }
            public void Close() { Closed = true; }
            public void Dispose() { Disposed = true; }

            public void Push(byte[] f) { inbox.Enqueue(f); }
            public void RaiseState(LinkState s, string text) { Action<LinkState, string> h = StateChanged; if (h != null) h(s, text); }
            public void Raise(byte[] f) { Action<byte[]> h = FrameReceived; if (h != null) h(f); }

            public void Pump()
            {
                for (int guard = 0; guard < 20000 && (pendingOpen || inbox.Count > 0); guard++)
                {
                    if (pendingOpen) { pendingOpen = false; RaiseState(LinkState.Open, ""); }
                    else Raise(inbox.Dequeue());
                }
            }

            public string Codes() { return string.Join(",", Sent.Select(x => x[0].ToString()).ToArray()); }
            public int Count(byte code) { return Sent.Count(x => x[0] == code); }
        }

        sealed class Env
        {
            public Settings Set = new Settings();
            public Session S;
            public Dev D = new Dev();
            public FakeLink L;
            public readonly List<SessionState> States = new List<SessionState>();
            public readonly List<Action> Deferred = new List<Action>();
            public bool Defer;
            public int Received, Updates;

            public Env(Store store)
            {
                S = new Session(delegate(Action a) { if (Defer) Deferred.Add(a); else a(); }, store ?? new Store(null), Set);
                S.StateChanged += delegate(SessionState s) { States.Add(s); };
                S.MessageReceived += delegate(Conversation c, ChatMessage m) { Received++; };
                S.MessageUpdated += delegate(Conversation c, ChatMessage m) { Updates++; };
                D.DevTime = Util.ToUnix(clk);
            }

            public FakeLink Connect() { return Connect(new FakeLink(D)); }
            public FakeLink Connect(FakeLink l) { L = l; S.Connect(l); l.Pump(); return l; }
            public void Advance(int ms) { clk = clk.AddMilliseconds(ms); S.Tick(); if (L != null) L.Pump(); }
            public void Pump() { L.Pump(); }
            public Contact Contact(string name) { return S.Contacts.First(c => c.Name == name); }
            public Conversation ConvOf(string name) { return S.ForContact(Contact(name)); }
            public Conversation Chan(string name) { return S.Conversations.First(c => c.IsChannel && c.Title == name); }
            public void RunDeferred() { var l = Deferred.ToArray(); Deferred.Clear(); foreach (Action a in l) a(); }
        }

        static void Ok(string name, bool cond) { t.Check(name, cond); }
        static void Eq(string name, object expected, object actual) { t.Equal(name, expected, actual); }
        static string Names(IEnumerable<string> n) { return string.Join(",", n.ToArray()); }

        static Env Ready(Action<Dev> setup)
        {
            var e = new Env(null);
            if (setup != null) setup(e.D);
            e.Connect();
            return e;
        }

        // ------------------------------------------------------------------ entry

        public static void Run(TestLog log)
        {
            t = log;
            Func<DateTime> saved = Session.Clock;
            string tmp = Path.Combine(Path.GetTempPath(), "meshdos-test-" + Guid.NewGuid().ToString("N"));
            clk = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
            Session.Clock = delegate { return clk; };
            try
            {
                Section("handshake", Handshake);
                Section("clock rule", ClockRule);
                Section("error replies", ErrorReplies);
                Section("timeouts", Timeouts);
                Section("contacts", ContactsSection);
                Section("delivery", Delivery);
                Section("channel", ChannelSection);
                Section("link drop", LinkDrop);
                Section("stale events", StaleEvents);
                Section("incoming", Incoming);
                Section("pushes and queue", Pushes);
                Section("device writes", DeviceWrites);
                Section("settings file", delegate { SettingsFile(tmp); });
                Section("history file", delegate { HistoryFile(tmp); });
                Section("history in session", delegate { HistoryInSession(tmp); });
                Section("review fixes", delegate { Fixes(tmp); });
                Section("trace flow", TraceFlow);
                Section("trace kinds", TraceKinds);
                Section("trace outcomes", TraceOutcomes);
                Section("trace disconnect", TraceDisconnect);
                Section("heard paths", HeardPaths);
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
            catch (Exception ex) { t.Check("session test section '" + name + "' threw " + ex.GetType().Name + ": " + ex.Message, false); }
        }

        // ------------------------------------------------------------------ sections

        static void Handshake()
        {
            var e = new Env(null);
            byte[] zed = e.D.AddContact("Zed", 0x30, 1);
            byte[] alice = e.D.AddContact("alice", 0x20, 1);
            byte[] bob = e.D.AddContact("Bob", 0x10, 1);
            e.D.DevTime = Util.ToUnix(clk) - 100;
            e.D.Messages.Enqueue(F.Msg(bob.Take(6).ToArray(), 2, 0, 111, "hi there", null));
            e.D.Messages.Enqueue(F.ChanMsg(0, 222, "Dana: morning all"));
            e.Connect();
            Eq("handshake: ready", SessionState.Ready, e.S.State);
            Eq("handshake: command order", "1,22,5,6,4,31,31,31,31,10,10,10,20,56,56,56,66", e.L.Codes());
            Eq("handshake: state events", "Connecting,Syncing,Ready", string.Join(",", e.States.Select(s => s.ToString()).ToArray()));
            Eq("handshake: self name", "Kestrel", e.S.Self.Name);
            Eq("handshake: self radio", 869618u, e.S.Self.FreqKHz);
            Eq("handshake: device channels", 4, e.S.Device.MaxChannels);
            Eq("handshake: contacts sorted by name", "alice,Bob,Zed", Names(e.S.Contacts.Select(c => c.Name)));
            Eq("handshake: channels with a name only", "Public,Hikers", Names(e.S.Channels.Select(c => c.Name)));
            Eq("handshake: channel index kept", 2, e.S.Channels[1].Index);
            Ok("handshake: channels come first", e.S.Conversations[0].IsChannel && e.S.Conversations[1].IsChannel && !e.S.Conversations[2].IsChannel);
            Eq("handshake: two messages received", 2, e.Received);
            Conversation bc = e.S.Find(e.Contact("Bob").ConversationId);
            Ok("handshake: Bob conversation", bc != null && bc.Messages.Count == 1);
            Eq("handshake: message text", "hi there", bc.Messages[0].Text);
            Eq("handshake: message sender is contact name", "Bob", bc.Messages[0].Sender);
            Eq("handshake: hops", 2, bc.Messages[0].Hops);
            Eq("handshake: snr", 5.0, bc.Messages[0].Snr);
            Eq("handshake: unread", 1, bc.Unread);
            Conversation pub = e.Chan("Public");
            Eq("handshake: channel sender split", "Dana", pub.Messages[0].Sender);
            Eq("handshake: channel text", "morning all", pub.Messages[0].Text);
            Eq("handshake: total unread", 2, e.S.TotalUnread);
            Eq("handshake: clock was set to PC time", Util.ToUnix(clk), BitConverter.ToUInt32(e.L.Sent[3], 1));
            Ok("handshake: device clock follows", e.S.DeviceClockUtc.HasValue && Math.Abs((e.S.DeviceClockUtc.Value - clk).TotalSeconds) < 2);
            clk = clk.AddSeconds(10);
            Ok("handshake: device clock advances", Math.Abs((e.S.DeviceClockUtc.Value - clk).TotalSeconds) < 2);
            Eq("handshake: battery", 3950, e.S.Battery.MilliVolts);
            Ok("handshake: stats", e.S.Stats.HasCore && e.S.Stats.HasRadio && e.S.Stats.HasPackets && e.S.Stats.Recv == 1);
            Eq("handshake: buzzer", "on", e.S.Buzzer);
            Ok("handshake: status text", e.S.StatusText.Contains("Kestrel"));
            PacketEntry di = e.S.Packets.FirstOrDefault(p => p.Code == 13 && !p.Tx);
            Ok("handshake: device info packet is redacted", di != null && di.Redacted && di.Data[4] == 0 && di.Data[5] == 0);
            PacketEntry ci = e.S.Packets.FirstOrDefault(p => p.Code == 18);
            Ok("handshake: channel secret is redacted", ci != null && ci.Redacted && ci.Data.Skip(34).Take(16).All(b => b == 0));
            Ok("handshake: packets logged both ways", e.S.Packets.Any(p => p.Tx) && e.S.Packets.Any(p => !p.Tx) && e.S.Packets.Count <= 500);
            e.S.ClearPackets();
            Eq("handshake: packets cleared", 0, e.S.Packets.Count);
            e.S.MarkRead(bc);
            Eq("handshake: mark read", 0, bc.Unread);
            Eq("handshake: total unread after read", 1, e.S.TotalUnread);
        }

        static string ClockCodes(int deviceOffsetSec, bool auto)
        {
            var e = new Env(null);
            e.Set.AutoClock = auto;
            e.D.DevTime = (uint)((long)Util.ToUnix(clk) + deviceOffsetSec);
            e.Connect();
            return e.L.Codes();
        }

        static void ClockRule()
        {
            Ok("clock: device 100 s behind is set", ClockCodes(-100, true).Contains(",5,6,"));
            Ok("clock: device 3 s behind is set", ClockCodes(-3, true).Contains(",5,6,"));
            Ok("clock: device 2 s behind is left", !ClockCodes(-2, true).Contains(",6,"));
            Ok("clock: device 1 s behind is left", !ClockCodes(-1, true).Contains(",6,"));
            Ok("clock: device ahead is never set", !ClockCodes(500, true).Contains(",6,"));
            Ok("clock: setting off means never", !ClockCodes(-500, false).Contains(",6,"));
            var e = Ready(d => d.DevTime = Util.ToUnix(clk) + 50);
            bool? ok = null; string text = null;
            e.S.SyncClock(delegate(bool o, string s) { ok = o; text = s; });
            e.Pump();
            Ok("clock: manual sync refuses when device is ahead", ok == false && !string.IsNullOrEmpty(text) && e.L.Count(6) == 0);
            e = Ready(d => d.DevTime = Util.ToUnix(clk) - 40);
            ok = null;
            e.S.SyncClock(delegate(bool o, string s) { ok = o; text = s; });
            e.Pump();
            Ok("clock: manual sync sets a late device", ok == true && e.D.DevTime >= Util.ToUnix(clk));
        }

        static void ErrorReplies()
        {
            var e = Ready(d => d.ErrOn.Add(1));
            Eq("errors: app start error goes offline", SessionState.Offline, e.S.State);
            Ok("errors: friendly status", e.S.StatusText.Length > 0 && !e.S.StatusText.Contains("Exception"));
            Ok("errors: link closed after failure", e.L.Closed && e.L.Disposed);
            e = Ready(d => d.ErrOn.Add(22));
            Eq("errors: device query error goes offline", SessionState.Offline, e.S.State);
            e = Ready(d => { d.ErrOn.Add(6); d.DevTime = Util.ToUnix(clk) - 100; });
            Eq("errors: set time error is not fatal", SessionState.Ready, e.S.State);
            e = Ready(d => d.ChannelNames = new string[0]);
            Ok("errors: no channels still ready", e.S.State == SessionState.Ready && e.S.Channels.Count == 0);
            e = Ready(d => d.BuzzerReply = "Unknown command");
            Eq("errors: buzzer unsupported by text", "", e.S.Buzzer);
            e = Ready(d => d.ErrOn.Add(66));
            Ok("errors: buzzer unsupported by error", e.S.State == SessionState.Ready && e.S.Buzzer == "");
            e = Ready(d => d.AddContact("Bob", 0x10, 1));
            e.D.ErrOn.Add(2);
            Conversation c = e.ConvOf("Bob");
            e.S.SendText(c, "hello");
            e.Pump();
            ChatMessage m = c.Messages[0];
            Eq("errors: send error marks failed", MsgState.Failed, m.State);
            Eq("errors: send error text", Proto.ErrorText(F.Err6), m.Error);
            Eq("errors: session stays ready", SessionState.Ready, e.S.State);
        }

        static void Timeouts()
        {
            var e = Ready(d => d.AddContact("Bob", 0x10, 1));
            Conversation c = e.ConvOf("Bob");
            e.D.Silent.Add(2);
            e.S.SendText(c, "one");
            e.Pump();
            Eq("timeouts: command in flight is Sending", MsgState.Sending, c.Messages[0].State);
            e.Advance(4900);
            Eq("timeouts: not yet after 4.9 s", MsgState.Sending, c.Messages[0].State);
            e.Advance(200);
            Eq("timeouts: 5 s timeout fails the message", MsgState.Failed, c.Messages[0].State);
            Ok("timeouts: plain timeout text", c.Messages[0].Error.Length > 0);
            Eq("timeouts: one timeout keeps the link", SessionState.Ready, e.S.State);
            e.D.Silent.Remove(2);
            e.S.SendText(c, "two");
            e.L.Push(F.Sent(true, 111, 3000));          // late answer to "one"
            e.Pump();
            Eq("timeouts: next command waits during the quiet period", 1, e.L.Count(2));
            Eq("timeouts: late reply did not satisfy the next command", MsgState.Sending, c.Messages[1].State);
            e.Advance(1600);
            Eq("timeouts: next command goes out after the quiet period", 2, e.L.Count(2));
            Eq("timeouts: and gets its own reply", MsgState.Sent, c.Messages[1].State);
            e.L.Push(F.Confirmed(111, 5));
            e.Pump();
            Eq("timeouts: late ack of the lost one is not matched", MsgState.Sent, c.Messages[1].State);

            e = Ready(d => d.AddContact("Bob", 0x10, 1));
            c = e.ConvOf("Bob");
            e.D.SilentAll = true;
            e.S.SendText(c, "a");
            e.Pump();
            e.Advance(5100);
            e.S.SendText(c, "b");
            e.Advance(1600);
            e.Advance(5100);
            Eq("timeouts: two in a row disconnect", SessionState.Offline, e.S.State);
            Ok("timeouts: reason is shown", e.S.StatusText.Contains("answering"));
            Eq("timeouts: in-flight message failed", MsgState.Failed, c.Messages[1].State);
            Eq("timeouts: conversations stay readable", 2, c.Messages.Count);

            e = Ready(d => d.AddContact("Bob", 0x10, 1));
            e.D.Hook = f => f[0] == 4 ? new List<byte[]> { F.ContactsStart(3) } : null;
            bool? res = null;
            e.S.RefreshContacts(delegate(bool ok, string s) { res = ok; });
            e.Pump();
            for (int i = 0; i < 3; i++)
            {
                e.Advance(3000);
                e.L.Push(F.Contact(Enumerable.Repeat((byte)(0x50 + i), 32).ToArray(), 1, "N" + i, 1, 3));
                e.Pump();
            }
            e.Advance(3000);
            e.L.Push(F.ContactsEnd());
            e.Pump();
            Ok("timeouts: each contact refreshes the timeout", res == true && e.S.Contacts.Count == 3 && e.S.State == SessionState.Ready);

            e = Ready(d => d.AddContact("Bob", 0x10, 1));
            e.D.Hook = f => f[0] == 4 ? new List<byte[]> { F.ContactsStart(3) } : null;
            res = null;
            e.S.RefreshContacts(delegate(bool ok, string s) { res = ok; });
            e.Pump();
            e.Advance(5100);
            Ok("timeouts: stalled contact list fails", res == false);
            Eq("timeouts: old contacts kept", "Bob", Names(e.S.Contacts.Select(x => x.Name)));
        }

        static void ContactsSection()
        {
            var e = Ready(d => { d.AddContact("Bob", 0x10, 1); d.AddContact("alice", 0x20, 1); });
            Conversation bc = e.ConvOf("Bob");
            e.S.SendText(bc, "ping");
            e.Pump();
            uint ack = e.D.Acks[0];
            e.D.Hook = f => f[0] == 4 ? new List<byte[]> { F.ContactsStart(1), F.Contact(Enumerable.Repeat((byte)0x77, 32).ToArray(), 1, "Carol", 1, 3) } : null;
            e.D.Messages.Enqueue(F.Msg(Enumerable.Repeat((byte)0x77, 6).ToArray(), 0xFF, 0, 9, "late hello", null));
            bool? res = null;
            e.S.RefreshContacts(delegate(bool ok, string s) { res = ok; });
            e.Pump();
            e.L.Push(F.Confirmed(ack, 1234));
            e.L.Push(new byte[] { 0x83 });
            e.Pump();
            Eq("contacts: push handled at once, in the middle of the list", MsgState.Delivered, bc.Messages[0].State);
            Eq("contacts: trip time kept", 1234, bc.Messages[0].TripMs);
            Eq("contacts: list not replaced before the end", 2, e.S.Contacts.Count);
            Eq("contacts: sync waits for the list to finish", 0, e.L.Count(10) - 1);
            e.L.Push(F.Contact(Enumerable.Repeat((byte)0x78, 32).ToArray(), 1, "Dave", 1, 3));
            e.L.Push(F.ContactsEnd());
            e.Pump();
            Ok("contacts: list replaced at the end", res == true && Names(e.S.Contacts.Select(c => c.Name)) == "Carol,Dave");
            Ok("contacts: message sync ran after the push", e.L.Count(10) >= 2 && e.S.Find("c:777777777777") != null && e.S.Find("c:777777777777").Messages.Count == 1);
            Eq("contacts: message from a new contact is titled by name", "Carol", e.S.Find("c:777777777777").Title);
            Ok("contacts: old conversation not available any more", !bc.Available);
            res = null;
            e.D.Hook = null;
            e.S.Disconnect();
            e.S.RefreshContacts(delegate(bool ok, string s) { res = ok; });
            Eq("contacts: refresh while offline fails politely", false, res);
        }

        static byte[] LastSent(FakeLink l, byte code) { return l.Sent.Last(x => x[0] == code); }

        static void Delivery()
        {
            var e = Ready(d => d.AddContact("Bob", 0x10, 1));
            Conversation c = e.ConvOf("Bob");
            e.S.SendText(c, "hello Bob");
            ChatMessage m = c.Messages[0];
            Ok("delivery: outgoing message appears", m.Outgoing && m.Text == "hello Bob");
            Eq("delivery: queued first", MsgState.Sending, m.State);
            e.Pump();
            Eq("delivery: SENT reply", MsgState.Sent, m.State);
            byte[] f1 = LastSent(e.L, 2);
            Eq("delivery: first attempt number", (byte)0, f1[2]);
            Eq("delivery: key prefix", e.Contact("Bob").PublicKey[0], f1[7]);
            e.L.Push(F.Confirmed(99999, 10));
            e.Pump();
            Eq("delivery: unrelated ack ignored", MsgState.Sent, m.State);
            e.L.Push(F.Confirmed(e.D.Acks[0], 800));
            e.Pump();
            Eq("delivery: matching ack delivers", MsgState.Delivered, m.State);
            Eq("delivery: round trip", 800, m.TripMs);
            Ok("delivery: updated event raised", e.Updates >= 2);
            e.Advance(60000);
            Eq("delivery: no resend after delivery", 1, e.L.Count(2));

            // resend with the same timestamp, then NoAck
            c = e.ConvOf("Bob");
            e.S.SendText(c, "second");
            m = c.Messages[1];
            e.Pump();
            e.Advance(3100);
            byte[] f2 = LastSent(e.L, 2);
            Eq("delivery: second attempt number", (byte)1, f2[2]);
            Ok("delivery: same timestamp on resend", f2.Skip(3).Take(4).SequenceEqual(LastSent(e.L, 2).Skip(3).Take(4)) && e.L.Sent.Where(x => x[0] == 2).Skip(1).Select(x => BitConverter.ToUInt32(x, 3)).Distinct().Count() == 1);
            Eq("delivery: attempt shown", 1, m.Attempt);
            Eq("delivery: state after resend", MsgState.Sent, m.State);
            e.Advance(3100);
            Eq("delivery: third attempt", (byte)2, LastSent(e.L, 2)[2]);
            // ack of the first attempt arrives late, after attempt 3 went out
            e.L.Push(F.Confirmed(e.D.Acks[1], 9000));
            e.Pump();
            Eq("delivery: late ack of attempt 1 still counts", MsgState.Delivered, m.State);

            e.S.SendText(c, "third");
            m = c.Messages[2];
            e.Pump();
            e.Advance(3100); e.Advance(3100);
            Eq("delivery: three tries so far", 3, e.L.Sent.Count(x => x[0] == 2 && BitConverter.ToUInt32(x, 3) == m.Timestamp));
            e.Advance(3100);
            Eq("delivery: NoAck after three tries", MsgState.NoAck, m.State);
            Eq("delivery: never more than three tries", 3, e.L.Sent.Count(x => x[0] == 2 && BitConverter.ToUInt32(x, 3) == m.Timestamp));
            Ok("delivery: NoAck has friendly text", m.Error.Length > 0);
            uint lateAck = e.D.Acks[e.D.Acks.Count - 3];
            e.L.Push(F.Confirmed(lateAck, 20000));
            e.Pump();
            Eq("delivery: late ack after NoAck still counts", MsgState.Delivered, m.State);

            e.S.SendText(c, "fourth");
            m = c.Messages[3];
            e.Pump();
            e.Advance(3100); e.Advance(3100); e.Advance(3100);
            Eq("delivery: fourth is NoAck", MsgState.NoAck, m.State);
            uint firstAck = e.D.Acks[e.D.Acks.Count - 3];
            int before = e.L.Sent.Count;
            e.S.Retry(c, m);
            e.Pump();
            Eq("delivery: retry keeps one entry", 4, c.Messages.Count);
            Eq("delivery: retry sends again", MsgState.Sent, m.State);
            Eq("delivery: retry starts a new series", 0, m.Attempt);
            Ok("delivery: retry has a new timestamp", BitConverter.ToUInt32(e.L.Sent[before], 3) == m.Timestamp);
            e.L.Push(F.Confirmed(firstAck, 1));
            e.Pump();
            Eq("delivery: an ack of the earlier series still counts after a retry", MsgState.Delivered, m.State);
            e.S.Retry(c, c.Messages[0]);
            Eq("delivery: retry of a delivered message does nothing", 4, c.Messages.Count);

            e = Ready(d => { d.AddContact("Bob", 0x10, 1); d.AckZero = true; });
            c = e.ConvOf("Bob");
            e.S.SendText(c, "no ack expected");
            e.Pump();
            e.Advance(120000);
            Eq("delivery: ack code 0 means none expected", MsgState.Sent, c.Messages[0].State);
            Eq("delivery: and no resend", 1, e.L.Count(2));
        }

        static void ChannelSection()
        {
            var e = Ready(null);
            Conversation pub = e.Chan("Public");
            Eq("channel: max text bytes", 160 - 7 - 2, e.S.MaxTextBytes(pub));
            e.S.SendText(pub, "hello everyone");
            e.Pump();
            ChatMessage m = pub.Messages[0];
            Eq("channel: handed to the radio is Sent", MsgState.Sent, m.State);
            byte[] f = LastSent(e.L, 3);
            Eq("channel: index byte", (byte)0, f[2]);
            Eq("channel: text", "hello everyone", Encoding.UTF8.GetString(f, 7, f.Length - 7));
            e.Advance(100000);
            Eq("channel: never delivered, never resent", MsgState.Sent, m.State);
            Eq("channel: sent once", 1, e.L.Count(3));
            string tooLong = new string('x', e.S.MaxTextBytes(pub) + 1);
            int n = e.L.Sent.Count;
            e.S.SendText(pub, tooLong);
            e.Pump();
            Eq("channel: too long fails at once", MsgState.Failed, pub.Messages[1].State);
            Eq("channel: nothing sent for it", n, e.L.Sent.Count);
            e.S.SendText(pub, new string('y', e.S.MaxTextBytes(pub)));
            e.Pump();
            Eq("channel: exact limit is accepted", MsgState.Sent, pub.Messages[2].State);
            Eq("channel: contact limit", 160, e.S.MaxTextBytes(null));
        }

        static void LinkDrop()
        {
            var e = Ready(d => { d.AddContact("Bob", 0x10, 1); d.QueueFrom(d.Key, "kept", 5); });
            Conversation c = e.ConvOf("Bob");
            e.S.SendText(c, "waiting for ack");
            e.Pump();
            ChatMessage waiting = c.Messages[0];
            e.D.Silent.Add(2);
            e.S.SendText(c, "in flight");
            e.Pump();
            bool? statsOk = null; string statsText = null;
            e.S.RefreshStats(delegate(bool ok, string s) { statsOk = ok; statsText = s; });
            e.L.RaiseState(LinkState.Failed, "Bluetooth was switched off.");
            Eq("link drop: state offline", SessionState.Offline, e.S.State);
            Eq("link drop: status says why", "Bluetooth was switched off.", e.S.StatusText);
            Eq("link drop: in-flight message failed", MsgState.Failed, c.Messages[1].State);
            Eq("link drop: message waiting for an ack is NoAck", MsgState.NoAck, waiting.State);
            Ok("link drop: queued refresh failed with text", statsOk == false && statsText == "Bluetooth was switched off.");
            Ok("link drop: link closed", e.L.Closed && e.L.Disposed);
            Ok("link drop: conversations stay readable", e.S.Conversations.Count >= 1 && c.Messages.Count == 2);
            e.S.SendText(c, "offline message");
            Eq("link drop: sending offline fails", MsgState.Failed, c.Messages[2].State);
            Ok("link drop: friendly error", c.Messages[2].Error.Length > 0 && !c.Messages[2].Error.Contains("Exception"));
            Eq("link drop: nothing sent offline", 0, e.L.Count(2) - 2);
            e.S.Disconnect();
            Eq("link drop: disconnect when offline is harmless", SessionState.Offline, e.S.State);

            e = Ready(d => d.AddContact("Bob", 0x10, 1));
            e.L.Raise(null);
            e.L.RaiseState(LinkState.Closed, "");
            Eq("link drop: plain close is offline", SessionState.Offline, e.S.State);
            Ok("link drop: default reason", e.S.StatusText.Length > 0);

            e = new Env(null);
            var broken = new FakeLink(e.D);
            broken.ThrowOnSend = true;
            e.Connect(broken);
            Eq("link drop: send failure goes offline", SessionState.Offline, e.S.State);

            e = Ready(d => d.AddContact("Bob", 0x10, 1));
            bool? rebootOk = null;
            e.S.Reboot(delegate(bool ok, string s) { rebootOk = ok; });
            Ok("link drop: reboot reports at once", rebootOk == true && e.L.Count(19) == 1);
            e.L.RaiseState(LinkState.Closed, "");
            Ok("link drop: after reboot", e.S.State == SessionState.Offline && e.S.StatusText.Contains("restart"));
        }

        static void StaleEvents()
        {
            var e = Ready(d => d.AddContact("Bob", 0x10, 1));
            FakeLink l1 = e.L;
            Conversation bc = e.ConvOf("Bob");
            e.Defer = true;
            l1.Push(F.Msg(e.Contact("Bob").PublicKey.Take(6).ToArray(), 0xFF, 0, 5, "stale", null));
            l1.Pump();
            l1.RaiseState(LinkState.Failed, "old link died");
            Ok("stale: events were held back", e.Deferred.Count >= 2);
            e.Defer = false;
            e.S.Disconnect();
            e.Connect();
            Eq("stale: second link ready", SessionState.Ready, e.S.State);
            int msgs = e.S.Find(bc.Id).Messages.Count;
            e.RunDeferred();
            Eq("stale: old link failure ignored", SessionState.Ready, e.S.State);
            Eq("stale: old link message ignored", msgs, e.S.Find(bc.Id).Messages.Count);
            l1.Raise(F.Msg(e.Contact("Bob").PublicKey.Take(6).ToArray(), 0xFF, 0, 6, "after close", null));
            l1.RaiseState(LinkState.Closed, "");
            Eq("stale: closed link cannot call back", SessionState.Ready, e.S.State);
            e.S.Connect(new FakeLink(e.D));
            Ok("stale: connecting a new link drops the old one", e.S.State == SessionState.Connecting || e.S.State == SessionState.Syncing);
        }

        static void Incoming()
        {
            byte[] unknown = Enumerable.Range(0, 6).Select(i => (byte)(0x61 + i)).ToArray();
            byte[] bobKey = null;
            var e = Ready(d =>
            {
                bobKey = d.AddContact("Bob", 0x10, 1);
                d.AddContact("Lodge", 0x40, 3);
                d.Messages.Enqueue(F.Msg(unknown, 0xFF, 0, 10, "who am I", null));
                d.Messages.Enqueue(F.Msg(unknown, 0xFF, 0, 10, "who am I", null));     // duplicate
                d.Messages.Enqueue(F.Msg(unknown, 0xFF, 0, 11, "who am I", null));     // other timestamp
                d.Messages.Enqueue(F.Msg(bobKey.Take(6).ToArray(), 0xFF, 1, 12, "status ok", null));
                d.Messages.Enqueue(F.Msg(bobKey.Take(6).ToArray(), 0xFF, 3, 13, "pong", null));
                d.Messages.Enqueue(F.Msg(d.ContactFrames[1].Skip(1).Take(6).ToArray(), 0xFF, 2, 14, "room post", bobKey.Take(4).ToArray()));
                d.Messages.Enqueue(F.Msg(d.ContactFrames[1].Skip(1).Take(6).ToArray(), 0xFF, 2, 15, "from stranger", new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }));
            });
            string uid = "c:" + Util.Hex(unknown, 0, 6);
            Conversation u = e.S.Find(uid);
            Ok("incoming: unknown prefix gets a conversation", u != null);
            Eq("incoming: titled with the hex prefix", Util.Hex(unknown, 0, 6), u.Title);
            Eq("incoming: duplicates dropped", 2, u.Messages.Count);
            Ok("incoming: unknown sender cannot be messaged", !u.Available);
            Eq("incoming: unread counts", 2, u.Unread);
            Conversation b = e.ConvOf("Bob");
            Eq("incoming: CLI text type 1", "[cli] status ok", b.Messages[0].Text);
            Eq("incoming: CLI text type 3", "[cli] pong", b.Messages[1].Text);
            Conversation room = e.ConvOf("Lodge");
            Eq("incoming: room post resolves signer", "Bob", room.Messages[0].Sender);
            Eq("incoming: unknown signer shown as hex", "DEADBEEF", room.Messages[1].Sender);
            Eq("incoming: room text", "room post", room.Messages[0].Text);
            e.S.MarkRead(u);
            Eq("incoming: mark read", 0, u.Unread);
            e.S.SendText(u, "hello?");
            Eq("incoming: sending to an unknown node fails", MsgState.Failed, u.Messages[2].State);

            // the contact shows up later
            e.D.AddContact("Newbie", 0x61, 1);
            bool? res = null;
            e.S.RefreshContacts(delegate(bool ok, string s) { res = ok; });
            e.Pump();
            Ok("incoming: late contact refresh succeeds", res == true);
            Eq("incoming: conversation gets the contact name", "Newbie", u.Title);
            Ok("incoming: and becomes available", u.Available);

            // cap of 1000 messages
            var big = Ready(d => { d.AddContact("Bob", 0x10, 1); for (int i = 0; i < 1100; i++) d.QueueFrom(bobKey, "m" + i, (uint)(1000 + i)); });
            Eq("incoming: 1000 message cap", 1000, big.ConvOf("Bob").Messages.Count);
            Eq("incoming: newest kept", "m1099", big.ConvOf("Bob").Messages.Last().Text);
        }

        static void Pushes()
        {
            var e = Ready(d => { d.AddContact("Bob", 0x10, 1); });
            byte[] newKey = e.D.AddContact("Fresh", 0x90, 1).ToArray();
            e.L.Push(F.KeyPush(0x80, newKey));
            e.Pump();
            Ok("pushes: advert of a stored contact refreshes it", e.L.Count(30) == 1 && e.S.Contacts.Any(c => c.Name == "Fresh" && c.OnDevice));
            e.L.Push(F.KeyPush(0x81, newKey));
            e.Pump();
            Eq("pushes: path update asks again", 2, e.L.Count(30));
            Eq("pushes: still one Fresh", 1, e.S.Contacts.Count(c => c.Name == "Fresh"));
            e.L.Push(F.Contact(Enumerable.Repeat((byte)0xC3, 32).ToArray(), 2, "Heard Repeater", 2000, 0x8A));
            e.Pump();
            Contact heard = e.S.Contacts.FirstOrDefault(c => c.Name == "Heard Repeater");
            Ok("pushes: heard-only contact listed as not on device", heard != null && !heard.OnDevice);
            Conversation hc = e.S.ForContact(heard);
            e.S.SendText(hc, "hi");
            Eq("pushes: heard-only contact cannot be messaged", MsgState.Failed, hc.Messages[0].State);
            e.L.Push(F.KeyPush(0x8F, newKey));
            e.Pump();
            Ok("pushes: deleted contact removed", !e.S.Contacts.Any(c => c.Name == "Fresh"));
            Ok("pushes: heard-only survives a refresh", RefreshKeeps(e));

            // user messages go ahead of background work, and background work is not duplicated
            e = Ready(d => d.AddContact("Bob", 0x10, 1));
            Conversation bc = e.ConvOf("Bob");
            int n0 = e.L.Sent.Count;
            e.D.Silent.Add(20);
            e.S.RefreshStats(null);
            e.Pump();
            byte[] k = e.D.AddContact("Other", 0x95, 1);
            e.L.Push(F.KeyPush(0x80, k));
            e.L.Push(F.KeyPush(0x80, k));
            e.Pump();
            e.S.SendText(bc, "important");
            e.D.Silent.Clear();
            e.Advance(5100);
            e.Advance(1600);
            string tail = string.Join(",", e.L.Sent.Select(x => x[0].ToString()).Skip(n0).ToArray());
            Eq("pushes: user message before background lookups, no duplicates", "20,2,30", tail);
            Eq("pushes: one lookup for two adverts", 1, e.L.Count(30));

            e = Ready(null);
            Eq("pushes: one battery read after connect", 1, e.L.Count(20));
            e.Advance(61000);
            Eq("pushes: automatic status refresh after a minute", 2, e.L.Count(20));
            e.Advance(30000);
            Eq("pushes: not again after 30 s", 2, e.L.Count(20));
            e.Advance(31000);
            Eq("pushes: and again after another minute", 3, e.L.Count(20));
        }

        static bool RefreshKeeps(Env e)
        {
            bool? res = null;
            e.S.RefreshContacts(delegate(bool ok, string s) { res = ok; });
            e.Pump();
            return res == true && e.S.Contacts.Any(c => c.Name == "Heard Repeater" && !c.OnDevice) && e.S.Contacts.Any(c => c.Name == "Bob");
        }

        static void DeviceWrites()
        {
            var e = Ready(d => { d.Repeat = true; });
            bool? ok = null; string text = null;
            Action<bool, string> cb = delegate(bool o, string s) { ok = o; text = s; };
            int n = e.L.Sent.Count;
            e.S.SetRadio(100000, 62500, 8, 5, cb);
            Ok("write: frequency too low refused", ok == false && !string.IsNullOrEmpty(text));
            e.S.SetRadio(2600000, 62500, 8, 5, cb);
            Ok("write: frequency too high refused", ok == false);
            e.S.SetRadio(910525, 6000, 8, 5, cb);
            Ok("write: bandwidth too low refused", ok == false);
            e.S.SetRadio(910525, 600000, 8, 5, cb);
            Ok("write: bandwidth too high refused", ok == false);
            e.S.SetRadio(910525, 62500, 4, 5, cb);
            Ok("write: spreading factor too low refused", ok == false);
            e.S.SetRadio(910525, 62500, 13, 5, cb);
            Ok("write: spreading factor too high refused", ok == false);
            e.S.SetRadio(910525, 62500, 7, 4, cb);
            Ok("write: coding rate too low refused", ok == false);
            e.S.SetRadio(910525, 62500, 7, 9, cb);
            Ok("write: coding rate too high refused", ok == false);
            Eq("write: nothing was sent for bad values", n, e.L.Sent.Count);
            ok = null;
            e.S.SetRadio(910525, 62500, 7, 5, cb);
            e.Pump();
            byte[] f = LastSent(e.L, 11);
            Ok("write: radio frame is 12 bytes with the repeat flag kept", ok == true && f.Length == 12 && f[11] == 1);
            Ok("write: self updated", e.S.Self.FreqKHz == 910525 && e.S.Self.BwHz == 62500 && e.S.Self.Sf == 7 && e.S.Self.Cr == 5);

            e = Ready(d => { d.RepeatKnown = false; });
            e.S.SetRadio(910525, 62500, 7, 5, cb);
            e.Pump();
            Eq("write: repeat off when the flag is unknown", (byte)0, LastSent(e.L, 11)[11]);

            e = Ready(null);
            ok = null;
            e.S.SetName("", cb);
            Ok("write: empty name refused", ok == false);
            e.S.SetName(new string('n', 40), cb);
            Ok("write: long name refused", ok == false);
            e.S.SetName("Heron", cb);
            e.Pump();
            Ok("write: name changed", ok == true && e.S.Self.Name == "Heron");
            Eq("write: channel text limit follows the name", 160 - 5 - 2, e.S.MaxTextBytes(e.Chan("Public")));
            e.S.SetTxPower(99, cb);
            Ok("write: power too high refused", ok == false);
            e.S.SetTxPower(-20, cb);
            Ok("write: power too low refused", ok == false);
            e.S.SetTxPower(10, cb);
            e.Pump();
            Ok("write: power set", ok == true && e.S.Self.TxPower == 10);
            e.S.SetBuzzer(false, cb);
            e.Pump();
            Ok("write: buzzer set", ok == true && e.S.Buzzer == "off");
            e.S.SendAdvert(true, cb);
            e.Pump();
            Ok("write: advert sent", ok == true && LastSent(e.L, 7)[1] == 1);
            e.S.SendAdvert(false, cb);
            e.Pump();
            Eq("write: zero-hop advert", (byte)0, LastSent(e.L, 7)[1]);
            e.D.AddContact("Bob", 0x10, 1);
            e.S.RefreshContacts(null);
            e.Pump();
            Contact bob = e.Contact("Bob");
            e.S.ResetPath(bob, cb);
            e.Pump();
            Ok("write: path reset", ok == true && e.L.Count(13) == 1);
            e.S.RemoveContact(bob, cb);
            e.Pump();
            Ok("write: contact removed", ok == true && !e.S.Contacts.Any(c => c.Name == "Bob") && e.L.Count(15) == 1);

            e.S.Disconnect();
            ok = null;
            e.S.SetName("Nope", cb);
            Ok("write: refused while offline", ok == false && text.Length > 0);
            Ok("write: no reset or export command exists in the frames", e.L.Sent.All(x => x[0] != 51 && x[0] != 23 && x[0] != 24 && x[0] != 37));
        }

        // ------------------------------------------------------------------ settings and history files

        static void SettingsFile(string tmp)
        {
            string dir = Path.Combine(tmp, "settings");
            var st = new Store(dir);
            Ok("settings: folder is writable", st.Writable);
            var s = new Settings();
            s.Theme = "amber"; s.Font = "8x12"; s.Scale = 3; s.FullScreen = true; s.Scanlines = true; s.Glow = true; s.Sound = false;
            s.MessageBeep = false; s.BootSequence = false; s.Saver = "pipes"; s.SaverMinutes = 12; s.AutoClock = false;
            s.SaveHistory = false; s.Clock24 = true; s.LastDeviceId = "A1B2C3D4E5F6"; s.LastDeviceName = "Tom's \"Pocket\" ☺"; s.HighScore = 4242;
            st.SaveSettings(s);
            Settings r = new Store(dir).LoadSettings();
            Ok("settings: round trip text", r.Theme == "amber" && r.Font == "8x12" && r.Saver == "pipes" && r.LastDeviceId == "A1B2C3D4E5F6" && r.LastDeviceName == s.LastDeviceName);
            Ok("settings: round trip numbers", r.Scale == 3 && r.SaverMinutes == 12 && r.HighScore == 4242);
            Ok("settings: round trip flags", r.FullScreen && r.Scanlines && r.Glow && !r.Sound && !r.MessageBeep && !r.BootSequence && !r.AutoClock && !r.SaveHistory && r.Clock24);
            st.SaveSettings(s);
            Ok("settings: no temp file left behind", Directory.GetFiles(dir).Length == 1 && File.Exists(Path.Combine(dir, "meshdos.ini")));

            File.WriteAllText(Path.Combine(dir, "meshdos.ini"),
                "Theme=purple\r\nScale=99\r\nSaverMinutes=-4\r\nSound=maybe\r\nMystery=1\r\nHighScore=abc\r\nGlow=yes\r\n  ; comment\r\nFullScreen = on\r\nnonsense line\r\nFont=9x9\r\nLastDeviceId=zz!\r\nSaver=disco\r\n");
            r = new Store(dir).LoadSettings();
            Ok("settings: bad theme falls back", r.Theme == "blue");
            Ok("settings: numbers clamped", r.Scale == 8 && r.SaverMinutes == 1);
            Ok("settings: bad values fall back", r.Sound && r.HighScore == 0 && r.Font == "8x16" && r.LastDeviceId == "" && r.Saver == "stars");
            Ok("settings: loose flags and spacing accepted", r.Glow && r.FullScreen);

            File.WriteAllBytes(Path.Combine(dir, "meshdos.ini"), new byte[] { 0xFF, 0xFE, 0, 1, 2, 3, 0x3D, 0x3D });
            Ok("settings: garbage file gives defaults", new Store(dir).LoadSettings().Theme == "blue");
            Ok("settings: missing file gives defaults", new Store(Path.Combine(tmp, "nothing-here")).LoadSettings().Theme == "blue");

            var none = new Store(null);
            none.SaveSettings(s);
            Ok("settings: null folder touches nothing", none.Dir == null && !none.Writable && none.LoadSettings().Theme == "blue");
            Ok("settings: null folder history is empty", none.LoadHistory("AABBCCDDEEFF").Count == 0 && !none.AppendMessage("AABBCCDDEEFF", "c:AABBCCDDEEFF", "x", new ChatMessage()));

            string blocker = Path.Combine(tmp, "iamafile");
            File.WriteAllText(blocker, "x");
            var ro = new Store(Path.Combine(blocker, "data"));
            ro.SaveSettings(s);
            Ok("settings: unusable folder is not writable", !ro.Writable);
        }

        // ------------------------------------------------------------------ review fixes

        static byte[] Prefix6(byte[] key) { return key.Take(6).ToArray(); }

        static void Fixes(string tmp)
        {
            // protocol-1: an unknown code in the message queue is one consumed entry, and the sync goes on
            var e = new Env(null);
            byte[] bob = e.D.AddContact("Bob", 0x10, 1);
            e.D.Messages.Enqueue(new byte[] { 27, 1, 2, 3 });
            e.D.QueueFrom(bob, "after the odd one", 50);
            e.Connect();
            Conversation bc = e.ConvOf("Bob");
            Ok("fix p1: code 27 in the queue does not stop the sync", e.S.State == SessionState.Ready && bc.Messages.Count == 1 && bc.Messages[0].Text == "after the odd one");
            Eq("fix p1: queue read to the end", 0, e.D.Messages.Count);

            // protocol-2: a message frame that arrives outside a sync is parsed, saved and shown
            Eq("fix p2: setup", SessionState.Ready, e.S.State);
            e.L.Push(F.Msg(Prefix6(bob), 0xFF, 0, 60, "late and alone", null));
            e.Pump();
            Ok("fix p2: late message with no command in flight is kept", bc.Messages.Count == 2 && bc.Messages[1].Text == "late and alone" && bc.Unread == 2);
            e.D.Silent.Add(2);
            e.S.SendText(bc, "waiting");
            e.Pump();
            e.L.Push(F.Msg(Prefix6(bob), 0xFF, 0, 61, "late during a send", null));
            e.L.Push(F.ChanMsg(0, 62, "Dana: late channel text"));
            e.Pump();
            ChatMessage waiting = bc.Messages.First(x => x.Text == "waiting");
            Ok("fix p2: late message during another command is kept", bc.Messages.Any(x => x.Text == "late during a send") && e.Chan("Public").Messages.Any(x => x.Text == "late channel text"));
            Eq("fix p2: and does not complete that command", MsgState.Sending, waiting.State);
            e.D.Silent.Clear();

            // protocol-3: a sync that timed out is asked again, and the 60 s refresh polls for waiting messages
            e = new Env(null);
            bob = e.D.AddContact("Bob", 0x10, 1);
            e.Connect();
            bc = e.ConvOf("Bob");
            e.D.Silent.Add(10);
            e.D.QueueFrom(bob, "stranded", 70);
            e.L.Push(new byte[] { 0x83 });
            e.Pump();
            e.Advance(5100);
            Eq("fix p3: one lost sync keeps the link", SessionState.Ready, e.S.State);
            Eq("fix p3: nothing yet", 0, bc.Messages.Count);
            e.D.Silent.Clear();
            e.Advance(1600);
            Ok("fix p3: the failed sync is retried", bc.Messages.Count == 1 && bc.Messages[0].Text == "stranded");
            e.D.QueueFrom(bob, "no push for this one", 71);
            e.Advance(30000);
            Eq("fix p3: no polling before the refresh time", 1, bc.Messages.Count);
            e.Advance(31000);
            Ok("fix p3: the 60 s refresh polls the queue", bc.Messages.Count == 2 && bc.Messages[1].Text == "no push for this one");

            // protocol-4: a resend that fails after an accepted attempt keeps listening for the receipts
            e = Ready(d => { d.AddContact("Bob", 0x10, 1); d.AckTimeout = 3000; });
            bc = e.ConvOf("Bob");
            e.S.SendText(bc, "will resend");
            e.Pump();
            uint firstAck = e.D.Acks[0];
            Eq("fix p4: first attempt accepted", MsgState.Sent, bc.Messages[0].State);
            e.D.Silent.Add(2);
            e.Advance(3100);
            Eq("fix p4: resend is in flight", MsgState.Sending, bc.Messages[0].State);
            e.Advance(5100);
            Eq("fix p4: failed resend ends as NoAck, not Failed", MsgState.NoAck, bc.Messages[0].State);
            e.L.Push(F.Confirmed(firstAck, 900));
            e.Pump();
            Eq("fix p4: the earlier receipt still counts", MsgState.Delivered, bc.Messages[0].State);

            e = Ready(d => { d.AddContact("Bob", 0x10, 1); d.AckTimeout = 3000; });
            bc = e.ConvOf("Bob");
            e.S.SendText(bc, "will resend");
            e.Pump();
            e.D.ErrOn.Add(2);
            e.Advance(3100);
            Eq("fix p4: an error on the resend also ends as NoAck", MsgState.NoAck, bc.Messages[0].State);
            e = Ready(d => d.AddContact("Bob", 0x10, 1));
            bc = e.ConvOf("Bob");
            e.D.ErrOn.Add(2);
            e.S.SendText(bc, "never accepted");
            e.Pump();
            Eq("fix p4: a first attempt that fails is still Failed", MsgState.Failed, bc.Messages[0].State);

            // protocol-5: a contact list or channel that cannot be read is retried once, then said plainly
            e = new Env(null);
            e.D.AddContact("Bob", 0x10, 1);
            e.D.ErrOn.Add(4);
            e.Connect();
            Eq("fix p5: still connected", SessionState.Ready, e.S.State);
            Eq("fix p5: contact list asked twice", 2, e.L.Count(4));
            Ok("fix p5: user is told", e.S.StatusText.Contains("Contacts could not be read"));
            e = new Env(null);
            e.D.ErrOn.Add(31);
            e.Connect();
            Eq("fix p5: channels asked twice each", 8, e.L.Count(31));
            Ok("fix p5: channel gap is said", e.S.State == SessionState.Ready && e.S.StatusText.Contains("channels could not be read"));
            e = new Env(null);
            e.Connect();
            Ok("fix p5: no note when all is well", !e.S.StatusText.Contains("could not"));

            // protocol-6: APP_START and DEVICE_QUERY are tried twice before giving up
            e = new Env(null);
            e.D.Silent.Add(1);
            e.Connect();
            e.Advance(5100);
            Eq("fix p6: still connecting after one lost APP_START", SessionState.Syncing, e.S.State);
            e.D.Silent.Clear();
            e.Advance(1600);
            Ok("fix p6: second APP_START works", e.S.State == SessionState.Ready && e.L.Count(1) == 2);
            e = new Env(null);
            e.D.Silent.Add(22);
            e.Connect();
            e.Advance(5100);
            Eq("fix p6: one lost DEVICE_QUERY is not fatal", SessionState.Syncing, e.S.State);
            e.D.Silent.Clear();
            e.Advance(1600);
            Ok("fix p6: second DEVICE_QUERY works", e.S.State == SessionState.Ready && e.L.Count(22) == 2);
            e = new Env(null);
            e.D.SilentAll = true;
            e.Connect();
            e.Advance(5100);
            e.Advance(1600);
            e.Advance(5100);
            Eq("fix p6: two lost replies give up", SessionState.Offline, e.S.State);
            Eq("fix p6: only two APP_STARTs", 2, e.L.Count(1));

            // protocol-8: a big first connect with pushes in between
            e = new Env(null);
            e.D.Noisy = true;
            e.D.MaxChannels = 40;
            e.D.ChannelNames = new string[40];
            for (int i = 0; i < 40; i++) e.D.ChannelNames[i] = i % 3 == 0 ? "Chan" + i : "";
            for (int i = 0; i < 350; i++)
            {
                byte[] k = new byte[32];
                k[0] = (byte)(i & 255); k[1] = (byte)(i >> 8); k[2] = 0x5A;
                e.D.ContactFrames.Add(F.Contact(k, 1, "Node" + i.ToString("D3"), (uint)(1000 + i), 3));
            }
            byte[] first = e.D.ContactFrames[0].Skip(1).Take(32).ToArray();
            e.D.Messages.Enqueue(F.Msg(Prefix6(first), 0xFF, 0, 5, "first", null));
            e.D.Messages.Enqueue(F.ChanMsg(3, 6, "Dana: second"));
            e.Connect();
            Eq("fix p8: big connect is ready", SessionState.Ready, e.S.State);
            Eq("fix p8: 350 contacts", 350, e.S.Contacts.Count);
            Eq("fix p8: 14 named channels of 40 slots", 14, e.S.Channels.Count);
            Eq("fix p8: both messages came in", 2, e.Received);
            Eq("fix p8: 40 channel requests", 40, e.L.Count(31));
            Ok("fix p8: no problem note", !e.S.StatusText.Contains("could not"));

            // safety-3: a clock that is far ahead of a sane device clock is not set automatically
            e = new Env(null);
            e.D.DevTime = Util.ToUnix(clk) - 3 * 86400;
            e.Connect();
            Ok("fix s3: device 3 days behind is not set automatically", e.L.Count(6) == 0 && e.S.State == SessionState.Ready);
            Ok("fix s3: and the user is told", e.S.StatusText.Contains("not set"));
            bool? ok = null; string text = null;
            e.S.SyncClock(delegate(bool o, string s) { ok = o; text = s; });
            e.Pump();
            Ok("fix s3: explicit sync still sets it", ok == true && e.L.Count(6) == 1 && e.D.DevTime >= Util.ToUnix(clk) && !e.S.StatusText.Contains("not set"));
            e = new Env(null);
            e.D.DevTime = Util.ToUnix(new DateTime(2024, 6, 1, 0, 0, 0, DateTimeKind.Utc));
            e.Connect();
            Ok("fix s3: a reset device clock is still fixed", e.L.Count(6) == 1 && e.D.DevTime >= Util.ToUnix(clk));
            e = new Env(null);
            e.D.DevTime = Util.ToUnix(clk) - 86000;
            e.Connect();
            Eq("fix s3: under a day is still set", 1, e.L.Count(6));

            // safety-1: one plain warning when the folder cannot be written, none when history is off on purpose
            string blocker = Path.Combine(tmp, "afile2");
            File.WriteAllText(blocker, "x");
            e = new Env(new Store(Path.Combine(blocker, "data")));
            e.Connect();
            Ok("fix s1: unwritable folder warns", e.S.StatusText.Contains("History cannot be saved"));
            Eq("fix s1: only once", 1, e.S.StatusText.Split(new[] { "History cannot be saved" }, StringSplitOptions.None).Length - 1);
            e = new Env(new Store(Path.Combine(blocker, "data")));
            e.Set.SaveHistory = false;
            e.Connect();
            Ok("fix s1: no warning when the user switched history off", !e.S.StatusText.Contains("History cannot be saved"));
            e = new Env(new Store(Path.Combine(tmp, "okdir")));
            e.Connect();
            Ok("fix s1: no warning when it works", !e.S.StatusText.Contains("History cannot be saved"));

            // safety-2: a damaged id in a history file is ignored and cannot break later messages
            var st = new Store(Path.Combine(tmp, "dmg"));
            string own = "A0A1A2A3A4A5";
            ChatMessage far = Msg(false, "far future", 1, MsgState.Received);
            far.Local = new DateTime(3155378975999999999L, DateTimeKind.Local);
            ChatMessage fine = Msg(false, "fine", 2, MsgState.Received);
            st.AppendMessage(own, "c:B0B1B2B3B4B5", "Bob", far);
            st.AppendMessage(own, "c:B0B1B2B3B4B5", "Bob", fine);
            List<HistoryConversation> hl = st.LoadHistory(own);
            Ok("fix s2: out-of-range id is skipped", hl.Count == 1 && hl[0].Messages.Count == 1 && hl[0].Messages[0].Text == "fine");
            e = new Env(new Store(Path.Combine(tmp, "dmg")));
            e.D.Key = Enumerable.Range(0, 32).Select(i => (byte)(0xA0 + i)).ToArray();
            byte[] bk = new byte[32]; for (int i = 0; i < 32; i++) bk[i] = (byte)(0xB0 + i);
            e.D.ContactFrames.Add(F.Contact(bk, 1, "Bob", 1000, 3));
            e.D.QueueFrom(bk, "still arrives", 9);
            e.Connect();
            Ok("fix s2: later messages still arrive", e.ConvOf("Bob").Messages.Any(x => x.Text == "still arrives"));

            // safety-5: Clear history says when a file could not be deleted
            string cdir = Path.Combine(tmp, "clear");
            e = new Env(new Store(cdir));
            bk = e.D.AddContact("Bob", 0x10, 1);
            e.D.QueueFrom(bk, "keep me", 3);
            e.Connect();
            bc = e.ConvOf("Bob");
            Ok("fix s5: history file exists", Directory.GetFiles(Path.Combine(cdir, "history"), "*.log", SearchOption.AllDirectories).Length == 1);
            string logPath = Directory.GetFiles(Path.Combine(cdir, "history"), "*.log", SearchOption.AllDirectories)[0];
            bool cleared;
            using (new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.None))
                cleared = e.S.ClearHistory(bc);
            Ok("fix s5: locked file reports failure", !cleared && File.Exists(logPath));
            Ok("fix s5: unlocked file is deleted", e.S.ClearHistory(bc) && !File.Exists(logPath));
            Ok("fix s5: nothing to delete is fine", e.S.ClearHistory(bc));
        }

        static ChatMessage Msg(bool outgoing, string text, int seq, MsgState st)
        {
            var m = new ChatMessage();
            m.Outgoing = outgoing; m.Text = text; m.Sender = outgoing ? "me" : "Bob\tT";
            m.Timestamp = (uint)(1000 + seq); m.Local = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Local).AddSeconds(seq);
            m.State = st; m.Hops = seq % 3 - 1; m.Snr = outgoing ? double.NaN : 5.25; m.Attempt = outgoing ? 1 : 0;
            return m;
        }

        static void HistoryFile(string tmp)
        {
            string dir = Path.Combine(tmp, "hist");
            var st = new Store(dir);
            string own = "A0A1A2A3A4A5";
            string nasty = "g:2:Wild/\\:*?\"<>| ☺ name.";
            Ok("history: nasty ids give safe file names", !Store.SafeFileName(nasty).Any(c => Path.GetInvalidFileNameChars().Contains(c)) && Store.SafeFileName(nasty).Length < 80);
            var names = new[] { "g:1:a/b", "g:1:a?b", "g:1:A/B", "g:1:a:b", "g:1:a*b", "g:1:", "g:1:CON", "g:1:con" };
            Eq("history: names that differ only in forbidden characters or case never collide", names.Length, names.Select(Store.SafeFileName).Select(x => x.ToLowerInvariant()).Distinct().Count());
            Ok("history: reserved device names are safe", Store.SafeFileName("g:1:CON") != "con.log" && !Store.SafeFileName("g:1:CON").StartsWith("con."));

            ChatMessage a = Msg(false, "tab\there\nnew line\r\nback\\slash \\n literal ☺ \U0001F600", 1, MsgState.Received);
            ChatMessage b = Msg(true, "outgoing text", 2, MsgState.Sent);
            Ok("history: append message", st.AppendMessage(own, nasty, "Wild", a) && st.AppendMessage(own, nasty, "Wild", b));
            b.State = MsgState.Delivered; b.TripMs = 777;
            Ok("history: append state", st.AppendState(own, nasty, "Wild", b));
            List<HistoryConversation> h = st.LoadHistory(own);
            Eq("history: one conversation", 1, h.Count);
            Eq("history: id kept", nasty, h[0].Id);
            Eq("history: title kept", "Wild", h[0].Title);
            Eq("history: two messages", 2, h[0].Messages.Count);
            ChatMessage ra = h[0].Messages[0];
            Ok("history: nasty text survives", ra.Text == a.Text && ra.Sender == a.Sender && !ra.Outgoing && ra.Timestamp == a.Timestamp);
            Ok("history: fields survive", ra.Hops == a.Hops && ra.Snr == 5.25 && ra.Local == a.Local && ra.State == MsgState.Received);
            Ok("history: state line is folded", h[0].Messages[1].State == MsgState.Delivered && h[0].Messages[1].TripMs == 777 && double.IsNaN(h[0].Messages[1].Snr));

            string path = Directory.GetFiles(Path.Combine(dir, "history", own))[0];
            File.AppendAllText(path, "garbage line\nM\tx\ty\nM\t5\to\t5\n\nS\t1\t99\t0\t0\t0\nM\t123\to\t5\t1\t0\t0\t0\t\tx\tM\t99\t");
            ChatMessage dm = Msg(false, "after damage", 3, MsgState.Received);
            Ok("history: append after a cut-off line", st.AppendMessage(own, nasty, "Wild", dm));
            h = st.LoadHistory(own);
            Ok("history: damaged lines skipped, good ones kept", h.Count == 1 && h[0].Messages.Count == 3 && h[0].Messages[2].Text == "after damage");

            File.WriteAllText(Path.Combine(dir, "history", own, "junk-0000000000.log"), "no header here\nM\t1\n");
            File.WriteAllBytes(Path.Combine(dir, "history", own, "binary-1111111111.log"), new byte[] { 0, 1, 2, 3, 255, 254, 10, 77, 9 });
            Eq("history: files without a header are skipped", 1, st.LoadHistory(own).Count);

            string many = "c:B0B1B2B3B4B5";
            for (int i = 0; i < 600; i++) st.AppendMessage(own, many, "Many", Msg(false, "n" + i, i, MsgState.Received));
            HistoryConversation mh = st.LoadHistory(own).First(x => x.Id == many);
            Eq("history: only the last 500 load", 500, mh.Messages.Count);
            Eq("history: and they are the newest", "n599", mh.Messages.Last().Text);

            Ok("history: delete", st.DeleteHistory(own, many) && st.LoadHistory(own).All(x => x.Id != many));
            Ok("history: bad key is refused", !st.AppendMessage("nothex", many, "x", a) && !st.AppendMessage("", many, "x", a) && st.LoadHistory("zz").Count == 0);
            Ok("history: no stray files", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).All(f => f.EndsWith(".log")));
        }

        static void HistoryInSession(string tmp)
        {
            string dir = Path.Combine(tmp, "sess");
            byte[] bobKey = null;
            string wild = "Wild/\\:*?\"<>| ☺";
            var e1 = new Env(new Store(dir));
            bobKey = e1.D.AddContact("Bob", 0x10, 1);
            e1.D.ChannelNames = new[] { wild, "", "", "" };
            e1.D.Messages.Enqueue(F.Msg(bobKey.Take(6).ToArray(), 0xFF, 0, 100, "tab\there\\n\nsecond line", null));
            e1.D.Messages.Enqueue(F.ChanMsg(0, 101, "Dana: hello wild"));
            e1.Connect();
            string own = Util.Hex(e1.D.Key, 0, 6);
            string[] logs = Directory.Exists(Path.Combine(dir, "history", own)) ? Directory.GetFiles(Path.Combine(dir, "history", own)) : new string[0];
            Eq("session history: one file per conversation", 2, logs.Length);
            Ok("session history: folder named by the first 12 hex of the key", own.Length == 12 && own == own.ToUpperInvariant());
            Ok("session history: nothing but history files on disk", Directory.GetFiles(dir, "*", SearchOption.AllDirectories).All(f => f.EndsWith(".log")));
            bool secretFound = false;
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                byte[] raw = File.ReadAllBytes(f);
                for (int i = 0; i + 4 < raw.Length; i++) if (raw[i] == 0x77 && raw[i + 1] == 0x77 && raw[i + 2] == 0x77 && raw[i + 3] == 0x77) secretFound = true;
            }
            Ok("session history: no channel secret on disk", !secretFound);

            Conversation bc = e1.ConvOf("Bob");
            e1.S.SendText(bc, "reply from me");
            e1.Pump();
            e1.L.Push(F.Confirmed(e1.D.Acks[0], 321));
            e1.Pump();
            Eq("session history: delivered", MsgState.Delivered, bc.Messages[1].State);
            e1.S.Disconnect();

            // a fresh program run: history is loaded before the first message sync
            var e2 = new Env(new Store(dir));
            e2.D.Key = e1.D.Key;
            e2.D.AddContact("Bob", 0x10, 1);
            e2.D.ChannelNames = e1.D.ChannelNames;
            e2.D.Messages.Enqueue(F.Msg(bobKey.Take(6).ToArray(), 0xFF, 0, 200, "a new one", null));
            e2.D.Messages.Enqueue(F.Msg(bobKey.Take(6).ToArray(), 0xFF, 0, 100, "tab\there\\n\nsecond line", null));     // already known
            int seenAtSync = -1;
            var l2 = new FakeLink(e2.D);
            l2.OnSend = f =>
            {
                if (f[0] == 10 && seenAtSync < 0)
                {
                    Conversation x = e2.S.Find("c:" + Util.Hex(bobKey, 0, 6));
                    seenAtSync = x == null ? 0 : x.Messages.Count;
                }
            };
            e2.Connect(l2);
            Ok("session history: old messages are there before the first sync", seenAtSync == 2);
            Conversation b2 = e2.ConvOf("Bob");
            Eq("session history: old and new merge without duplicates", 3, b2.Messages.Count);
            Ok("session history: text with tab and newline came back", b2.Messages.Any(m => m.Text == "tab\there\\n\nsecond line"));
            Ok("session history: delivery state came back", b2.Messages.Any(m => m.Outgoing && m.State == MsgState.Delivered && m.TripMs == 321));
            Ok("session history: old messages are not unread", b2.Unread == 1);
            Conversation wc = e2.S.Conversations.First(c => c.IsChannel);
            Ok("session history: nasty channel name works", wc.Title == wild && wc.Messages.Count == 1 && wc.Messages[0].Sender == "Dana");
            e2.S.Disconnect();
            e2.D.Messages.Clear();
            e2.Connect();
            Eq("session history: reconnect adds no duplicates", 3, e2.ConvOf("Bob").Messages.Count);

            // clearing
            string file = Path.Combine(dir, "history", own, Store.SafeFileName(b2.Id));
            Ok("session history: file exists before clearing", File.Exists(file));
            e2.S.ClearHistory(b2);
            Ok("session history: clear removes file and messages", !File.Exists(file) && b2.Messages.Count == 0 && b2.Unread == 0);

            // switches that must prevent writing
            string off = Path.Combine(tmp, "off");
            var e3 = new Env(new Store(off));
            e3.Set.SaveHistory = false;
            e3.D.AddContact("Bob", 0x10, 1);
            e3.D.QueueFrom(bobKey, "not saved", 1);
            e3.Connect();
            Ok("session history: setting off writes nothing", e3.ConvOf("Bob").Messages.Count == 1 && !Directory.Exists(Path.Combine(off, "history")));

            string demoDir = Path.Combine(tmp, "demo");
            var e4 = new Env(new Store(demoDir));
            e4.D.AddContact("Bob", 0x10, 1);
            e4.D.QueueFrom(bobKey, "demo text", 1);
            var dl = new FakeLink(e4.D); dl.IsDemo = true;
            e4.Connect(dl);
            Ok("session history: demo writes nothing", e4.S.IsDemo && e4.ConvOf("Bob").Messages.Count == 1 && !Directory.Exists(Path.Combine(demoDir, "history")));
            e4.S.SendText(e4.ConvOf("Bob"), "demo reply");
            e4.Pump();
            Ok("session history: demo send writes nothing", !Directory.Exists(Path.Combine(demoDir, "history")));

            string blocker = Path.Combine(tmp, "afile");
            File.WriteAllText(blocker, "x");
            var e5 = new Env(new Store(Path.Combine(blocker, "data")));
            e5.D.AddContact("Bob", 0x10, 1);
            e5.D.QueueFrom(bobKey, "unwritable", 1);
            e5.Connect();
            Ok("session history: read-only folder does not disturb chatting", e5.S.State == SessionState.Ready && e5.ConvOf("Bob").Messages.Count == 1);

            // a write error mid-way is reported once and chatting goes on
            string bad = Path.Combine(tmp, "bad");
            var e6 = new Env(new Store(bad));
            e6.D.AddContact("Bob", 0x10, 1);
            string bobConv = "c:" + Util.Hex(bobKey, 0, 6);
            string own6 = Util.Hex(e6.D.Key, 0, 6);
            Directory.CreateDirectory(Path.Combine(bad, "history", own6, Store.SafeFileName(bobConv)));    // a folder where the file should go
            e6.D.QueueFrom(bobKey, "one", 1);
            e6.D.QueueFrom(bobKey, "two", 2);
            e6.Connect();
            Ok("session history: write error does not stop messages", e6.S.State == SessionState.Ready && e6.ConvOf("Bob").Messages.Count == 2);
            Ok("session history: write error is reported in plain words", e6.S.StatusText.ToLowerInvariant().Contains("history") && !e6.S.StatusText.Contains("Exception"));
            int count = e6.S.StatusText.Split(new[] { "history" }, StringSplitOptions.None).Length - 1;
            Eq("session history: reported once", 1, count);
        }

        // ------------------------------------------------------------------ radio map: heard paths and traces

        static class TF
        {
            static void U32(List<byte> o, uint v) { o.Add((byte)v); o.Add((byte)(v >> 8)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 24)); }

            public static byte[] Key(int seed) { var k = new byte[32]; for (int i = 0; i < 32; i++) k[i] = (byte)(seed + i); return k; }

            public static byte[] ContactP(byte[] key, int type, string name, byte pathLen, byte[] path)
            {
                var o = new List<byte> { 3 };
                o.AddRange(key); o.Add((byte)type); o.Add(0); o.Add(pathLen);
                for (int i = 0; i < 64; i++) o.Add(i < path.Length ? path[i] : (byte)0);
                byte[] nb = Encoding.UTF8.GetBytes(name);
                for (int i = 0; i < 32; i++) o.Add(i < nb.Length ? nb[i] : (byte)0);
                U32(o, 1000); U32(o, 0); U32(o, 0); U32(o, 7);
                return o.ToArray();
            }

            public static byte[] Sent(uint tag, uint est) { var o = new List<byte> { 6, 0 }; U32(o, tag); U32(o, est); return o.ToArray(); }

            public static uint TagOf(byte[] cmd) { return BitConverter.ToUInt32(cmd, 1); }

            /// <summary>The push a radio would send for this command: the same ids, snr = n * 4 + i (x4 units), final snr 8 (= 2 dB).</summary>
            public static byte[] BackFor(byte[] cmd, uint tag, int mode)
            {
                int exp = cmd[9] & 3, size = 1 << exp, bytes = cmd.Length - 10, n = bytes / size;
                var o = new List<byte> { 0x89, 0, (byte)bytes, cmd[9] };
                U32(o, tag); U32(o, 0);
                for (int i = 0; i < bytes; i++) o.Add(cmd[10 + i]);
                if (mode == 1) o[12] ^= 0xFF;                           // another route comes back
                for (int i = 0; i < n; i++) o.Add((byte)(4 * (i + 1)));
                o.Add(8);
                return o.ToArray();
            }

            /// <summary>An overheard flood packet: type 4 (advert) or 2 (text), route 1, a path of 1-byte ids and a payload.</summary>
            public static byte[] Heard(int type, int route, byte[] hops, int payloadLen)
            {
                var o = new List<byte> { 0x88, 20, 0xA0 };
                o.Add((byte)((type << 2) | route));
                if (route == 0) { o.Add(1); o.Add(2); o.Add(3); o.Add(4); }
                o.Add((byte)hops.Length);
                o.AddRange(hops);
                for (int i = 0; i < payloadLen; i++) o.Add((byte)i);
                return o.ToArray();
            }
        }

        sealed class TraceEnv
        {
            public Env E;
            public uint Est = 2000;
            public int Mode;                // 0 SENT only, 1 SENT then the push, 2 the push then SENT, 3 no reply at all, 4 an error reply, 5 SENT with another tag
            public readonly List<uint> Tags = new List<uint>();

            public TraceEnv()
            {
                E = new Env(null);
                E.D.ContactFrames.Add(TF.ContactP(TF.Key(0x50), 2, "Hill Rptr", 0, new byte[0]));
                E.D.ContactFrames.Add(TF.ContactP(TF.Key(0x60), 2, "Mid Rptr", 0, new byte[0]));
                E.D.ContactFrames.Add(TF.ContactP(TF.Key(0x70), 2, "Far Rptr", 2, new byte[] { 0x50, 0x60 }));
                E.D.ContactFrames.Add(TF.ContactP(TF.Key(0x80), 1, "Pat", 2, new byte[] { 0x50, 0x60 }));
                E.D.ContactFrames.Add(TF.ContactP(TF.Key(0x90), 1, "Dan", 0, new byte[0]));
                E.D.ContactFrames.Add(TF.ContactP(TF.Key(0xA0), 1, "Nora", 0xFF, new byte[0]));
                E.D.ContactFrames.Add(TF.ContactP(TF.Key(0xB0), 2, "Wide Rptr", 0x81, new byte[] { 0x50, 0x51, 0x52 }));
                E.D.Hook = delegate(byte[] f)
                {
                    if (f[0] != 36) return null;
                    uint tag = TF.TagOf(f);
                    Tags.Add(tag);
                    var r = new List<byte[]>();
                    switch (Mode)
                    {
                        case 0: r.Add(TF.Sent(tag, Est)); break;
                        case 1: r.Add(TF.Sent(tag, Est)); r.Add(TF.BackFor(f, tag, 0)); break;
                        case 2: r.Add(TF.BackFor(f, tag, 0)); r.Add(TF.Sent(tag, Est)); break;
                        case 4: r.Add(F.Err6); break;
                        case 5: r.Add(TF.Sent(tag + 1, Est)); break;
                    }
                    return r;
                };
                E.Connect();
            }

            public byte[] LastCmd() { return E.L.Sent.Last(x => x[0] == 36); }
            public int Cmds() { return E.L.Count(36); }
            public int Calls; public bool LastOk; public string LastText;
            public void Start(string name) { Start(E.Contact(name)); }
            public void Start(Contact c)
            {
                E.S.TraceRoute(c, delegate(bool ok, string text) { Calls++; LastOk = ok; LastText = text; });
                E.Pump();
            }
            public void PushBack(byte[] cmd, uint tag, int mode) { E.L.Push(TF.BackFor(cmd, tag, mode)); E.Pump(); }
        }

        static void TraceFlow()
        {
            var x = new TraceEnv();
            Env e = x.E;
            Eq("trace: no trace yet", null, e.S.Trace);
            Eq("trace: no heard paths yet", 0, e.S.Heard.Count);
            Eq("trace: a repeater with a route can be traced", "", e.S.WhyNoTrace(e.Contact("Far Rptr")));

            // the whole round trip
            x.Start("Far Rptr");
            Eq("trace: one command sent", 1, x.Cmds());
            byte[] cmd = x.LastCmd();
            Eq("trace: ids on the wire", "506070 6050".Replace(" ", ""), Util.Hex(cmd, 10, cmd.Length - 10));
            Eq("trace: flags say 1-byte ids", 0, (int)cmd[9]);
            Eq("trace: auth code is zero", 0u, BitConverter.ToUInt32(cmd, 5));
            uint tag1 = TF.TagOf(cmd);
            Ok("trace: tag is not zero", tag1 != 0);
            TraceRun run = e.S.Trace;
            Ok("trace: run exists and waits", run != null && run.State == TraceState.Waiting && run.Target == e.Contact("Far Rptr"));
            Eq("trace: waits est + 3 s", 5000, run.TimeoutMs);
            Eq("trace: hops are the five ids", 5, run.Hops.Length);
            Eq("trace: turn is the repeater", 2, run.Turn);
            Ok("trace: repeater is reached", run.ReachesTarget);
            Ok("trace: not yet answered", x.Calls == 0 && run.Snr == null);
            int changes = 0;
            Action ch = delegate { changes++; };
            e.S.Changed += ch;
            clk = clk.AddMilliseconds(800);
            x.PushBack(cmd, tag1, 0);
            e.S.Changed -= ch;
            Ok("trace: done once, ok", x.Calls == 1 && x.LastOk && run.State == TraceState.Done);
            Eq("trace: snr count is hops + 1", 6, run.Snr.Length);
            Eq("trace: first snr", 1.0, run.Snr[0]);
            Eq("trace: last snr is the final one", 2.0, run.Snr[5]);
            Eq("trace: round trip time", 800, run.TripMs);
            Ok("trace: text is plain", !string.IsNullOrEmpty(run.Text) && run.Text == x.LastText && !run.Text.Contains("Exception"));
            Ok("trace: Changed fired", changes > 0);
            Ok("trace: the newest trace is the same object", object.ReferenceEquals(e.S.Trace, run));
            Ok("trace: trace frames are logged and the auth code needs no hiding", e.S.Packets.Any(p => p.Tx && p.Code == 36 && !p.Redacted) && e.S.Packets.Any(p => !p.Tx && p.Code == 0x89));

            // gap of 5 seconds between starts
            string gap = e.S.WhyNoTrace(e.Contact("Far Rptr"));
            Ok("trace: second start is refused at once", gap.Length > 0 && gap.ToLowerInvariant().Contains("wait"));
            int c2 = 0; bool o2 = true; string t2 = null;
            e.S.TraceRoute(e.Contact("Far Rptr"), delegate(bool ok, string s) { c2++; o2 = ok; t2 = s; });
            Ok("trace: refused start calls back once with the reason", c2 == 1 && !o2 && t2 == gap && x.Cmds() == 1);
            e.Advance(4100);
            Ok("trace: still refused 0.1 s before the end", e.S.WhyNoTrace(e.Contact("Far Rptr")).Length > 0);
            e.Advance(100);
            Eq("trace: allowed after 5 s", "", e.S.WhyNoTrace(e.Contact("Far Rptr")));

            // a second trace gets its own tag
            x.Start("Far Rptr");
            Eq("trace: second command sent", 2, x.Cmds());
            Ok("trace: second tag is different", TF.TagOf(x.LastCmd()) != tag1);
            x.PushBack(cmd, tag1, 0);
            Ok("trace: old tag does nothing to the new trace", e.S.Trace.State == TraceState.Waiting && x.Calls == 1);
            Eq("trace: still one finished callback + none for the new one", 1, x.Calls);
            byte[] cmd2 = x.LastCmd();
            x.PushBack(cmd2, TF.TagOf(cmd2), 0);
            Ok("trace: the new tag finishes it", x.Calls == 2 && e.S.Trace.State == TraceState.Done);

            // a trace that is still running blocks a new one
            e.Advance(5000);
            x.Start("Far Rptr");
            string busy = e.S.WhyNoTrace(e.Contact("Pat"));
            Ok("trace: only one at a time", busy.Length > 0 && busy.ToLowerInvariant().Contains("already"));
            e.S.TraceRoute(e.Contact("Pat"), delegate(bool ok, string s) { c2++; });
            Eq("trace: busy start sends nothing", 3, x.Cmds());
            e.S.TraceRoute(e.Contact("Pat"), null);
            Eq("trace: null callback is fine", 3, x.Cmds());
        }

        static void TraceKinds()
        {
            var x = new TraceEnv();
            Env e = x.E;
            // people: route there and back, turning at the last repeater
            x.Start("Pat");
            byte[] cmd = x.LastCmd();
            Eq("trace person: ids", "506050", Util.Hex(cmd, 10, cmd.Length - 10));
            Ok("trace person: the contact itself is not reached", !e.S.Trace.ReachesTarget && e.S.Trace.Turn == 1 && e.S.Trace.Hops.Length == 3);
            x.PushBack(cmd, TF.TagOf(cmd), 0);
            Ok("trace person: done with 4 snr values", e.S.Trace.State == TraceState.Done && e.S.Trace.Snr.Length == 4);
            e.Advance(5000);
            // 3-byte ids are traced with their first 2 bytes
            x.Start("Wide Rptr");
            cmd = x.LastCmd();
            Eq("trace wide: flags say 2-byte ids", 1, (int)cmd[9]);
            Eq("trace wide: ids", "5051" + "B0B1" + "5051", Util.Hex(cmd, 10, cmd.Length - 10));
            x.PushBack(cmd, TF.TagOf(cmd), 0);
            Ok("trace wide: done", e.S.Trace.State == TraceState.Done && e.S.Trace.Snr.Length == 4 && x.LastOk);
            e.Advance(5000);

            // nothing to trace
            string no = e.S.WhyNoTrace(e.Contact("Nora"));
            Ok("trace refused: unknown route says why", no.Length > 0 && no.ToLowerInvariant().Contains("route"));
            int before = x.Cmds(), calls = x.Calls;
            x.Start("Nora");
            Ok("trace refused: callback once with the reason and nothing sent", x.Calls == calls + 1 && !x.LastOk && x.LastText == no && x.Cmds() == before);
            string direct = e.S.WhyNoTrace(e.Contact("Dan"));
            Ok("trace refused: a person with 0 hops says so", direct.Contains("nothing to trace"));
            x.Start("Dan");
            Ok("trace refused: still nothing sent", x.Cmds() == before && x.Calls == calls + 2);
            Ok("trace refused: no run is created", e.S.Trace != null && e.S.Trace.Target != e.Contact("Nora") && e.S.Trace.Target != e.Contact("Dan"));
            Eq("trace refused: zero-hop repeater can be traced", "", e.S.WhyNoTrace(e.Contact("Hill Rptr")));
            Ok("trace refused: null contact gives a reason", e.S.WhyNoTrace(null).Length > 0);

            // before connecting
            var off = new Env(null);
            Ok("trace refused: offline", off.S.WhyNoTrace(new Contact()).ToLowerInvariant().Contains("not connected"));
            int oc = 0;
            off.S.TraceRoute(new Contact(), delegate(bool ok, string s) { oc++; });
            Eq("trace refused: offline calls back once", 1, oc);
            Ok("trace offline: no trace, no heard", off.S.Trace == null && off.S.Heard.Count == 0 && off.S.HeardTotal == 0);
        }

        static void TraceOutcomes()
        {
            // lost, then a late answer while it is still the newest trace
            var x = new TraceEnv();
            Env e = x.E;
            x.Start("Far Rptr");
            byte[] cmd = x.LastCmd(); uint tag = TF.TagOf(cmd);
            e.Advance(4999);
            Ok("trace lost: still waiting after 4.999 s", e.S.Trace.State == TraceState.Waiting && x.Calls == 0);
            e.Advance(1);
            Ok("trace lost: no answer after 5 s", e.S.Trace.State == TraceState.NoAnswer && x.Calls == 1 && !x.LastOk && x.LastText.Length > 0);
            Ok("trace lost: text is plain", !x.LastText.Contains("Exception") && e.S.Trace.Text == x.LastText);
            e.Advance(30000);
            Ok("trace lost: stays lost", e.S.Trace.State == TraceState.NoAnswer && x.Calls == 1);
            x.PushBack(cmd, tag, 0);
            Ok("trace late: the newest trace accepts a late push as done", e.S.Trace.State == TraceState.Done && e.S.Trace.Snr != null && e.S.Trace.Snr.Length == 6);
            Eq("trace late: the callback is not called a second time", 1, x.Calls);
            x.PushBack(cmd, tag, 0);
            Ok("trace late: a repeated push changes nothing", e.S.Trace.State == TraceState.Done && x.Calls == 1);

            // a late push of an older trace is ignored
            var y = new TraceEnv();
            y.Start("Far Rptr");
            byte[] old = y.LastCmd(); uint oldTag = TF.TagOf(old);
            y.E.Advance(5000);
            Eq("trace old: no answer", TraceState.NoAnswer, y.E.S.Trace.State);
            y.Start("Far Rptr");
            Ok("trace old: second trace runs", y.Cmds() == 2 && y.E.S.Trace.State == TraceState.Waiting);
            y.PushBack(old, oldTag, 0);
            Ok("trace old: late push of the first one is ignored", y.E.S.Trace.State == TraceState.Waiting && y.E.S.Trace.Snr == null && y.Calls == 1);

            // push before the SENT reply is processed
            var p = new TraceEnv();
            p.Mode = 2;
            p.Start("Far Rptr");
            Ok("trace push first: done once", p.Calls == 1 && p.LastOk && p.E.S.Trace.State == TraceState.Done);
            p.E.Advance(70000);
            Ok("trace push first: the SENT reply later changes nothing", p.Calls == 1 && p.E.S.Trace.State == TraceState.Done);

            // push in the same go as SENT
            var q = new TraceEnv();
            q.Mode = 1;
            q.Start("Far Rptr");
            Ok("trace SENT then push: done", q.Calls == 1 && q.LastOk && q.E.S.Trace.State == TraceState.Done);

            // wrong tag, wrong ids
            var w = new TraceEnv();
            w.Start("Far Rptr");
            byte[] wc = w.LastCmd(); uint wt = TF.TagOf(wc);
            w.PushBack(wc, wt + 1, 0);
            Ok("trace wrong tag: ignored", w.E.S.Trace.State == TraceState.Waiting && w.Calls == 0);
            w.PushBack(wc, wt, 1);
            Ok("trace wrong ids: failed once", w.E.S.Trace.State == TraceState.Failed && w.Calls == 1 && !w.LastOk && w.LastText.Length > 0);
            w.PushBack(wc, wt, 0);
            Ok("trace wrong ids: a good push after that is ignored", w.E.S.Trace.State == TraceState.Failed && w.Calls == 1);
            // a push that is cut short is no push
            var s2 = new TraceEnv();
            s2.Start("Far Rptr");
            byte[] sc = s2.LastCmd();
            byte[] cut = TF.BackFor(sc, TF.TagOf(sc), 0);
            s2.E.L.Push(cut.Take(cut.Length - 1).ToArray()); s2.E.Pump();
            Ok("trace short push: ignored", s2.E.S.Trace.State == TraceState.Waiting && s2.Calls == 0);

            // error reply and wrong tag in SENT
            var r = new TraceEnv();
            r.Mode = 4;
            r.Start("Far Rptr");
            Ok("trace error reply: failed with plain text", r.E.S.Trace.State == TraceState.Failed && r.Calls == 1 && !r.LastOk && r.LastText == Proto.ErrorText(new byte[] { 1, 6 }));
            var r2 = new TraceEnv();
            r2.Mode = 5;
            r2.Start("Far Rptr");
            Ok("trace SENT with another tag: failed", r2.E.S.Trace.State == TraceState.Failed && r2.Calls == 1 && !r2.LastOk);

            // no SENT at all: the command times out
            var n = new TraceEnv();
            n.Mode = 3;
            n.Start("Far Rptr");
            Ok("trace no reply: sending", n.E.S.Trace.State == TraceState.Sending && n.Calls == 0);
            n.E.Advance(5000);
            Ok("trace no reply: failed when the radio does not answer", n.E.S.Trace.State == TraceState.Failed && n.Calls == 1 && !n.LastOk);

            // the timeout counts from SENT
            var m = new TraceEnv();
            m.Mode = 3;
            m.Start("Far Rptr");
            m.E.Advance(2000);
            byte[] mc = m.LastCmd();
            m.E.L.Push(TF.Sent(TF.TagOf(mc), 2000)); m.E.Pump();
            Ok("trace timeout: waiting after SENT", m.E.S.Trace.State == TraceState.Waiting);
            m.E.Advance(4999);
            Ok("trace timeout: counted from SENT, not from the start", m.E.S.Trace.State == TraceState.Waiting && m.Calls == 0);
            m.E.Advance(1);
            Ok("trace timeout: ends at estimate + 3 s", m.E.S.Trace.State == TraceState.NoAnswer && m.Calls == 1);

            // limits of the timeout
            Eq("trace timeout: short estimate gives 4 s", 4000, TimeoutFor(100));
            Eq("trace timeout: 1 s estimate gives 4 s", 4000, TimeoutFor(1000));
            Eq("trace timeout: 10 s estimate gives 13 s", 13000, TimeoutFor(10000));
            Eq("trace timeout: long estimate gives 60 s", 60000, TimeoutFor(70000));
            Eq("trace timeout: huge estimate gives 60 s", 60000, TimeoutFor(uint.MaxValue));
        }

        static int TimeoutFor(uint est)
        {
            var x = new TraceEnv();
            x.Est = est;
            x.Start("Far Rptr");
            return x.E.S.Trace.TimeoutMs;
        }

        static void TraceDisconnect()
        {
            var x = new TraceEnv();
            Env e = x.E;
            e.L.Push(TF.Heard(4, 1, new byte[] { 1, 2 }, 110)); e.Pump();
            Eq("trace disconnect: heard one", 1, e.S.Heard.Count);
            x.Start("Far Rptr");
            Ok("trace disconnect: waiting", e.S.Trace.State == TraceState.Waiting);
            e.S.Disconnect();
            Ok("trace disconnect: callback once, failed", x.Calls == 1 && !x.LastOk && x.LastText.Length > 0);
            Ok("trace disconnect: trace and heard are gone", e.S.Trace == null && e.S.Heard.Count == 0);
            Eq("trace disconnect: the count starts again", 0L, e.S.HeardTotal);
            Ok("trace disconnect: no trace while offline", e.S.WhyNoTrace(e.Contact("Far Rptr")).Length > 0);
            e.Advance(60000);
            Eq("trace disconnect: nothing calls again later", 1, x.Calls);

            // while the command is still waiting for its reply
            var y = new TraceEnv();
            y.Mode = 3;
            y.Start("Far Rptr");
            Ok("trace disconnect: sending", y.E.S.Trace.State == TraceState.Sending);
            y.E.S.Disconnect();
            Ok("trace disconnect while sending: callback once", y.Calls == 1 && !y.LastOk && y.E.S.Trace == null);

            // a link that fails by itself
            var z = new TraceEnv();
            z.Start("Far Rptr");
            z.E.L.RaiseState(LinkState.Closed, "The radio went away.");
            Ok("trace link lost: callback once", z.Calls == 1 && !z.LastOk && z.E.S.Trace == null);

            // a new connection starts clean
            var w = new TraceEnv();
            w.E.L.Push(TF.Heard(4, 1, new byte[] { 1 }, 110)); w.E.Pump();
            w.Start("Far Rptr");
            FakeLink l2 = new FakeLink(w.E.D);
            w.E.Connect(l2);
            Ok("trace reconnect: callback once", w.Calls == 1 && !w.LastOk);
            Ok("trace reconnect: heard and trace are cleared", w.E.S.Heard.Count == 0 && w.E.S.Trace == null);
            w.Start("Far Rptr");
            Ok("trace reconnect: a new trace can start at once", w.E.S.Trace != null && w.E.S.Trace.State == TraceState.Waiting);
        }

        static void HeardPaths()
        {
            var x = new TraceEnv();
            Env e = x.E;
            for (int i = 0; i < 405; i++) e.L.Push(TF.Heard(i % 2 == 0 ? 4 : 2, 1, new byte[] { (byte)i }, 110));
            e.Pump();
            Eq("heard: capped at 400", 400, e.S.Heard.Count);
            Eq("heard: total counts all", 405L, e.S.HeardTotal);
            Eq("heard: oldest is dropped", 5, (int)e.S.Heard[0].Hops[0][0]);
            Eq("heard: newest is last", 404 & 255, (int)e.S.Heard[399].Hops[0][0]);
            Ok("heard: time is the clock of the session", e.S.Heard[399].Utc == clk);
            Ok("heard: advert type kept", e.S.Heard[399].PayloadType == 4 && e.S.Heard[398].PayloadType == 2);
            // rubbish is not kept
            long total = e.S.HeardTotal;
            e.L.Push(TF.Heard(4, 2, new byte[] { 1 }, 110));            // direct route
            e.L.Push(TF.Heard(9, 1, new byte[] { 1 }, 110));            // a trace packet
            e.L.Push(new byte[] { 0x88, 1, 2 });
            e.L.Push(new byte[] { 0x88, 1, 2, 0x11, 3, 1, 2, 3 });      // no payload after the path
            e.L.Push(TF.Heard(4, 1, new byte[0], 0));                   // no payload
            e.Pump();
            Eq("heard: direct, trace and broken frames are not kept", total, e.S.HeardTotal);
            Eq("heard: the list did not change either", 400, e.S.Heard.Count);
            Ok("heard: list is read-only", e.S.Heard.IsReadOnly);
            // transport flood carries 4 extra bytes
            e.L.Push(TF.Heard(2, 0, new byte[] { 7, 8 }, 20)); e.Pump();
            Ok("heard: transport flood is read", e.S.HeardTotal == total + 1 && e.S.Heard[399].Hops.Length == 2 && e.S.Heard[399].Hops[1][0] == 8);
            e.S.Disconnect();
            Ok("heard: cleared on disconnect", e.S.Heard.Count == 0 && e.S.HeardTotal == 0);

            // the busy handshake traffic of the other tests holds no valid path
            var n = new Env(null);
            n.D.Noisy = true;
            n.D.AddContact("Bob", 0x10, 1);
            n.Connect();
            Ok("heard: handshake noise without a payload adds nothing", n.S.State == SessionState.Ready && n.S.Heard.Count == 0);
        }
    }
}
