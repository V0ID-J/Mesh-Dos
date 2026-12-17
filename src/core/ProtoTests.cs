// Self-test for Proto. Every expected frame is written out by hand from the firmware layout.
using System;
using System.Collections.Generic;
using System.Text;

namespace MeshDos
{
    public static class ProtoTests
    {
        // ---------------------------------------------------------- helpers

        static byte[] H(string hex)
        {
            var o = new List<byte>();
            foreach (string p in hex.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) o.Add(Convert.ToByte(p, 16));
            return o.ToArray();
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a == null || b == null) return a == b;
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        static string Hx(byte[] b) { return b == null ? "null" : BitConverter.ToString(b).Replace("-", " "); }

        static void Bytes(TestLog t, string name, byte[] expected, byte[] actual)
        {
            t.Check(Same(expected, actual) ? name : name + ": expected <" + Hx(expected) + "> got <" + Hx(actual) + ">", Same(expected, actual));
        }

        static bool Throws(Action a) { try { a(); return false; } catch (ArgumentException) { return true; } }

        static void Le32(byte[] f, int o, long v) { f[o] = (byte)v; f[o + 1] = (byte)(v >> 8); f[o + 2] = (byte)(v >> 16); f[o + 3] = (byte)(v >> 24); }

        static byte[] Key(int start) { var k = new byte[32]; for (int i = 0; i < 32; i++) k[i] = (byte)(start + i); return k; }

        static byte[] Cat(params byte[][] parts)
        {
            var o = new List<byte>();
            foreach (byte[] p in parts) o.AddRange(p);
            return o.ToArray();
        }

        static byte[] Asc(string s) { return Encoding.ASCII.GetBytes(s); }

        static byte[] Fill(int n, byte v) { var b = new byte[n]; for (int i = 0; i < n; i++) b[i] = v; return b; }

        static byte[] Head(byte[] f, int n) { var r = new byte[n]; Array.Copy(f, r, n); return r; }

        static bool HasRun(byte[] data, byte[] run)
        {
            for (int i = 0; i + run.Length <= data.Length; i++)
            {
                bool m = true;
                for (int j = 0; j < run.Length && m; j++) if (data[i + j] != run[j]) m = false;
                if (m) return true;
            }
            return false;
        }

        static byte[] SelfFrame(byte[] name)
        {
            var f = new byte[58];
            f[0] = 5; f[1] = 1; f[2] = 22; f[3] = 30;
            Array.Copy(Key(0x20), 0, f, 4, 32);
            Le32(f, 36, 37500000); Le32(f, 40, -122400000);
            f[44] = 1; f[45] = 2; f[46] = 0x15; f[47] = 1;
            Le32(f, 48, 910525); Le32(f, 52, 62500); f[56] = 7; f[57] = 5;
            return Cat(f, name);
        }

        static byte[] DevFrame(int len)
        {
            var f = new byte[82];
            f[0] = 13; f[1] = 14; f[2] = 50; f[3] = 40;
            f[4] = 0x40; f[5] = 0xE2; f[6] = 0x01; f[7] = 0x00;       // PIN 123456
            Array.Copy(Asc("3 Dec 2026"), 0, f, 8, 10);
            Array.Copy(Asc("RAK WisMesh Pocket"), 0, f, 20, 18);
            Array.Copy(Asc("v1.19.0"), 0, f, 60, 7);
            f[80] = 1; f[81] = 2;
            return Head(f, len);
        }

        static byte[] ContactFrame(byte code, int type, int flags, int pathLen, byte[] path, byte[] name)
        {
            var f = new byte[148];
            f[0] = code; Array.Copy(Key(0x50), 0, f, 1, 32);
            f[33] = (byte)type; f[34] = (byte)flags; f[35] = (byte)pathLen;
            Array.Copy(path, 0, f, 36, path.Length);
            Array.Copy(name, 0, f, 100, name.Length);
            Le32(f, 132, 1700000000); Le32(f, 136, 51500000); Le32(f, 140, -100000); Le32(f, 144, 1700000123);
            return f;
        }

        static byte[] Raw88(int snrQ, int rssi, byte[] raw) { return Cat(new byte[] { 0x88, (byte)snrQ, (byte)rssi }, raw); }

        static byte[] V3Msg(byte[] text) { return Cat(H("10 E2 00 00 01 02 03 04 05 06 02 00 78 56 34 12"), text); }

        static string MsgText(byte[] text)
        {
            IncomingMessage m;
            return Proto.TryMessage(V3Msg(text), out m) ? m.Text : "<fail>";
        }

        // ---------------------------------------------------------- run

        public static void Run(TestLog t)
        {
            Builders(t);
            Parsers(t);
            Messages(t);
            Utf8(t);
            Errors(t);
            Redaction(t);
            Trace(t);
            Names(t);
            Fuzz(t);
        }

        static void Builders(TestLog t)
        {
            Bytes(t, "AppStart", H("01 00 00 00 00 00 00 00 4D 45 53 48 44 4F 53"), Proto.AppStart("MESHDOS"));
            t.Equal("AppStart name cut to 31 bytes", 8 + 31, Proto.AppStart(new string('x', 80)).Length);
            Bytes(t, "AppStart null name", H("01 00 00 00 00 00 00 00"), Proto.AppStart(null));
            Bytes(t, "DeviceQuery", H("16 0E"), Proto.DeviceQuery());
            Bytes(t, "GetContacts", H("04"), Proto.GetContacts());
            Bytes(t, "GetContactByKey", Cat(H("1E"), Key(1)), Proto.GetContactByKey(Key(1)));
            t.Check("GetContactByKey rejects a short key", Throws(delegate { Proto.GetContactByKey(new byte[5]); }));
            t.Check("GetContactByKey rejects null", Throws(delegate { Proto.GetContactByKey(null); }));
            Bytes(t, "GetDeviceTime", H("05"), Proto.GetDeviceTime());
            Bytes(t, "SetDeviceTime", H("06 04 03 02 01"), Proto.SetDeviceTime(0x01020304));
            Bytes(t, "SendText", H("02 00 01 78 56 34 12 AA BB CC DD EE FF 68 69"), Proto.SendText(H("AA BB CC DD EE FF"), 1, 0x12345678, "hi"));
            byte[] big = Proto.SendText(new byte[6], 0, 1, new string('a', 300));
            t.Equal("SendText cut to 160 text bytes", 13 + 160, big.Length);
            byte[] e1 = Proto.SendText(new byte[6], 0, 1, "a" + new string('é', 90));
            t.Equal("SendText never splits a two-byte character", 13 + 159, e1.Length);
            t.Check("SendText cut text is valid UTF-8", Proto.DecodeUtf8(e1, 13, e1.Length - 13, false).Length == 80);
            byte[] e2 = Proto.SendText(new byte[6], 0, 1, new string('a', 158) + "\U0001F600");
            t.Equal("SendText never splits an emoji", 13 + 158, e2.Length);
            byte[] e3 = Proto.SendText(new byte[6], 0, 1, "a\0b\nc\ud800d");
            Bytes(t, "SendText drops NUL and lone surrogate, newline becomes space", H("61 62 20 63 64"), Head2(e3, 13));
            t.Check("SendText rejects a short prefix", Throws(delegate { Proto.SendText(new byte[3], 0, 1, "x"); }));
            Bytes(t, "SendChannelText", H("03 00 02 78 56 34 12 68 69"), Proto.SendChannelText(2, 0x12345678, "hi"));
            t.Equal("SendChannelText cut", 7 + 160, Proto.SendChannelText(0, 1, new string('z', 999)).Length);
            t.Check("SendChannelText rejects index 256", Throws(delegate { Proto.SendChannelText(256, 1, "x"); }));
            Bytes(t, "SyncNext", H("0A"), Proto.SyncNext());
            Bytes(t, "GetChannel", H("1F 03"), Proto.GetChannel(3));
            t.Check("GetChannel rejects -1", Throws(delegate { Proto.GetChannel(-1); }));
            Bytes(t, "SendAdvert flood", H("07 01"), Proto.SendAdvert(true));
            Bytes(t, "SendAdvert nearby", H("07 00"), Proto.SendAdvert(false));
            Bytes(t, "SetName", H("08 42 6F 62"), Proto.SetName("Bob"));
            t.Equal("SetName cut to 31 bytes", 32, Proto.SetName(new string('n', 60)).Length);
            t.Equal("SetName multibyte cut on a boundary", 1 + 30, Proto.SetName(new string('é', 20)).Length);
            t.Check("SetName rejects empty", Throws(delegate { Proto.SetName(""); }));
            Bytes(t, "SetRadio 910.525 BW 62.5 SF7 CR5 repeat on", H("0B BD E4 0D 00 24 F4 00 00 07 05 01"), Proto.SetRadio(910525, 62500, 7, 5, true));
            Bytes(t, "SetRadio 910.525 BW 62.5 SF7 CR5 repeat off", H("0B BD E4 0D 00 24 F4 00 00 07 05 00"), Proto.SetRadio(910525, 62500, 7, 5, false));
            t.Equal("SetRadio is always 12 bytes", 12, Proto.SetRadio(869525, 250000, 11, 8, false).Length);
            t.Check("SetRadio rejects SF13", Throws(delegate { Proto.SetRadio(910525, 62500, 13, 5, false); }));
            t.Check("SetRadio rejects CR4", Throws(delegate { Proto.SetRadio(910525, 62500, 7, 4, false); }));
            t.Check("SetRadio rejects 100 MHz", Throws(delegate { Proto.SetRadio(100000, 62500, 7, 5, false); }));
            t.Check("SetRadio rejects bandwidth 1 kHz", Throws(delegate { Proto.SetRadio(910525, 1000, 7, 5, false); }));
            Bytes(t, "SetTxPower 22", H("0C 16"), Proto.SetTxPower(22));
            Bytes(t, "SetTxPower -5", H("0C FB"), Proto.SetTxPower(-5));
            t.Check("SetTxPower rejects -10", Throws(delegate { Proto.SetTxPower(-10); }));
            Bytes(t, "ResetPath", Cat(H("0D"), Key(9)), Proto.ResetPath(Key(9)));
            Bytes(t, "RemoveContact", Cat(H("0F"), Key(9)), Proto.RemoveContact(Key(9)));
            t.Check("RemoveContact rejects 33 bytes", Throws(delegate { Proto.RemoveContact(new byte[33]); }));
            Bytes(t, "Reboot", H("13 72 65 62 6F 6F 74"), Proto.Reboot());
            Bytes(t, "GetBattery", H("14"), Proto.GetBattery());
            Bytes(t, "GetStats radio", H("38 01"), Proto.GetStats(1));
            t.Check("GetStats rejects 3", Throws(delegate { Proto.GetStats(3); }));
            Bytes(t, "CliGetBuzzer", H("42 67 65 74 20 62 75 7A 7A 65 72"), Proto.CliGetBuzzer());
            Bytes(t, "CliSetBuzzer on", H("42 73 65 74 20 62 75 7A 7A 65 72 20 6F 6E"), Proto.CliSetBuzzer(true));
            Bytes(t, "CliSetBuzzer off", H("42 73 65 74 20 62 75 7A 7A 65 72 20 6F 66 66"), Proto.CliSetBuzzer(false));
        }

        static byte[] Head2(byte[] f, int from) { var r = new byte[f.Length - from]; Array.Copy(f, from, r, 0, r.Length); return r; }

        static void Parsers(TestLog t)
        {
            // self info
            SelfInfo s;
            t.Check("SelfInfo ok", Proto.TrySelfInfo(SelfFrame(Asc("Pocket")), out s));
            t.Equal("SelfInfo name", "Pocket", s.Name);
            t.Equal("SelfInfo tx power", 22, s.TxPower); t.Equal("SelfInfo max power", 30, s.MaxTxPower);
            t.Equal("SelfInfo freq", 910525u, s.FreqKHz); t.Equal("SelfInfo bw", 62500u, s.BwHz);
            t.Equal("SelfInfo sf", 7, s.Sf); t.Equal("SelfInfo cr", 5, s.Cr);
            t.Equal("SelfInfo lat", 37500000, s.LatE6); t.Equal("SelfInfo lon", -122400000, s.LonE6);
            t.Equal("SelfInfo flags", "1,2,21,1", s.MultiAcks + "," + s.AdvertLocPolicy + "," + s.TelemetryModes + "," + s.ManualAdd);
            t.Equal("SelfInfo key first byte", (byte)0x20, s.PublicKey[0]);
            t.Check("SelfInfo name stops at NUL", Proto.TrySelfInfo(SelfFrame(new byte[] { 65, 98, 0, 99, 100 }), out s) && s.Name == "Ab");
            t.Check("SelfInfo empty name", Proto.TrySelfInfo(SelfFrame(new byte[0]), out s) && s.Name == "");
            t.Check("SelfInfo truncated", !Proto.TrySelfInfo(Head(SelfFrame(new byte[0]), 57), out s) && s == null);
            t.Check("SelfInfo empty", !Proto.TrySelfInfo(new byte[0], out s));
            t.Check("SelfInfo null", !Proto.TrySelfInfo(null, out s));
            t.Check("SelfInfo wrong code", !Proto.TrySelfInfo(Cat(H("0D"), new byte[60]), out s));

            // device info
            DeviceInfo d;
            t.Check("DeviceInfo 82 bytes", Proto.TryDeviceInfo(DevFrame(82), out d));
            t.Equal("DeviceInfo max contacts doubled", 100, d.MaxContacts);
            t.Equal("DeviceInfo max channels", 40, d.MaxChannels);
            t.Equal("DeviceInfo firmware", 14, d.FirmwareCode);
            t.Equal("DeviceInfo build", "3 Dec 2026", d.BuildDate);
            t.Equal("DeviceInfo model", "RAK WisMesh Pocket", d.Model);
            t.Equal("DeviceInfo version", "v1.19.0", d.Version);
            t.Check("DeviceInfo repeat and hash mode", d.RepeatKnown && d.Repeat && d.PathHashMode == 2);
            t.Check("DeviceInfo 81 bytes has no hash mode", Proto.TryDeviceInfo(DevFrame(81), out d) && d.RepeatKnown && d.PathHashMode == 0);
            t.Check("DeviceInfo 80 bytes: repeat unknown", Proto.TryDeviceInfo(DevFrame(80), out d) && !d.RepeatKnown && !d.Repeat);
            t.Check("DeviceInfo 79 bytes", !Proto.TryDeviceInfo(DevFrame(79), out d));
            t.Check("DeviceInfo empty", !Proto.TryDeviceInfo(new byte[0], out d));

            // contacts
            Contact c;
            byte[] flood = ContactFrame(3, 2, 1, 0xFF, new byte[0], Asc("Hill Repeater"));
            t.Check("Contact flood ok", Proto.TryContact(flood, out c));
            t.Equal("Contact name", "Hill Repeater", c.Name);
            t.Check("Contact type and favourite", c.Type == ContactType.Repeater && c.Favourite);
            t.Check("Contact unknown route", c.PathLen == 0xFF && c.Hops == -1 && c.Path.Length == 0);
            t.Check("Contact times", c.LastAdvert == 1700000000u && c.LastMod == 1700000123u);
            t.Check("Contact position", c.LatE6 == 51500000 && c.LonE6 == -100000);
            t.Check("Contact on device", c.OnDevice);
            t.Equal("Contact key", 0x50, (int)c.PublicKey[0]);
            t.Check("Contact direct route has zero hops", Proto.TryContact(ContactFrame(3, 1, 0, 0, new byte[0], Asc("A")), out c) && c.Hops == 0 && c.Path.Length == 0);
            t.Check("Contact two hops", Proto.TryContact(ContactFrame(3, 1, 0, 2, H("AA BB"), Asc("A")), out c) && c.Hops == 2 && Same(c.Path, H("AA BB")));
            t.Check("Contact 3 hops of 2-byte hashes", Proto.TryContact(ContactFrame(3, 1, 0, 0x43, H("01 02 03 04 05 06"), Asc("A")), out c) && c.Hops == 3 && c.Path.Length == 6);
            t.Check("Contact path length with reserved hash size is refused", !Proto.TryContact(ContactFrame(3, 1, 0, 0xC1, H("01"), Asc("A")), out c));
            t.Check("Contact path longer than 64 bytes is refused", !Proto.TryContact(ContactFrame(3, 1, 0, 0x7F, H("01"), Asc("A")), out c));
            t.Check("Contact 63 one-byte hashes", Proto.TryContact(ContactFrame(3, 1, 0, 63, Fill(63, 7), Asc("A")), out c) && c.Path.Length == 63);
            t.Check("Contact push 0x8A is not on the device", Proto.TryContact(ContactFrame(0x8A, 4, 0, 0xFF, new byte[0], Asc("S")), out c) && !c.OnDevice && c.Type == ContactType.Sensor);
            t.Check("Contact unknown type becomes None", Proto.TryContact(ContactFrame(3, 9, 0, 0xFF, new byte[0], Asc("S")), out c) && c.Type == ContactType.None);
            t.Check("Contact name stops at NUL", Proto.TryContact(ContactFrame(3, 1, 0, 0xFF, new byte[0], new byte[] { 88, 0, 89, 90 }), out c) && c.Name == "X");
            t.Check("Contact truncated", !Proto.TryContact(Head(flood, 147), out c));
            t.Check("Contact empty", !Proto.TryContact(new byte[0], out c));
            t.Check("Contact wrong code", !Proto.TryContact(ContactFrame(4, 1, 0, 0xFF, new byte[0], Asc("A")), out c));

            uint u;
            t.Check("ContactsStart", Proto.TryContactsStart(H("02 2C 01 00 00"), out u) && u == 300);
            t.Check("ContactsStart truncated", !Proto.TryContactsStart(H("02 2C 01 00"), out u));
            t.Check("ContactsEnd", Proto.TryContactsEnd(H("04 78 56 34 12"), out u) && u == 0x12345678);
            t.Check("ContactsEnd truncated", !Proto.TryContactsEnd(H("04"), out u));
            t.Check("ContactsEnd empty", !Proto.TryContactsEnd(new byte[0], out u));

            // channel
            var ch = new byte[50]; ch[0] = 18; ch[1] = 3; Array.Copy(Asc("Public"), 0, ch, 2, 6);
            for (int i = 34; i < 50; i++) ch[i] = (byte)(0xA0 + i);
            Channel cc;
            t.Check("Channel ok", Proto.TryChannel(ch, out cc) && cc.Index == 3 && cc.Name == "Public");
            t.Equal("Channel conversation id", "g:3:Public", cc.ConversationId);
            ch[2] = 0; ch[3] = 0; ch[4] = 0; ch[5] = 0; ch[6] = 0; ch[7] = 0;
            t.Check("Channel unused slot has an empty name", Proto.TryChannel(ch, out cc) && cc.Name == "");
            t.Check("Channel truncated", !Proto.TryChannel(Head(ch, 49), out cc));
            t.Check("Channel empty", !Proto.TryChannel(new byte[0], out cc));

            // time
            t.Check("Time", Proto.TryTime(H("09 00 CA 9A 3B"), out u) && u == 1000000000u);
            t.Check("Time truncated", !Proto.TryTime(H("09 00 CA"), out u));

            // battery
            BatteryInfo b;
            t.Check("Battery ok", Proto.TryBattery(H("0C 68 10 64 00 00 00 00 04 00 00"), out b) && b.MilliVolts == 4200 && b.UsedKb == 100 && b.TotalKb == 1024);
            t.Check("Battery voltage only (older firmware)", Proto.TryBattery(H("0C 68 10"), out b) && b.MilliVolts == 4200 && b.TotalKb == 0);
            t.Check("Battery truncated", !Proto.TryBattery(H("0C 68"), out b));

            // stats
            var st = new StatsInfo();
            t.Check("Stats core", Proto.TryStats(H("18 00 68 10 10 0E 00 00 03 00 05"), st) && st.HasCore && st.BatteryMv == 4200 && st.UptimeSecs == 3600 && st.ErrFlags == 3 && st.QueueLen == 5);
            t.Check("Stats core sets Updated", st.Updated > DateTime.Now.AddMinutes(-1));
            t.Check("Stats radio", Proto.TryStats(H("18 01 92 FF A4 1E 0A 00 00 00 64 00 00 00"), st) && st.HasRadio && st.NoiseFloor == -110 && st.LastRssi == -92 && st.LastSnr == 7.5 && st.TxAirSecs == 10 && st.RxAirSecs == 100);
            t.Check("Stats radio negative SNR", Proto.TryStats(H("18 01 92 FF A4 E2 00 00 00 00 00 00 00 00"), st) && st.LastSnr == -7.5);
            var st2 = new StatsInfo();
            t.Check("Stats packets", Proto.TryStats(H("18 02 01 00 00 00 02 00 00 00 03 00 00 00 04 00 00 00 05 00 00 00 06 00 00 00 07 00 00 00"), st2) && st2.HasPackets && st2.Recv == 1 && st2.Sent == 2 && st2.SentFlood == 3 && st2.SentDirect == 4 && st2.RecvFlood == 5 && st2.RecvDirect == 6 && st2.RecvErrors == 7);
            t.Check("Stats packets leaves other parts alone", !st2.HasCore && !st2.HasRadio);
            var st3 = new StatsInfo();
            t.Check("Stats truncated core", !Proto.TryStats(H("18 00 68 10 10 0E 00 00 03 00"), st3) && !st3.HasCore);
            t.Check("Stats truncated radio", !Proto.TryStats(H("18 01 92 FF A4 1E 0A 00 00 00 64 00 00"), st3) && !st3.HasRadio);
            t.Check("Stats truncated packets", !Proto.TryStats(Head(H("18 02 01 00 00 00 02 00 00 00 03 00 00 00 04 00 00 00 05 00 00 00 06 00 00 00 07 00 00 00"), 29), st3) && !st3.HasPackets);
            t.Check("Stats unknown type", !Proto.TryStats(H("18 07 00 00 00 00 00 00 00 00 00 00 00 00 00 00"), st3));
            t.Check("Stats empty and null target", !Proto.TryStats(new byte[0], st3) && !Proto.TryStats(H("18 00 68 10 10 0E 00 00 03 00 05"), null));

            // sent / confirmed
            bool fl; uint ack, ms;
            t.Check("Sent ok", Proto.TrySent(H("06 01 AA BB CC DD 88 13 00 00"), out fl, out ack, out ms) && fl && ack == 0xDDCCBBAAu && ms == 5000);
            t.Check("Sent direct", Proto.TrySent(H("06 00 00 00 00 00 10 00 00 00"), out fl, out ack, out ms) && !fl && ack == 0 && ms == 16);
            t.Check("Sent truncated", !Proto.TrySent(H("06 01 AA BB CC DD 88 13 00"), out fl, out ack, out ms));
            t.Check("Confirmed ok", Proto.TryConfirmed(H("82 AA BB CC DD 48 03 00 00"), out ack, out ms) && ack == 0xDDCCBBAAu && ms == 840);
            t.Check("Confirmed truncated", !Proto.TryConfirmed(H("82 AA BB CC DD 48 03 00"), out ack, out ms));
            t.Check("Confirmed wrong code", !Proto.TryConfirmed(H("83 AA BB CC DD 48 03 00 00"), out ack, out ms));

            // cli reply
            string txt;
            t.Check("CliReply on", Proto.TryCliReply(H("1D 3E 20 6F 6E"), out txt) && txt == "> on");
            t.Check("CliReply empty text", Proto.TryCliReply(H("1D"), out txt) && txt == "");
            t.Check("CliReply empty frame", !Proto.TryCliReply(new byte[0], out txt));

            // key pushes
            byte[] k;
            t.Check("KeyPush 0x80", Proto.TryKeyPush(Cat(H("80"), Key(3)), out k) && Same(k, Key(3)));
            t.Check("KeyPush 0x81", Proto.TryKeyPush(Cat(H("81"), Key(4)), out k) && Same(k, Key(4)));
            t.Check("KeyPush 0x8F", Proto.TryKeyPush(Cat(H("8F"), Key(5)), out k) && Same(k, Key(5)));
            t.Check("KeyPush truncated", !Proto.TryKeyPush(Head(Cat(H("80"), Key(3)), 32), out k));
            t.Check("KeyPush wrong code", !Proto.TryKeyPush(Cat(H("82"), Key(3)), out k));
        }

        static void Messages(TestLog t)
        {
            IncomingMessage m;
            t.Check("V3 contact message", Proto.TryMessage(V3Msg(Asc("hello")), out m));
            t.Check("V3 contact fields", !m.IsChannel && m.ChannelIndex == -1 && m.Hops == 2 && m.TxtType == 0 && m.Timestamp == 0x12345678u && m.Snr == -7.5 && m.Text == "hello" && m.Sender == "");
            Bytes(t, "V3 contact prefix", H("01 02 03 04 05 06"), m.Prefix);
            t.Equal("Unsigned message has no signer", 0, m.SignerPrefix.Length);
            t.Check("V3 direct route is -1 hops", Proto.TryMessage(H("10 04 00 00 01 02 03 04 05 06 FF 00 78 56 34 12 68 69"), out m) && m.Hops == -1 && m.Snr == 1.0);
            t.Check("Hops use only the low 6 bits", Proto.TryMessage(H("10 04 00 00 01 02 03 04 05 06 43 00 78 56 34 12 68 69"), out m) && m.Hops == 3);
            t.Check("Signed message", Proto.TryMessage(H("10 00 00 00 01 02 03 04 05 06 01 02 78 56 34 12 DE AD BE EF 68 69"), out m) && m.TxtType == 2 && Same(m.SignerPrefix, H("DE AD BE EF")) && m.Text == "hi");
            t.Check("Signed message without signer bytes", !Proto.TryMessage(H("10 00 00 00 01 02 03 04 05 06 01 02 78 56 34 12 DE AD"), out m));
            t.Check("Message with no text", Proto.TryMessage(H("10 00 00 00 01 02 03 04 05 06 01 00 78 56 34 12"), out m) && m.Text == "");
            t.Check("V3 contact truncated", !Proto.TryMessage(H("10 00 00 00 01 02 03 04 05 06 01 00 78 56 34"), out m));
            t.Check("Old contact message (code 7)", Proto.TryMessage(H("07 0A 0B 0C 0D 0E 0F 03 00 78 56 34 12 79 6F"), out m) && !m.IsChannel && m.Hops == 3 && double.IsNaN(m.Snr) && m.Text == "yo" && m.Prefix[0] == 0x0A);
            t.Check("Old contact message truncated", !Proto.TryMessage(H("07 0A 0B 0C 0D 0E 0F 03 00 78 56 34"), out m));

            t.Check("V3 channel message", Proto.TryMessage(H("11 18 00 00 02 FF 00 78 56 34 12 41 6C 69 63 65 3A 20 68 69 20 74 68 65 72 65"), out m));
            t.Check("V3 channel fields", m.IsChannel && m.ChannelIndex == 2 && m.Hops == -1 && m.Snr == 6.0 && m.Sender == "Alice" && m.Text == "hi there" && m.Prefix.Length == 0);
            t.Check("Channel text splits at the first colon-space only", Proto.TryMessage(Cat(H("11 00 00 00 00 01 00 01 00 00 00"), Asc("Bob: note: this")), out m) && m.Sender == "Bob" && m.Text == "note: this");
            t.Check("Channel text without separator has no sender", Proto.TryMessage(Cat(H("11 00 00 00 00 01 00 01 00 00 00"), Asc("just text")), out m) && m.Sender == "" && m.Text == "just text");
            t.Check("Channel text with a colon but no space", Proto.TryMessage(Cat(H("11 00 00 00 00 01 00 01 00 00 00"), Asc("a:b")), out m) && m.Sender == "" && m.Text == "a:b");
            t.Check("Channel text starting with colon-space", Proto.TryMessage(Cat(H("11 00 00 00 00 01 00 01 00 00 00"), Asc(": x")), out m) && m.Sender == "" && m.Text == "x");
            t.Check("Old channel message (code 8)", Proto.TryMessage(Cat(H("08 05 02 00 78 56 34 12"), Asc("Z: ok")), out m) && m.IsChannel && m.ChannelIndex == 5 && m.Hops == 2 && m.Sender == "Z" && m.Text == "ok" && double.IsNaN(m.Snr));
            t.Check("Channel message truncated", !Proto.TryMessage(H("11 00 00 00 00 01 00 01 00 00"), out m));
            t.Check("Channel byte 4 of a 'signed' type is plain text", Proto.TryMessage(Cat(H("11 00 00 00 00 01 02 78 56 34 12"), Asc("Q: w")), out m) && m.Sender == "Q" && m.Text == "w");
            t.Check("Message wrong code", !Proto.TryMessage(H("0A"), out m));
            t.Check("Message empty", !Proto.TryMessage(new byte[0], out m));
            t.Check("Message null", !Proto.TryMessage(null, out m));
        }

        static void Utf8(TestLog t)
        {
            t.Equal("UTF-8 plain accents kept", "café", MsgText(H("63 61 66 C3 A9")));
            t.Equal("UTF-8 euro kept", "5€", MsgText(H("35 E2 82 AC")));
            t.Equal("UTF-8 emoji kept", "x\U0001F600", MsgText(H("78 F0 9F 98 80")));
            t.Equal("UTF-8 cut inside a 2-byte character", "caf", MsgText(H("63 61 66 C3")));
            t.Equal("UTF-8 cut inside a 3-byte character", "caf", MsgText(H("63 61 66 E2 82")));
            t.Equal("UTF-8 cut inside a 4-byte character", "ab", MsgText(H("61 62 F0 9F 98")));
            t.Equal("UTF-8 stray continuation byte dropped", "ab", MsgText(H("61 80 62")));
            t.Equal("UTF-8 0xFF dropped", "ab", MsgText(H("61 FF 62")));
            t.Equal("UTF-8 overlong NUL dropped", "ab", MsgText(H("61 C0 80 62")));
            t.Equal("UTF-8 overlong slash dropped", "ab", MsgText(H("61 E0 80 AF 62")));
            t.Equal("UTF-8 encoded surrogate dropped", "ab", MsgText(H("61 ED A0 80 62")));
            t.Equal("UTF-8 above U+10FFFF dropped", "ab", MsgText(H("61 F4 90 80 80 62")));
            t.Equal("UTF-8 lead byte then ASCII keeps the ASCII", "ab", MsgText(H("61 C3 62")));
            t.Equal("UTF-8 text stops at NUL", "ab", MsgText(H("61 62 00 63")));
            t.Check("UTF-8 no replacement characters ever", MsgText(H("61 FF C3 28 E2 28 A1 62 F0 28 8C BC")).IndexOf('�') < 0);
            t.Equal("DecodeUtf8 of nothing", "", Proto.DecodeUtf8(new byte[0], 0, 0, false));
            t.Equal("DecodeUtf8 bad range", "", Proto.DecodeUtf8(new byte[3], 5, 2, false));
            t.Equal("Utf8Clamp null", 0, Proto.Utf8Clamp(null, 10).Length);
            t.Equal("Utf8Clamp exact fit", 4, Proto.Utf8Clamp("\U0001F600", 4).Length);
            t.Equal("Utf8Clamp too small", 0, Proto.Utf8Clamp("\U0001F600", 3).Length);
        }

        static void Errors(TestLog t)
        {
            var seen = new HashSet<string>();
            for (int i = 1; i <= 6; i++)
            {
                string e = Proto.ErrorText(new byte[] { 1, (byte)i });
                t.Check("ErrorText " + i + " has plain text", e.Length > 10 && e.IndexOf("0x", StringComparison.Ordinal) < 0);
                seen.Add(e);
            }
            t.Equal("ErrorText codes 1..6 differ", 6, seen.Count);
            t.Check("ErrorText disabled (15)", Proto.ErrorText(new byte[] { 15 }).Length > 10);
            t.Check("ErrorText unknown code", Proto.ErrorText(new byte[] { 1, 99 }).Length > 10);
            t.Check("ErrorText error without code", Proto.ErrorText(new byte[] { 1 }).Length > 10);
            t.Equal("ErrorText of OK", "", Proto.ErrorText(new byte[] { 0 }));
            t.Equal("ErrorText of empty", "", Proto.ErrorText(new byte[0]));
            t.Equal("ErrorText of null", "", Proto.ErrorText(null));
            t.Check("IsPush", Proto.IsPush(H("83")) && Proto.IsPush(H("80")) && !Proto.IsPush(H("7F")) && !Proto.IsPush(new byte[0]) && !Proto.IsPush(null));
        }

        static void Redaction(TestLog t)
        {
            // device info: PIN 40 E2 01 00 (123456)
            PacketEntry e = Proto.Describe(DevFrame(82), false);
            t.Check("Redact DEVICE_INFO bytes 4-7", e.Redacted && e.Data[4] == 0 && e.Data[5] == 0 && e.Data[6] == 0 && e.Data[7] == 0);
            t.Check("Redact DEVICE_INFO keeps the rest", e.Data[3] == 40 && e.Data[8] == (byte)'3' && e.Data[80] == 1);
            t.Check("Redact DEVICE_INFO leaves no PIN in Data", !HasRun(e.Data, H("40 E2 01 00")));
            t.Check("Redact DEVICE_INFO summary has no PIN", e.Summary.IndexOf("123456", StringComparison.Ordinal) < 0 && e.Summary.IndexOf("E201", StringComparison.OrdinalIgnoreCase) < 0);
            t.Check("DEVICE_INFO is not redacted when sent", !Proto.Describe(DevFrame(82), true).Redacted);
            byte[] devOrig = DevFrame(82); Proto.Describe(devOrig, false);
            t.Check("Describe does not change the caller's frame", devOrig[4] == 0x40);
            t.Check("Redact DEVICE_INFO truncated at byte 6", Proto.Describe(DevFrame(6), false).Data[5] == 0);

            // channel info: secret at 34-49
            var ch = new byte[50]; ch[0] = 18; ch[1] = 1; Array.Copy(Asc("Hikers"), 0, ch, 2, 6);
            for (int i = 34; i < 50; i++) ch[i] = (byte)(0xC0 + i - 34);
            e = Proto.Describe(ch, false);
            bool z = true; for (int i = 34; i < 50; i++) if (e.Data[i] != 0) z = false;
            t.Check("Redact CHANNEL_INFO bytes 34-49", e.Redacted && z);
            t.Check("Redact CHANNEL_INFO keeps the name", e.Data[2] == (byte)'H' && e.Data[1] == 1);
            t.Check("Redact CHANNEL_INFO leaves no secret run", !HasRun(e.Data, H("C0 C1 C2 C3")) && e.Summary.IndexOf("C0C1", StringComparison.OrdinalIgnoreCase) < 0 && e.Summary.IndexOf("C0 C1", StringComparison.OrdinalIgnoreCase) < 0);
            t.Check("CHANNEL_INFO summary names the channel", e.Summary.IndexOf("Hikers", StringComparison.Ordinal) >= 0);

            // default flood scope: key at 32-47
            var sc = new byte[48]; sc[0] = 28; Array.Copy(Asc("north"), 0, sc, 1, 5);
            for (int i = 32; i < 48; i++) sc[i] = (byte)(0xD0 + i - 32);
            e = Proto.Describe(sc, false);
            z = true; for (int i = 32; i < 48; i++) if (e.Data[i] != 0) z = false;
            t.Check("Redact DEFAULT_FLOOD_SCOPE bytes 32-47", e.Redacted && z && e.Data[1] == (byte)'n');
            t.Check("Redact DEFAULT_FLOOD_SCOPE summary", e.Summary.IndexOf("D0D1", StringComparison.OrdinalIgnoreCase) < 0);

            // private key
            var pk = new byte[65]; pk[0] = 14; for (int i = 1; i < 65; i++) pk[i] = (byte)(0xE0 + (i % 16));
            e = Proto.Describe(pk, false);
            z = true; for (int i = 1; i < 65; i++) if (e.Data[i] != 0) z = false;
            t.Check("Redact PRIVATE_KEY everything after byte 0", e.Redacted && z && e.Data[0] == 14 && e.Data.Length == 65);
            t.Check("PRIVATE_KEY summary hides it", e.Summary.IndexOf("E0", StringComparison.OrdinalIgnoreCase) < 0);

            // CLI replies
            e = Proto.Describe(Cat(H("1D"), Asc("> PIN is 123456")), false);
            z = true; for (int i = 1; i < e.Data.Length; i++) if (e.Data[i] != 0) z = false;
            t.Check("Redact CLI reply with pin", e.Redacted && z && e.Summary.IndexOf("123456", StringComparison.Ordinal) < 0);
            e = Proto.Describe(Cat(H("1D"), Asc("> my pwd=abc")), false);
            t.Check("Redact CLI reply with pwd", e.Redacted && e.Data[3] == 0 && e.Summary.IndexOf("abc", StringComparison.Ordinal) < 0);
            e = Proto.Describe(Cat(H("1D"), Asc("> on")), false);
            t.Check("CLI reply without secrets is kept", !e.Redacted && e.Data[3] == (byte)'o' && e.Summary == "> on");

            // sent commands
            e = Proto.Describe(H("17"), true);
            t.Check("Redact sent 23 (export key)", e.Redacted);
            var imp = Cat(H("18"), Fill(64, 0xAB));
            e = Proto.Describe(imp, true);
            t.Check("Redact sent 24 (import key)", e.Redacted && !HasRun(e.Data, H("AB AB")) && e.Data[0] == 24);
            var login = Cat(H("1A"), Key(0x40), Asc("hunter2"));
            e = Proto.Describe(login, true);
            t.Check("Redact sent 26 password only", e.Redacted && e.Data[32] == 0x5F && e.Data[33] == 0 && e.Data[39] == 0 && !HasRun(e.Data, Asc("hunter")));
            t.Check("Redact sent 26 summary", e.Summary.IndexOf("hunter", StringComparison.Ordinal) < 0);
            var setch = Cat(H("20 02"), Asc("Secret group".PadRight(32, '\0')), Fill(16, 0x99));
            e = Proto.Describe(setch, true);
            z = true; for (int i = 34; i < e.Data.Length; i++) if (e.Data[i] != 0) z = false;
            t.Check("Redact sent 32 secret", e.Redacted && z && e.Data[2] == (byte)'S' && !HasRun(e.Data, H("99 99 99 99")));
            var pin = H("25 40 E2 01 00");
            e = Proto.Describe(pin, true);
            t.Check("Redact sent 37 (PIN)", e.Redacted && !HasRun(e.Data, H("40 E2 01 00")) && e.Summary.IndexOf("123456", StringComparison.Ordinal) < 0);
            e = Proto.Describe(Cat(H("36 00"), Fill(16, 0x77)), true);
            t.Check("Redact sent 54 (scope key)", e.Redacted && e.Data[1] == 0 && !HasRun(e.Data, H("77 77")));
            var ds = Cat(H("3F"), Asc("north".PadRight(31, '\0')), Fill(16, 0x66));
            e = Proto.Describe(ds, true);
            t.Check("Redact sent 63 (default scope key)", e.Redacted && e.Data[1] == (byte)'n' && !HasRun(e.Data, H("66 66")));
            e = Proto.Describe(Cat(H("42"), Asc("set pin 123456")), true);
            t.Check("Redact sent CLI text with pin", e.Redacted && e.Data[1] == 0 && e.Summary.IndexOf("123456", StringComparison.Ordinal) < 0);
            e = Proto.Describe(Proto.CliSetBuzzer(true), true);
            t.Check("Buzzer command is not redacted", !e.Redacted && e.Summary == "set buzzer on");
            e = Proto.Describe(H("02 00 00 01 00 00 00 01 02 03 04 05 06 68 69"), true);
            t.Check("Ordinary message is not redacted", !e.Redacted && e.Data[13] == 0x68);
            t.Check("Redaction depends on direction", !Proto.Describe(imp, false).Redacted && !Proto.Describe(pin, false).Redacted);
        }

        // ---------------------------------------------------------- trace

        static byte[] TraceBack(uint tag, int exp, byte[] ids, sbyte[] snr4, sbyte final4, byte auth)
        {
            var o = new List<byte>();
            o.Add(0x89); o.Add(0); o.Add((byte)ids.Length); o.Add((byte)exp);
            for (int i = 0; i < 4; i++) o.Add((byte)(tag >> (8 * i)));
            o.Add(auth); o.Add(0); o.Add(0); o.Add(0);
            o.AddRange(ids);
            foreach (sbyte s in snr4) o.Add(unchecked((byte)s));
            o.Add(unchecked((byte)final4));
            return o.ToArray();
        }

        static void Trace(TestLog t)
        {
            Bytes(t, "TraceRoute 1-byte ids", H("24 78 56 34 12 00 00 00 00 00 01 02 03"), Proto.TraceRoute(0x12345678, 0, H("01 02 03")));
            Bytes(t, "TraceRoute 2-byte ids", H("24 01 00 00 00 00 00 00 00 01 AA BB CC DD"), Proto.TraceRoute(1, 1, H("AA BB CC DD")));
            Bytes(t, "TraceRoute 4-byte id", H("24 FF FF FF FF 00 00 00 00 02 01 02 03 04"), Proto.TraceRoute(0xFFFFFFFF, 2, H("01 02 03 04")));
            t.Check("TraceRoute: size exponent below 0", Throws(delegate { Proto.TraceRoute(1, -1, H("01")); }));
            t.Check("TraceRoute: size exponent above 3", Throws(delegate { Proto.TraceRoute(1, 4, H("01")); }));
            t.Check("TraceRoute: null ids", Throws(delegate { Proto.TraceRoute(1, 0, null); }));
            t.Check("TraceRoute: no ids", Throws(delegate { Proto.TraceRoute(1, 0, new byte[0]); }));
            t.Check("TraceRoute: ids that do not fill whole entries", Throws(delegate { Proto.TraceRoute(1, 1, H("01 02 03")); }));
            t.Equal("TraceRoute: 63 one-byte ids are fine", 10 + 63, Proto.TraceRoute(1, 0, new byte[63]).Length);
            t.Check("TraceRoute: 64 one-byte ids are too many", Throws(delegate { Proto.TraceRoute(1, 0, new byte[64]); }));
            t.Equal("TraceRoute: 54 two-byte ids still have a reply that fits", 10 + 108, Proto.TraceRoute(1, 1, new byte[108]).Length);
            t.Check("TraceRoute: 55 two-byte ids would have a reply that does not fit", Throws(delegate { Proto.TraceRoute(1, 1, new byte[110]); }));

            uint tag; int size; byte[][] ids; double[] snr;
            byte[] ok1 = H("89 00 03 00 78 56 34 12 00 00 00 00 11 22 33 14 F8 08 0C");
            t.Check("TryTrace 1-byte", Proto.TryTrace(ok1, out tag, out size, out ids, out snr) && tag == 0x12345678 && size == 1 && ids.Length == 3 && ids[0][0] == 0x11 && ids[2][0] == 0x33);
            t.Check("TryTrace SNR values", snr != null && snr.Length == 4 && snr[0] == 5.0 && snr[1] == -2.0 && snr[2] == 2.0 && snr[3] == 3.0);
            byte[] ok2 = H("89 00 04 01 01 00 00 00 00 00 00 00 AA BB CC DD E0 20 FC");
            t.Check("TryTrace 2-byte", Proto.TryTrace(ok2, out tag, out size, out ids, out snr) && tag == 1 && size == 2 && ids.Length == 2 && ids[1][0] == 0xCC && ids[1][1] == 0xDD);
            t.Check("TryTrace 2-byte SNR", snr.Length == 3 && snr[0] == -8.0 && snr[1] == 8.0 && snr[2] == -1.0);
            t.Check("TryTrace builds from TraceBack helper", Proto.TryTrace(TraceBack(7, 2, H("01 02 03 04"), new sbyte[] { 1 }, -4, 0), out tag, out size, out ids, out snr) && size == 4 && ids.Length == 1 && snr[1] == -1.0);
            t.Check("TryTrace rejects null", !Proto.TryTrace(null, out tag, out size, out ids, out snr) && ids == null && snr == null && tag == 0);
            t.Check("TryTrace rejects empty", !Proto.TryTrace(new byte[0], out tag, out size, out ids, out snr));
            byte[] other = (byte[])ok1.Clone(); other[0] = 0x88;
            t.Check("TryTrace rejects another code", !Proto.TryTrace(other, out tag, out size, out ids, out snr));
            for (int cut = 0; cut < ok1.Length; cut++)
                if (Proto.TryTrace(Head(ok1, cut), out tag, out size, out ids, out snr)) { t.Check("TryTrace rejects a frame cut to " + cut, false); break; }
            t.Check("TryTrace rejects every cut of a good frame", true);
            t.Check("TryTrace rejects one byte too many", !Proto.TryTrace(Cat(ok1, H("00")), out tag, out size, out ids, out snr));
            t.Check("TryTrace rejects no ids", !Proto.TryTrace(H("89 00 00 00 01 00 00 00 00 00 00 00 05"), out tag, out size, out ids, out snr));
            t.Check("TryTrace rejects an odd id byte count for 2-byte ids", !Proto.TryTrace(H("89 00 03 01 01 00 00 00 00 00 00 00 AA BB CC 01 02"), out tag, out size, out ids, out snr));
            t.Check("TryTrace rejects more than 176 bytes", !Proto.TryTrace(Cat(H("89 00 5A 00 01 00 00 00 00 00 00 00"), new byte[90], new byte[91]), out tag, out size, out ids, out snr));
            var big = new byte[63];
            t.Check("TryTrace accepts 63 one-byte ids", Proto.TryTrace(TraceBack(9, 0, big, new sbyte[63], 0, 0), out tag, out size, out ids, out snr) && ids.Length == 63 && snr.Length == 64);

            // Describe: the auth code is zero in our own traces and is hidden when it is not
            PacketEntry e = Proto.Describe(Proto.TraceRoute(5, 0, H("01 02 03")), true);
            t.Equal("Describe trace command name", "Trace path", e.Name);
            t.Equal("Describe trace command summary", "Trace through 3 nodes", e.Summary);
            t.Check("Describe trace command with zero code is not redacted", !e.Redacted);
            t.Equal("Describe trace command with 2-byte ids", "Trace through 2 nodes", Proto.Describe(Proto.TraceRoute(5, 1, H("01 02 03 04")), true).Summary);
            t.Equal("Describe trace command with one id", "Trace through 1 node", Proto.Describe(Proto.TraceRoute(5, 0, H("01")), true).Summary);
            byte[] withAuth = H("24 05 00 00 00 DE AD BE EF 00 01 02 03");
            e = Proto.Describe(withAuth, true);
            t.Check("Describe trace command hides a non-zero code", e.Redacted && e.Data[5] == 0 && e.Data[6] == 0 && e.Data[7] == 0 && e.Data[8] == 0 && e.Data[1] == 5 && e.Data[10] == 1);
            t.Check("Describe trace command summary has no code", !e.Summary.Contains("DE") && e.Summary.Contains("hidden"));
            t.Check("Describe does not change the trace frame", withAuth[5] == 0xDE);
            t.Equal("Describe short trace command", "Incomplete", Proto.Describe(H("24 01 02"), true).Summary);
            e = Proto.Describe(ok1, false);
            t.Equal("Describe trace push name", "Trace result", e.Name);
            t.Equal("Describe trace push summary", "Trace back from 3 nodes  last SNR 3.0", e.Summary);
            t.Check("Describe trace push with zero code is not redacted", !e.Redacted);
            byte[] pushAuth = TraceBack(5, 0, H("01 02"), new sbyte[] { 4, 4 }, 4, 0x99);
            e = Proto.Describe(pushAuth, false);
            t.Check("Describe trace push hides a non-zero code", e.Redacted && e.Data[8] == 0 && e.Data[9] == 0 && e.Data[10] == 0 && e.Data[11] == 0 && e.Data[4] == 5 && e.Data[12] == 1);
            t.Equal("Describe malformed trace push", "Incomplete", Proto.Describe(H("89 00 03 00 01 00 00 00 00 00 00 00 11"), false).Summary);
            t.Check("Describe tx and rx of the same code differ for 0x89", Proto.Describe(H("89"), true).Name != Proto.Describe(H("89"), false).Name);
            // the SENT reply of a trace carries the tag where a text message has its ack
            bool fl; uint ack, ms;
            t.Check("SENT reply of a trace: tag and timeout", Proto.TrySent(H("06 00 78 56 34 12 B8 0B 00 00"), out fl, out ack, out ms) && !fl && ack == 0x12345678 && ms == 3000);
        }

        static void Names(TestLog t)
        {
            PacketEntry e = Proto.Describe(H("0B BD E4 0D 00 24 F4 00 00 07 05 01"), true);
            t.Equal("Describe tx name", "Set radio", e.Name);
            t.Equal("Describe tx summary", "910.525 MHz  BW 62.5  SF7  CR5  repeat on", e.Summary);
            t.Check("Describe tx flag", e.Tx && e.Code == 11 && e.Seq == 0);
            t.Equal("Describe rx name 0x82", "Delivered", Proto.Describe(H("82 AA BB CC DD 48 03 00 00"), false).Name);
            t.Equal("Describe rx summary 0x82", "Ack DDCCBBAA  840 ms", Proto.Describe(H("82 AA BB CC DD 48 03 00 00"), false).Summary);
            t.Equal("Describe rx name 3", "Contact", Proto.Describe(ContactFrame(3, 1, 0, 0xFF, new byte[0], Asc("A")), false).Name);
            t.Equal("Describe tx and rx names differ for code 2", "Send message|Contacts start", Proto.Describe(H("02"), true).Name + "|" + Proto.Describe(H("02"), false).Name);
            t.Equal("Describe unknown tx", "Command 99", Proto.Describe(H("63"), true).Name);
            t.Equal("Describe unknown rx", "Reply 77", Proto.Describe(H("4D"), false).Name);
            t.Equal("Describe unknown push", "Push 0xA5", Proto.Describe(H("A5"), false).Name);
            t.Equal("Describe sent summary", "Flood  waits up to 5 s", Proto.Describe(H("06 01 AA BB CC DD 88 13 00 00"), false).Summary);
            t.Equal("Describe error summary", Proto.ErrorText(H("01 02")), Proto.Describe(H("01 02"), false).Summary);
            t.Equal("Describe message waiting", "Message waiting", Proto.Describe(H("83"), false).Name);
            t.Equal("Describe self info", "Pocket  910.525 MHz  SF7 CR5", Proto.Describe(SelfFrame(Asc("Pocket")), false).Summary);

            // LOG_RX_DATA
            var adv = new byte[118]; adv[0] = 0x11; adv[1] = 2; adv[2] = 0x0A; adv[3] = 0x0B;
            e = Proto.Describe(Raw88(30, unchecked((byte)-92), adv), false);
            t.Equal("Describe radio packet advert", "ADVERT flood 2 hops  SNR 7.5  RSSI -92  118 bytes", e.Summary);
            t.Equal("Describe radio packet name", "Radio packet", e.Name);
            t.Equal("Describe radio packet direct text", "TEXT direct 0 hops  SNR -7.5  RSSI -101  40 bytes",
                Proto.Describe(Raw88(unchecked((byte)-30), unchecked((byte)-101), Cat(H("0A 00"), new byte[38])), false).Summary);
            t.Equal("Describe radio packet scoped group flood", "GROUP flood 1 hop  SNR 0.0  RSSI -80  30 bytes",
                Proto.Describe(Raw88(0, unchecked((byte)-80), Cat(H("14 11 22 33 44 01 5A"), new byte[23])), false).Summary);
            t.Equal("Describe radio packet ack", "ACK flood 0 hops  SNR 2.5  RSSI -60  7 bytes",
                Proto.Describe(Raw88(10, unchecked((byte)-60), H("0D 00 01 02 03 04 05")), false).Summary);
            t.Equal("Describe radio packet bad path", "TRACE direct bad path  SNR 0.0  RSSI 0  4 bytes", Proto.Describe(Raw88(0, 0, H("26 C1 00 00")), false).Summary);
            t.Equal("Describe radio packet header only", "TEXT flood ?  SNR 0.0  RSSI 0  1 byte", Proto.Describe(Raw88(0, 0, H("09")), false).Summary);
            t.Equal("Describe radio packet too short", "Incomplete", Proto.Describe(H("88 01 02"), false).Summary);

            // empty, null, summaries short
            e = Proto.Describe(null, true);
            t.Check("Describe null", e.Data.Length == 0 && e.Name.Length > 0 && e.Summary.Length > 0 && !e.Redacted);
            e = Proto.Describe(new byte[0], false);
            t.Check("Describe empty", e.Data.Length == 0 && e.Name == "Empty frame");
            var frm = H("05"); t.Check("Describe returns its own copy of the data", !object.ReferenceEquals(frm, Proto.Describe(frm, true).Data));
            bool shortOk = true; var sb = new StringBuilder();
            byte[][] samples = new byte[][] { DevFrame(82), SelfFrame(Asc(new string('N', 40))), ContactFrame(3, 3, 0, 0x43, H("01 02 03 04 05 06"), Asc(new string('M', 31))), V3Msg(Asc(new string('t', 120))), Raw88(1, 1, adv) };
            for (int i = 0; i < samples.Length; i++)
            {
                int n = Proto.Describe(samples[i], false).Summary.Length;
                if (n > 60) { shortOk = false; sb.Append(" " + i + ":" + n); }
            }
            t.Check("Describe summaries fit in 60 characters" + sb, shortOk);
        }

        // ---------------------------------------------------------- fuzz

        static int Touch(byte[] f)
        {
            int ok = 0;
            SelfInfo s; DeviceInfo d; Contact c; uint u, u2; Channel ch; BatteryInfo b; bool fl; string txt; byte[] key; IncomingMessage m;
            if (Proto.TrySelfInfo(f, out s)) ok++;
            if (Proto.TryDeviceInfo(f, out d)) ok++;
            if (Proto.TryContact(f, out c)) ok++;
            if (Proto.TryContactsStart(f, out u)) ok++;
            if (Proto.TryContactsEnd(f, out u)) ok++;
            if (Proto.TryChannel(f, out ch)) ok++;
            if (Proto.TryTime(f, out u)) ok++;
            if (Proto.TryBattery(f, out b)) ok++;
            if (Proto.TryStats(f, new StatsInfo())) ok++;
            if (Proto.TrySent(f, out fl, out u, out u2)) ok++;
            if (Proto.TryConfirmed(f, out u, out u2)) ok++;
            if (Proto.TryCliReply(f, out txt)) ok++;
            if (Proto.TryKeyPush(f, out key)) ok++;
            if (Proto.TryMessage(f, out m)) ok++;
            uint tg; int isz; byte[][] tids; double[] tsnr;
            if (Proto.TryTrace(f, out tg, out isz, out tids, out tsnr)) ok++;
            Proto.ErrorText(f); Proto.IsPush(f);
            Proto.Describe(f, true); Proto.Describe(f, false);
            return ok;
        }

        static void Fuzz(TestLog t)
        {
            var rnd = new Random(20240613);
            byte[] codes = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 13, 14, 15, 16, 17, 18, 24, 28, 29, 0x80, 0x81, 0x82, 0x83, 0x88, 0x8A, 0x8F, 0x90,
                             22, 23, 26, 32, 37, 54, 63, 66, 11, 56, 36, 0x89 };
            int accepted = 0, bad = 0, leaks = 0;
            string firstBad = "";
            for (int n = 0; n < 20000; n++)
            {
                int len = rnd.Next(0, 4) == 0 ? rnd.Next(0, 12) : rnd.Next(0, 181);
                var f = new byte[len];
                rnd.NextBytes(f);
                if (len > 0 && rnd.Next(0, 3) != 0) f[0] = codes[rnd.Next(codes.Length)];
                try
                {
                    accepted += Touch(f);
                    if (len > 1 && f[0] == 24 && rnd.Next(0, 2) == 0) { f[1] = (byte)rnd.Next(0, 3); accepted += Touch(f); }
                    if (len >= 8 && f[0] == 13 && (Proto.Describe(f, false).Data[4] | Proto.Describe(f, false).Data[5] | Proto.Describe(f, false).Data[6] | Proto.Describe(f, false).Data[7]) != 0) leaks++;
                    if (len >= 2 && f[0] == 14 && Proto.Describe(f, false).Data[1] != 0) leaks++;
                    if (len >= 2 && f[0] == 37 && Proto.Describe(f, true).Data[1] != 0) leaks++;
                }
                catch (Exception ex) { bad++; if (firstBad.Length == 0) firstBad = ex.GetType().Name + " len " + len + " code " + (len > 0 ? f[0] : -1); }
            }
            t.Check("Fuzz: 20000 random frames never throw" + (bad > 0 ? " (" + firstBad + ")" : ""), bad == 0);
            t.Check("Fuzz: some random frames were accepted", accepted > 1000);
            t.Check("Fuzz: secrets never survive Describe", leaks == 0);

            int sweepBad = 0;
            for (int code = 0; code < 256; code++)
                for (int len = 0; len <= 200; len += (len < 70 ? 1 : 13))
                {
                    var f = new byte[len];
                    for (int i = 0; i < len; i++) f[i] = (byte)(i == 0 ? code : 0xFF - (i & 7));
                    try { Touch(f); for (int i = 1; i < len; i++) f[i] = 0; Touch(f); }
                    catch (Exception) { sweepBad++; }
                }
            t.Check("Fuzz: every code at every short length never throws", sweepBad == 0);
        }
    }
}
