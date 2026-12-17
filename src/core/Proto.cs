// MeshCore companion protocol: frame builders, strict parsers, redaction and packet names.
// Byte layouts come from meshcore\src\examples\companion_radio\MyMesh.cpp (line numbers in comments)
// and meshcore\src\src\Packet.h / Packet.cpp. All integers little-endian.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MeshDos
{
    /// <summary>A message handed over by SYNC_NEXT (codes 7, 8, 16, 17).</summary>
    public class IncomingMessage
    {
        public bool IsChannel;
        public int ChannelIndex = -1;                   // channel messages only
        public byte[] Prefix = new byte[0];             // 6-byte sender key prefix; empty for channel messages
        public int Hops = -1;                           // -1 = direct
        public byte TxtType;
        public uint Timestamp;
        public double Snr = double.NaN;                 // NaN when the frame has no SNR (old format)
        public string Sender = "";                      // channel messages: the name before the first ": "
        public byte[] Raw;                      // the text exactly as it came, "name: text" in channels
        public string Text = "";
        public byte[] SignerPrefix = new byte[0];       // TxtType 2 only, 4 bytes
    }

    /// <summary>Builders throw ArgumentException for keys or numbers that cannot be sent (a caller bug);
    /// text and names are cut to fit. Parsers and Describe never throw.</summary>
    public static class Proto
    {
        public const int MaxFrame = 176;                // MAX_FRAME_SIZE
        public const int MaxText = 160;
        public const int MaxName = 31;

        // ------------------------------------------------------------ small helpers

        static void Put32(List<byte> o, uint v)
        {
            o.Add((byte)v); o.Add((byte)(v >> 8)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 24));
        }

        static uint U32(byte[] f, int o) { return (uint)(f[o] | (f[o + 1] << 8) | (f[o + 2] << 16) | (f[o + 3] << 24)); }
        static int I32(byte[] f, int o) { return unchecked((int)U32(f, o)); }
        static int U16(byte[] f, int o) { return f[o] | (f[o + 1] << 8); }
        static short I16(byte[] f, int o) { return unchecked((short)U16(f, o)); }
        static int S8(byte b) { return unchecked((sbyte)b); }

        static bool Has(byte[] f, int code, int minLen) { return f != null && f.Length >= minLen && f.Length > 0 && f[0] == code; }

        static byte[] Cmd(byte code, params byte[] rest)
        {
            var r = new byte[1 + rest.Length];
            r[0] = code; Array.Copy(rest, 0, r, 1, rest.Length);
            return r;
        }

        static byte[] KeyFrame(byte code, byte[] key32)
        {
            if (key32 == null || key32.Length != 32) throw new ArgumentException("key must be 32 bytes");
            var r = new byte[33];
            r[0] = code; Array.Copy(key32, 0, r, 1, 32);
            return r;
        }

        /// <summary>UTF-8 of s, cut on a character boundary to at most max bytes. NUL is dropped, other control characters become spaces, lone surrogates are dropped.</summary>
        public static byte[] Utf8Clamp(string s, int max)
        {
            var o = new List<byte>();
            if (s == null) return o.ToArray();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                int cp;
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { cp = char.ConvertToUtf32(c, s[i + 1]); i++; }
                    else continue;
                }
                else if (char.IsLowSurrogate(c)) continue;
                else cp = c;
                if (cp == 0) continue;
                if (cp < 32 || cp == 127) cp = 32;
                int n = cp < 0x80 ? 1 : cp < 0x800 ? 2 : cp < 0x10000 ? 3 : 4;
                if (o.Count + n > max) break;
                if (n == 1) o.Add((byte)cp);
                else if (n == 2) { o.Add((byte)(0xC0 | (cp >> 6))); o.Add((byte)(0x80 | (cp & 63))); }
                else if (n == 3) { o.Add((byte)(0xE0 | (cp >> 12))); o.Add((byte)(0x80 | ((cp >> 6) & 63))); o.Add((byte)(0x80 | (cp & 63))); }
                else { o.Add((byte)(0xF0 | (cp >> 18))); o.Add((byte)(0x80 | ((cp >> 12) & 63))); o.Add((byte)(0x80 | ((cp >> 6) & 63))); o.Add((byte)(0x80 | (cp & 63))); }
            }
            return o.ToArray();
        }

        /// <summary>Decodes UTF-8 leniently: invalid bytes, overlong forms and a sequence cut off at the end are dropped, never replaced.
        /// Stops at the first NUL when stopAtNul, else drops NULs.</summary>
        public static string DecodeUtf8(byte[] b, int off, int len, bool stopAtNul)
        {
            var sb = new StringBuilder();
            if (b == null || off < 0 || len <= 0 || off >= b.Length) return "";
            int end = Math.Min(b.Length, off + len);
            int i = off;
            while (i < end)
            {
                int c = b[i];
                if (c == 0) { if (stopAtNul) break; i++; continue; }
                if (c < 0x80) { sb.Append((char)c); i++; continue; }
                int n; int cp; int lo = 0x80, hi = 0xBF;
                if (c >= 0xC2 && c <= 0xDF) { n = 1; cp = c & 0x1F; }
                else if (c >= 0xE0 && c <= 0xEF) { n = 2; cp = c & 0x0F; if (c == 0xE0) lo = 0xA0; if (c == 0xED) hi = 0x9F; }
                else if (c >= 0xF0 && c <= 0xF4) { n = 3; cp = c & 0x07; if (c == 0xF0) lo = 0x90; if (c == 0xF4) hi = 0x8F; }
                else { i++; continue; }
                if (i + n >= end) { i++; continue; }
                bool ok = true;
                for (int k = 1; k <= n; k++)
                {
                    int cb = b[i + k];
                    int l = k == 1 ? lo : 0x80, h = k == 1 ? hi : 0xBF;
                    if (cb < l || cb > h) { ok = false; break; }
                    cp = (cp << 6) | (cb & 0x3F);
                }
                if (!ok) { i++; continue; }
                sb.Append(char.ConvertFromUtf32(cp));
                i += n + 1;
            }
            return sb.ToString();
        }

        /// <summary>Fixed-size name field: ends at the first NUL, control characters removed.</summary>
        static string FixedName(byte[] f, int off, int size)
        {
            string s = DecodeUtf8(f, off, size, true);
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) if (c >= 32 && c != 127) sb.Append(c);
            return sb.ToString();
        }

        // ------------------------------------------------------------ builders

        /// <summary>CMD_APP_START (MyMesh.cpp 1065): code, 7 reserved bytes, name.</summary>
        public static byte[] AppStart(string appName)
        {
            var o = new List<byte>(); o.Add(1);
            for (int i = 0; i < 7; i++) o.Add(0);
            o.AddRange(Utf8Clamp(appName, MaxName));
            return o.ToArray();
        }

        /// <summary>CMD_DEVICE_QUERY (1045): code, app protocol version 14.</summary>
        public static byte[] DeviceQuery() { return new byte[] { 22, 14 }; }

        public static byte[] GetContacts() { return new byte[] { 4 }; }                                  // 1229
        public static byte[] GetContactByKey(byte[] key32) { return KeyFrame(30, key32); }               // 1362
        public static byte[] GetDeviceTime() { return new byte[] { 5 }; }                                // 1272

        /// <summary>CMD_SET_DEVICE_TIME (1278): the device refuses a time earlier than its own.</summary>
        public static byte[] SetDeviceTime(uint unix)
        {
            var o = new List<byte>(); o.Add(6); Put32(o, unix); return o.ToArray();
        }

        /// <summary>CMD_SEND_TXT_MSG (1121): code, txt type 0, attempt, timestamp, 6-byte key prefix, text.</summary>
        public static byte[] SendText(byte[] prefix6, byte attempt, uint unix, string text)
        {
            if (prefix6 == null || prefix6.Length < 6) throw new ArgumentException("prefix must be 6 bytes");
            var o = new List<byte>();
            o.Add(2); o.Add(0); o.Add(attempt); Put32(o, unix);
            for (int i = 0; i < 6; i++) o.Add(prefix6[i]);
            o.AddRange(Utf8Clamp(text, MaxText));
            return o.ToArray();
        }

        /// <summary>CMD_SEND_CHANNEL_TXT_MSG (1167): code, txt type 0, channel index, timestamp, text.</summary>
        public static byte[] SendChannelText(int index, uint unix, string text)
        {
            if (index < 0 || index > 255) throw new ArgumentException("channel index out of range");
            var o = new List<byte>();
            o.Add(3); o.Add(0); o.Add((byte)index); Put32(o, unix);
            o.AddRange(Utf8Clamp(text, MaxText));
            return o.ToArray();
        }

        public static byte[] SyncNext() { return new byte[] { 10 }; }                                    // 1406

        public static byte[] GetChannel(int index)                                                       // 1743
        {
            if (index < 0 || index > 255) throw new ArgumentException("channel index out of range");
            return new byte[] { 31, (byte)index };
        }

        /// <summary>CMD_SEND_SELF_ADVERT (1288): the flood flag is always sent; firmware floods only when it is 1.</summary>
        public static byte[] SendAdvert(bool flood) { return new byte[] { 7, (byte)(flood ? 1 : 0) }; }

        /// <summary>CMD_SET_ADVERT_NAME (1250): needs at least one byte; the firmware keeps 31.</summary>
        public static byte[] SetName(string name)
        {
            byte[] n = Utf8Clamp(name, MaxName);
            if (n.Length == 0) throw new ArgumentException("name is empty");
            var r = new byte[1 + n.Length];
            r[0] = 8; Array.Copy(n, 0, r, 1, n.Length);
            return r;
        }

        /// <summary>CMD_SET_RADIO_PARAMS (1415): always 12 bytes; the repeat byte is read only when present, otherwise repeat turns off.
        /// Ranges are the firmware's own (1436).</summary>
        public static byte[] SetRadio(uint freqKHz, uint bwHz, int sf, int cr, bool repeat)
        {
            if (freqKHz < 150000 || freqKHz > 2500000 || bwHz < 7000 || bwHz > 500000 || sf < 5 || sf > 12 || cr < 5 || cr > 8)
                throw new ArgumentException("radio setting out of range");
            var o = new List<byte>();
            o.Add(11); Put32(o, freqKHz); Put32(o, bwHz); o.Add((byte)sf); o.Add((byte)cr); o.Add((byte)(repeat ? 1 : 0));
            return o.ToArray();
        }

        /// <summary>CMD_SET_RADIO_TX_POWER (1451): signed dBm, firmware accepts -9 up to the board maximum.</summary>
        public static byte[] SetTxPower(int dbm)
        {
            if (dbm < -9 || dbm > 40) throw new ArgumentException("power out of range");
            return new byte[] { 12, unchecked((byte)(sbyte)dbm) };
        }

        public const int MaxPassword = 15;

        /// <summary>CMD_SEND_LOGIN (MyMesh.cpp 1568): code, key, password (at most 15 bytes, cut on a character boundary). Everything after the key is hidden in the packet log.</summary>
        public static byte[] Login(byte[] key32, string password)
        {
            byte[] pw = Utf8Clamp(password, MaxPassword);
            byte[] k = KeyFrame(26, key32);
            var r = new byte[33 + pw.Length];
            Array.Copy(k, r, 33); Array.Copy(pw, 0, r, 33, pw.Length);
            return r;
        }

        /// <summary>CMD_LOGOUT (1739).</summary>
        public static byte[] Logout(byte[] key32) { return KeyFrame(29, key32); }

        /// <summary>CMD_SET_FLOOD_SCOPE_KEY 54 (1969): [0][key 16] limits the next floods to a region, [0] alone goes back to the default, [1] sends everywhere (code 12+).</summary>
        public static byte[] ScopeKey(byte[] key16)
        {
            if (key16 == null || key16.Length != 16) throw new ArgumentException("region key must be 16 bytes");
            var r = new byte[18]; r[0] = 54; Array.Copy(key16, 0, r, 2, 16); return r;
        }
        public static byte[] ScopeDefault() { return new byte[] { 54, 0 }; }
        public static byte[] ScopeEverywhere() { return new byte[] { 54, 1 }; }

        /// <summary>CMD_SET_DEFAULT_FLOOD_SCOPE 63 (1980): name in 31 bytes, key in 16. The code alone clears it. CMD_GET_DEFAULT_FLOOD_SCOPE 64 (1997).</summary>
        public static byte[] SetDefaultRegion(string name, byte[] key16)
        {
            byte[] n = Encoding.ASCII.GetBytes(name ?? "");
            if (n.Length < 1 || n.Length > 30 || key16 == null || key16.Length != 16) throw new ArgumentException("bad region");
            var r = new byte[48]; r[0] = 63; Array.Copy(n, 0, r, 1, n.Length); Array.Copy(key16, 0, r, 32, 16); return r;
        }
        public static byte[] ClearDefaultRegion() { return new byte[] { 63 }; }
        public static byte[] GetDefaultRegion() { return new byte[] { 64 }; }

        /// <summary>RESP_CODE_DEFAULT_FLOOD_SCOPE 28: the code alone (none), or name 31 and key 16. The key is never read. name null = none.</summary>
        public static bool TryDefaultRegion(byte[] f, out string name)
        {
            name = null;
            if (!Has(f, 28, 1)) return false;
            if (f.Length < 32) return true;
            string n = FixedName(f, 1, 31);
            if (!string.IsNullOrEmpty(n)) name = n.StartsWith("#", StringComparison.Ordinal) ? n.Substring(1) : n;
            return true;
        }

        /// <summary>CMD_SET_CHANNEL 32 (1760): slot, name in 32 bytes, 16-byte secret. An empty name with a zero secret frees the slot.</summary>
        public static byte[] SetChannel(int index, string name, byte[] secret16)
        {
            if (index < 0 || index > 255 || secret16 == null || secret16.Length != 16) throw new ArgumentException("bad channel");
            byte[] n = Utf8Clamp(name ?? "", 31);
            var r = new byte[50]; r[0] = 32; r[1] = (byte)index; Array.Copy(n, 0, r, 2, n.Length); Array.Copy(secret16, 0, r, 34, 16); return r;
        }

        /// <summary>CMD_SET_ADVERT_LATLON 14 (1257): degrees in millionths, signed. 0,0 means no location.</summary>
        public static byte[] SetLocation(int latE6, int lonE6)
        {
            var o = new List<byte>(); o.Add(14); Put32(o, unchecked((uint)latE6)); Put32(o, unchecked((uint)lonE6)); return o.ToArray();
        }

        /// <summary>CMD_SET_OTHER_PARAMS 38 (1479): manual add, telemetry modes, location sharing (0 no, 1 yes), extra receipts.</summary>
        public static byte[] SetOtherParams(byte manualAdd, byte telemetry, byte locPolicy, byte multiAcks) { return new byte[] { 38, manualAdd, telemetry, locPolicy, multiAcks }; }

        /// <summary>CMD_GET_CUSTOM_VARS 40 (1844), answered with 21 and "name:value,name:value".</summary>
        public static byte[] GetCustomVars() { return new byte[] { 40 }; }
        public static bool TryCustomVar(byte[] f, string name, out string value)
        {
            value = null;
            if (!Has(f, 21, 1)) return false;
            foreach (string part in DecodeUtf8(f, 1, f.Length - 1, true).Split(','))
            {
                int k = part.IndexOf(':');
                if (k > 0 && part.Substring(0, k) == name) { value = part.Substring(k + 1).Trim(); return true; }
            }
            return false;
        }

        /// <summary>CMD_ADD_UPDATE_CONTACT (1319): code, key, type, flags 0, path length 0xFF, 64 path bytes, 32 name bytes, last advert 0, latitude 0, longitude 0. 144 bytes: without a place the firmware keeps whatever was in its memory.</summary>
        public static byte[] AddContact(byte[] key32, ContactType type, string name)
        {
            byte[] k = KeyFrame(9, key32);
            byte[] n = Utf8Clamp(name, MaxName);
            var r = new byte[144];
            Array.Copy(k, r, 33);
            r[33] = (byte)type; r[34] = 0; r[35] = 0xFF;
            Array.Copy(n, 0, r, 100, n.Length);
            return r;
        }

        /// <summary>PUSH_CODE_LOGIN_SUCCESS 0x85 and PUSH_CODE_LOGIN_FAIL 0x86 (MyMesh.cpp 677): code, admin flag (reserved on failure), 6-byte key prefix, more on success.</summary>
        public static bool TryLoginPush(byte[] f, out bool ok, out bool admin, out byte[] prefix6)
        {
            ok = false; admin = false; prefix6 = null;
            if (f == null || f.Length < 8 || (f[0] != 0x85 && f[0] != 0x86)) return false;
            ok = f[0] == 0x85; admin = ok && f[1] != 0;
            prefix6 = new byte[6]; Array.Copy(f, 2, prefix6, 0, 6);
            return true;
        }

        public static byte[] ResetPath(byte[] key32) { return KeyFrame(13, key32); }                     // 1308
        public static byte[] RemoveContact(byte[] key32) { return KeyFrame(15, key32); }                 // 1340

        /// <summary>CMD_REBOOT (1503): the firmware wants the word "reboot" after the code.</summary>
        public static byte[] Reboot() { return new byte[] { 19, (byte)'r', (byte)'e', (byte)'b', (byte)'o', (byte)'o', (byte)'t' }; }

        public static byte[] GetBattery() { return new byte[] { 20 }; }                                  // 1508

        /// <summary>CMD_GET_STATS (1905): 0 core, 1 radio, 2 packets.</summary>
        public static byte[] GetStats(int type)
        {
            if (type < 0 || type > 2) throw new ArgumentException("unknown stats type");
            return new byte[] { 56, (byte)type };
        }

        /// <summary>CMD_RUN_CLI_COMMAND (1107). Only the buzzer commands exist: other CLI replies can contain the PIN.</summary>
        public static byte[] CliGetBuzzer() { return CliText("get buzzer"); }
        public static byte[] CliSetBuzzer(bool on) { return CliText(on ? "set buzzer on" : "set buzzer off"); }
        static byte[] CliText(string s)
        {
            byte[] t = Encoding.ASCII.GetBytes(s);
            var r = new byte[1 + t.Length];
            r[0] = 66; Array.Copy(t, 0, r, 1, t.Length);
            return r;
        }

        /// <summary>CMD_SEND_TRACE_PATH (MyMesh.cpp 1804): code 36, tag u32, auth code u32 (always 0 here), flags (low 2 bits = id size exponent), the ids.
        /// Each id is 1 &lt;&lt; sizeExp bytes. The reply (12 + ids + one SNR per id + 1 bytes) has to fit in one frame, so the list is limited to 63 ids.</summary>
        public static byte[] TraceRoute(uint tag, int sizeExp, byte[] ids)
        {
            if (sizeExp < 0 || sizeExp > 3) throw new ArgumentException("id size out of range");
            if (ids == null || ids.Length == 0) throw new ArgumentException("no ids");
            int size = 1 << sizeExp;
            if (ids.Length % size != 0) throw new ArgumentException("ids do not fill whole entries");
            int n = ids.Length / size;
            if (n > 63 || 13 + n * (size + 1) > MaxFrame) throw new ArgumentException("route too long");
            var o = new List<byte>(10 + ids.Length);
            o.Add(36); Put32(o, tag); Put32(o, 0); o.Add((byte)sizeExp);
            o.AddRange(ids);
            return o.ToArray();
        }

        // ------------------------------------------------------------ parsers

        /// <summary>PUSH_CODE_TRACE_DATA 0x89 (MyMesh.cpp 842): [0x89][0][idBytes][flags][tag][auth][ids][one SNR x4 per id][final SNR x4].
        /// Exactly that long, at least one id, whole entries only. snr has ids + 1 values.</summary>
        public static bool TryTrace(byte[] f, out uint tag, out int idSize, out byte[][] ids, out double[] snr)
        {
            tag = 0; idSize = 0; ids = null; snr = null;
            if (f == null || f.Length < 14 || f.Length > MaxFrame || f[0] != 0x89) return false;
            int bytes = f[2], exp = f[3] & 3, size = 1 << exp;
            if (bytes == 0 || bytes % size != 0) return false;
            int n = bytes / size;
            if (f.Length != 12 + bytes + n + 1) return false;
            var list = new byte[n][];
            for (int i = 0; i < n; i++)
            {
                list[i] = new byte[size];
                Array.Copy(f, 12 + i * size, list[i], 0, size);
            }
            var s = new double[n + 1];
            for (int i = 0; i <= n; i++) s[i] = S8(f[12 + bytes + i]) / 4.0;
            tag = U32(f, 4); idSize = size; ids = list; snr = s;
            return true;
        }

        /// <summary>RESP_CODE_SELF_INFO (1065-1100): 58 fixed bytes, then the name to the end of the frame.</summary>
        public static bool TrySelfInfo(byte[] f, out SelfInfo v)
        {
            v = null;
            if (!Has(f, 5, 58)) return false;
            var s = new SelfInfo();
            s.AdvType = f[1]; s.TxPower = S8(f[2]); s.MaxTxPower = S8(f[3]);
            s.PublicKey = new byte[32]; Array.Copy(f, 4, s.PublicKey, 0, 32);
            s.LatE6 = I32(f, 36); s.LonE6 = I32(f, 40);
            s.MultiAcks = f[44]; s.AdvertLocPolicy = f[45]; s.TelemetryModes = f[46]; s.ManualAdd = f[47];
            s.FreqKHz = U32(f, 48); s.BwHz = U32(f, 52); s.Sf = f[56]; s.Cr = f[57];
            s.Name = FixedName(f, 58, f.Length - 58);
            v = s; return true;
        }

        /// <summary>RESP_CODE_DEVICE_INFO (1045-1063): 80 bytes, plus repeat at 80 and path hash mode at 81 on newer firmware. Bytes 4-7 (PIN) are never read.</summary>
        public static bool TryDeviceInfo(byte[] f, out DeviceInfo v)
        {
            v = null;
            if (!Has(f, 13, 80)) return false;
            var d = new DeviceInfo();
            d.FirmwareCode = f[1]; d.MaxContacts = f[2] * 2; d.MaxChannels = f[3];
            d.BuildDate = FixedName(f, 8, 12); d.Model = FixedName(f, 20, 40); d.Version = FixedName(f, 60, 20);
            if (f.Length >= 81) { d.RepeatKnown = true; d.Repeat = f[80] != 0; }
            if (f.Length >= 82) d.PathHashMode = f[81];
            v = d; return true;
        }

        /// <summary>Same as Packet::isValidPathLen (Packet.cpp 13).</summary>
        static bool ValidPathLen(byte pl)
        {
            int count = pl & 63, size = (pl >> 6) + 1;
            if (size == 4) return false;
            return count * size <= 64;
        }

        /// <summary>RESP_CODE_CONTACT 3 and PUSH_CODE_NEW_ADVERT 0x8A share writeContactRespFrame (MyMesh.cpp 171): 148 bytes.</summary>
        public static bool TryContact(byte[] f, out Contact v)
        {
            v = null;
            if (f == null || f.Length < 148 || (f[0] != 3 && f[0] != 0x8A)) return false;
            byte pl = f[35];
            if (pl != 0xFF && !ValidPathLen(pl)) return false;
            var c = new Contact();
            c.PublicKey = new byte[32]; Array.Copy(f, 1, c.PublicKey, 0, 32);
            c.Type = f[33] <= 4 ? (ContactType)f[33] : ContactType.None;
            c.Flags = f[34]; c.PathLen = pl;
            int pn = pl == 0xFF ? 0 : (pl & 63) * ((pl >> 6) + 1);
            c.Path = new byte[pn]; Array.Copy(f, 36, c.Path, 0, pn);
            c.Name = FixedName(f, 100, 32);
            c.LastAdvert = U32(f, 132); c.LatE6 = I32(f, 136); c.LonE6 = I32(f, 140); c.LastMod = U32(f, 144);
            c.OnDevice = f[0] == 3;
            v = c; return true;
        }

        /// <summary>RESP_CODE_CONTACTS_START (1229): total contact count, not the filtered count.</summary>
        public static bool TryContactsStart(byte[] f, out uint total)
        {
            total = 0;
            if (!Has(f, 2, 5)) return false;
            total = U32(f, 1); return true;
        }

        /// <summary>RESP_CODE_END_OF_CONTACTS (MyMesh.cpp 2583): most recent lastmod.</summary>
        public static bool TryContactsEnd(byte[] f, out uint lastMod)
        {
            lastMod = 0;
            if (!Has(f, 4, 5)) return false;
            lastMod = U32(f, 1); return true;
        }

        /// <summary>RESP_CODE_CHANNEL_INFO (1743): index, 32-byte name, 16-byte secret (bytes 34-49, never read).</summary>
        public static bool TryChannel(byte[] f, out Channel v)
        {
            v = null;
            if (!Has(f, 18, 50)) return false;
            var c = new Channel(); c.Index = f[1]; c.Name = FixedName(f, 2, 32);
            v = c; return true;
        }

        /// <summary>RESP_CODE_CURR_TIME (1272).</summary>
        public static bool TryTime(byte[] f, out uint unix)
        {
            unix = 0;
            if (!Has(f, 9, 5)) return false;
            unix = U32(f, 1); return true;
        }

        /// <summary>RESP_CODE_BATT_AND_STORAGE (1508): millivolts u16, used kB u32, total kB u32. A frame with only the voltage is accepted (older firmware).</summary>
        public static bool TryBattery(byte[] f, out BatteryInfo v)
        {
            v = null;
            if (!Has(f, 12, 3)) return false;
            var b = new BatteryInfo(); b.MilliVolts = U16(f, 1);
            if (f.Length >= 11) { b.UsedKb = U32(f, 3); b.TotalKb = U32(f, 7); }
            v = b; return true;
        }

        /// <summary>RESP_CODE_STATS (1905): core 11 bytes, radio 14 bytes, packets 30 bytes. Leaves "into" untouched on failure.</summary>
        public static bool TryStats(byte[] f, StatsInfo into)
        {
            if (into == null || !Has(f, 24, 2)) return false;
            int type = f[1];
            if (type == 0)
            {
                if (f.Length < 11) return false;
                into.BatteryMv = U16(f, 2); into.UptimeSecs = U32(f, 4); into.ErrFlags = U16(f, 8); into.QueueLen = f[10];
                into.HasCore = true;
            }
            else if (type == 1)
            {
                if (f.Length < 14) return false;
                into.NoiseFloor = I16(f, 2); into.LastRssi = S8(f[4]); into.LastSnr = S8(f[5]) / 4.0;
                into.TxAirSecs = U32(f, 6); into.RxAirSecs = U32(f, 10);
                into.HasRadio = true;
            }
            else if (type == 2)
            {
                if (f.Length < 30) return false;
                into.Recv = U32(f, 2); into.Sent = U32(f, 6); into.SentFlood = U32(f, 10); into.SentDirect = U32(f, 14);
                into.RecvFlood = U32(f, 18); into.RecvDirect = U32(f, 22); into.RecvErrors = U32(f, 26);
                into.HasPackets = true;
            }
            else return false;
            into.Updated = DateTime.Now;
            return true;
        }

        /// <summary>RESP_CODE_SENT (1121): flood flag, expected ack u32, estimated timeout ms u32.</summary>
        public static bool TrySent(byte[] f, out bool flood, out uint ack, out uint timeoutMs)
        {
            flood = false; ack = 0; timeoutMs = 0;
            if (!Has(f, 6, 10)) return false;
            flood = f[1] != 0; ack = U32(f, 2); timeoutMs = U32(f, 6); return true;
        }

        /// <summary>PUSH_CODE_SEND_CONFIRMED (MyMesh.cpp 413): ack u32, round trip ms u32.</summary>
        public static bool TryConfirmed(byte[] f, out uint ack, out uint tripMs)
        {
            ack = 0; tripMs = 0;
            if (!Has(f, 0x82, 9)) return false;
            ack = U32(f, 1); tripMs = U32(f, 5); return true;
        }

        /// <summary>RESP_CODE_CLI_REPLY (1107): text to the end of the frame.</summary>
        public static bool TryCliReply(byte[] f, out string text)
        {
            text = "";
            if (!Has(f, 29, 1)) return false;
            text = DecodeUtf8(f, 1, f.Length - 1, true); return true;
        }

        /// <summary>PUSH_CODE_ADVERT 0x80 (364), PATH_UPDATED 0x81 (397), CONTACT_DELETED 0x8F (344): code + 32-byte key.</summary>
        public static bool TryKeyPush(byte[] f, out byte[] key32)
        {
            key32 = null;
            if (f == null || f.Length < 33 || (f[0] != 0x80 && f[0] != 0x81 && f[0] != 0x8F)) return false;
            key32 = new byte[32]; Array.Copy(f, 1, key32, 0, 32); return true;
        }

        /// <summary>queueMessage (MyMesh.cpp 427) and onChannelMessageRecv (545).
        /// V3 (16, 17): code, snr, 0, 0, then the old layout. Old (7, 8): contact = key6, path, type, time, [signer4], text;
        /// channel = index, path, type, time, text.</summary>
        public static bool TryMessage(byte[] f, out IncomingMessage v)
        {
            v = null;
            if (f == null || f.Length < 1) return false;
            int code = f[0];
            if (code != 7 && code != 8 && code != 16 && code != 17) return false;
            bool v3 = code >= 16, chan = code == 8 || code == 17;
            int o = v3 ? 4 : 1;
            int fixedLen = o + (chan ? 1 : 6) + 1 + 1 + 4;
            if (f.Length < fixedLen) return false;
            var m = new IncomingMessage();
            m.IsChannel = chan;
            if (v3) m.Snr = S8(f[1]) / 4.0;
            if (chan) { m.ChannelIndex = f[o]; o += 1; }
            else { m.Prefix = new byte[6]; Array.Copy(f, o, m.Prefix, 0, 6); o += 6; }
            byte pl = f[o++];
            m.Hops = pl == 0xFF ? -1 : (pl & 63);
            m.TxtType = f[o++];
            m.Timestamp = U32(f, o); o += 4;
            if (!chan && m.TxtType == 2)
            {
                if (f.Length < o + 4) return false;
                m.SignerPrefix = new byte[4]; Array.Copy(f, o, m.SignerPrefix, 0, 4); o += 4;
            }
            string text = DecodeUtf8(f, o, f.Length - o, true);
            int end = o; while (end < f.Length && f[end] != 0) end++;
            m.Raw = new byte[end - o]; Array.Copy(f, o, m.Raw, 0, m.Raw.Length);
            if (chan)
            {
                int k = text.IndexOf(": ", StringComparison.Ordinal);
                if (k > 0) { m.Sender = text.Substring(0, k); m.Text = text.Substring(k + 2); }
                else if (k == 0) { m.Sender = ""; m.Text = text.Substring(2); }
                else { m.Sender = ""; m.Text = text; }
            }
            else m.Text = text;
            v = m; return true;
        }

        /// <summary>Plain-language text for RESP_CODE_ERR (writeErrFrame, 158; codes 135-140) and RESP_CODE_DISABLED 15. Empty for other frames.</summary>
        public static string ErrorText(byte[] f)
        {
            if (f == null || f.Length < 1) return "";
            if (f[0] == 15) return "The radio has that feature turned off.";
            if (f[0] != 1) return "";
            if (f.Length < 2) return "The radio reported a problem.";
            switch (f[1])
            {
                case 1: return "The radio does not understand that request.";
                case 2: return "The radio could not find that contact or channel.";
                case 3: return "The radio is full or busy. Try again in a moment.";
                case 4: return "The radio is busy with something else. Try again in a moment.";
                case 5: return "The radio could not save that.";
                case 6: return "The radio did not accept that value.";
            }
            return "The radio reported a problem.";
        }

        public static bool IsPush(byte[] f) { return f != null && f.Length > 0 && f[0] >= 0x80; }

        // ------------------------------------------------------------ names

        static string CommandName(int c)
        {
            switch (c)
            {
                case 1: return "Start session"; case 2: return "Send message"; case 3: return "Send channel message";
                case 4: return "Get contacts"; case 5: return "Get clock"; case 6: return "Set clock";
                case 7: return "Send advert"; case 8: return "Set name"; case 9: return "Update contact";
                case 10: return "Next message"; case 11: return "Set radio"; case 12: return "Set power";
                case 13: return "Reset path"; case 14: return "Set location"; case 15: return "Remove contact";
                case 16: return "Share contact"; case 17: return "Export contact"; case 18: return "Import contact";
                case 19: return "Reboot"; case 20: return "Get battery"; case 21: return "Set tuning";
                case 22: return "Device query"; case 23: return "Export key"; case 24: return "Import key";
                case 25: return "Send raw data"; case 26: return "Log in"; case 27: return "Status request";
                case 28: return "Has connection"; case 29: return "Log out"; case 30: return "Get contact";
                case 31: return "Get channel"; case 32: return "Set channel"; case 33: return "Sign start";
                case 34: return "Sign data"; case 35: return "Sign finish"; case 36: return "Trace path";
                case 37: return "Set PIN"; case 38: return "Set options"; case 39: return "Telemetry request";
                case 40: return "Get custom vars"; case 41: return "Set custom var"; case 42: return "Get advert path";
                case 43: return "Get tuning"; case 50: return "Binary request"; case 51: return "Factory reset";
                case 52: return "Path discovery"; case 54: return "Set flood scope"; case 55: return "Send control data";
                case 56: return "Get stats"; case 57: return "Anonymous request"; case 58: return "Set auto-add";
                case 59: return "Get auto-add"; case 60: return "Get repeat bands"; case 61: return "Set path hash mode";
                case 62: return "Send channel data"; case 63: return "Set default scope"; case 64: return "Get default scope";
                case 65: return "Send raw packet"; case 66: return "CLI command";
            }
            return "Command " + c;
        }

        static string ReplyName(int c)
        {
            switch (c)
            {
                case 0: return "OK"; case 1: return "Error"; case 2: return "Contacts start"; case 3: return "Contact";
                case 4: return "Contacts end"; case 5: return "Self info"; case 6: return "Sent"; case 7: return "Message";
                case 8: return "Channel message"; case 9: return "Clock"; case 10: return "No more messages";
                case 11: return "Exported contact"; case 12: return "Battery"; case 13: return "Device info";
                case 14: return "Private key"; case 15: return "Disabled"; case 16: return "Message";
                case 17: return "Channel message"; case 18: return "Channel info"; case 19: return "Sign start";
                case 20: return "Signature"; case 21: return "Custom vars"; case 22: return "Advert path";
                case 23: return "Tuning"; case 24: return "Stats"; case 25: return "Auto-add config";
                case 26: return "Repeat bands"; case 27: return "Channel data"; case 28: return "Default scope";
                case 29: return "CLI reply";
                case 0x80: return "Advert heard"; case 0x81: return "Path changed"; case 0x82: return "Delivered";
                case 0x83: return "Message waiting"; case 0x84: return "Raw data"; case 0x85: return "Login OK";
                case 0x86: return "Login failed"; case 0x87: return "Status reply"; case 0x88: return "Radio packet";
                case 0x89: return "Trace result"; case 0x8A: return "New advert"; case 0x8B: return "Telemetry";
                case 0x8C: return "Binary reply"; case 0x8D: return "Path discovery"; case 0x8E: return "Control data";
                case 0x8F: return "Contact removed"; case 0x90: return "Contacts full";
            }
            return c >= 0x80 ? "Push 0x" + c.ToString("X2") : "Reply " + c;
        }

        static string PayloadName(int t)
        {
            switch (t)
            {
                case 0: return "REQ"; case 1: return "RESPONSE"; case 2: return "TEXT"; case 3: return "ACK";
                case 4: return "ADVERT"; case 5: return "GROUP"; case 6: return "GROUP DATA"; case 7: return "ANON REQ";
                case 8: return "PATH"; case 9: return "TRACE"; case 10: return "MULTIPART"; case 11: return "CONTROL";
                case 15: return "RAW";
            }
            return "TYPE " + t;
        }

        static string Snr1(double snr) { return snr.ToString("0.0", CultureInfo.InvariantCulture); }

        static string Clip(string s, int n) { return s.Length <= n ? s : s.Substring(0, n); }

        // ------------------------------------------------------------ Describe

        static bool CliSecretText(byte[] f)
        {
            string t = DecodeUtf8(f, 1, f.Length - 1, false).ToLowerInvariant();
            return t.Contains("pin") || t.Contains("pwd") || t.Contains("password");
        }

        /// <summary>First byte index to zero, or -1. Ranges: DESIGN.md "Redaction".</summary>
        static int RedactFrom(bool tx, byte[] f, out int to)
        {
            to = int.MaxValue;
            int c = f[0];
            if (!tx)
            {
                switch (c)
                {
                    case 13: to = 7; return 4;                  // BLE PIN
                    case 18: to = 49; return 34;                // channel secret
                    case 28: to = 47; return 32;                // region key
                    case 14: return 1;                          // private key
                    case 29: return CliSecretText(f) ? 1 : -1;
                    case 0x89:                                  // auth code of a trace; zero in our own traces
                        if (f.Length >= 12 && (f[8] | f[9] | f[10] | f[11]) != 0) { to = 11; return 8; }
                        return -1;
                }
                return -1;
            }
            switch (c)
            {
                case 23: return 1;
                case 24: return 1;                              // private key
                case 26: return 33;                             // password after the key
                case 32: return 34;                             // channel secret after the name
                case 36:                                        // auth code of a trace; zero in our own traces
                    if (f.Length >= 9 && (f[5] | f[6] | f[7] | f[8]) != 0) { to = 8; return 5; }
                    return -1;
                case 37: return 1;                              // PIN
                case 54: return 2;                              // region key
                case 63: return 32;                             // region key after the name
                case 66: return CliSecretText(f) ? 1 : -1;
            }
            return -1;
        }

        /// <summary>A redacted copy with name and one-line summary. Never throws; the summary never contains hidden values.</summary>
        public static PacketEntry Describe(byte[] frame, bool tx)
        {
            var e = new PacketEntry();
            e.Time = DateTime.Now; e.Tx = tx;
            if (frame == null || frame.Length == 0)
            {
                e.Data = new byte[0]; e.Name = "Empty frame"; e.Summary = "No data";
                return e;
            }
            e.Code = frame[0];
            e.Data = (byte[])frame.Clone();
            e.Name = tx ? CommandName(frame[0]) : ReplyName(frame[0]);
            bool secret = false;
            try
            {
                int to;
                int from = RedactFrom(tx, frame, out to);
                if (from >= 0)
                {
                    secret = true; e.Redacted = true;
                    for (int i = from; i < e.Data.Length && i <= to; i++) e.Data[i] = 0;
                }
                e.Summary = Clip(Summarize(frame, tx, secret), 60);
            }
            catch (Exception)
            {
                e.Summary = frame.Length + " bytes";
            }
            return e;
        }

        static string Bytes(byte[] f) { return Util.Plural(f.Length, "byte", "bytes"); }

        static string Summarize(byte[] f, bool tx, bool secret)
        {
            int c = f[0];
            if (tx) return SummarizeTx(f, c, secret);
            return SummarizeRx(f, c, secret);
        }

        static string SummarizeTx(byte[] f, int c, bool secret)
        {
            switch (c)
            {
                case 1: return "Hello from " + Clip(DecodeUtf8(f, 8, f.Length - 8, true), 31);
                case 2:
                    if (f.Length < 14) return "Incomplete";
                    return "To " + Util.Hex(f, 7, 6) + "  try " + (f[2] + 1) + "  " + (f.Length - 13) + " bytes of text";
                case 3:
                    if (f.Length < 7) return "Incomplete";
                    return "To channel " + f[2] + "  " + (f.Length - 7) + " bytes of text";
                case 6:
                    return f.Length >= 5 ? "Time " + U32(f, 1) : "Incomplete";
                case 7: return f.Length >= 2 && f[1] == 1 ? "Flood advert" : "Nearby advert only";
                case 8: return "Name " + Clip(DecodeUtf8(f, 1, f.Length - 1, true), 31);
                case 11:
                    if (f.Length < 11) return "Incomplete";
                    return Util.MHz(U32(f, 1)) + " MHz  BW " + Util.KHz(U32(f, 5)) + "  SF" + f[9] + "  CR" + f[10] +
                        (f.Length >= 12 ? (f[11] != 0 ? "  repeat on" : "  repeat off") : "  repeat off");
                case 12: return f.Length >= 2 ? "Power " + S8(f[1]) + " dBm" : "Incomplete";
                case 9:
                    if (f.Length < 136) return "Incomplete";
                    return "Add " + Clip(DecodeUtf8(f, 100, 32, true), 31) + " (" + (f[33] <= 4 ? ((ContactType)f[33]).ToString() : "?") + ") to the radio";
                case 13: case 15: case 30:
                    return f.Length >= 33 ? "Contact " + Util.Hex(f, 1, 6) : "Incomplete";
                case 22: return f.Length >= 2 ? "Protocol version " + f[1] : "Incomplete";
                case 23: return "Not available here";
                case 24: return "Hidden";
                case 26: return f.Length >= 33 ? "Log in to " + Util.Hex(f, 1, 6) + " (password hidden)" : "Incomplete";
                case 29: return f.Length >= 33 ? "Log out of " + Util.Hex(f, 1, 6) : "Incomplete";
                case 31: return f.Length >= 2 ? "Channel " + f[1] : "Incomplete";
                case 32: return f.Length >= 2 ? "Channel " + f[1] + " (secret hidden)" : "Hidden";
                case 37: return "Hidden";
                case 54: return "Hidden";
                case 56:
                    if (f.Length < 2) return "Incomplete";
                    return f[1] == 0 ? "Core" : f[1] == 1 ? "Radio" : f[1] == 2 ? "Packet counts" : "Type " + f[1];
                case 36:
                    {
                        if (f.Length < 11) return "Incomplete";
                        int size = 1 << (f[9] & 3);
                        return "Trace through " + Util.Plural((f.Length - 10) / size, "node", "nodes") + (secret ? " (code hidden)" : "");
                    }
                case 63: return "Region (key hidden)";
                case 66:
                    if (secret) return "Hidden";
                    string t = DecodeUtf8(f, 1, f.Length - 1, true);
                    if (t == "get buzzer" || t == "set buzzer on" || t == "set buzzer off") return t;
                    return "Text command";
            }
            return Bytes(f);
        }

        static string SummarizeRx(byte[] f, int c, bool secret)
        {
            switch (c)
            {
                case 0: return "Done";
                case 1: case 15: { string s = ErrorText(f); return s.Length > 0 ? s : "Problem"; }
                case 2: { uint n; return TryContactsStart(f, out n) ? Util.Plural((int)Math.Min(n, int.MaxValue), "contact", "contacts") : "Incomplete"; }
                case 3: case 0x8A:
                    {
                        Contact k;
                        if (!TryContact(f, out k)) return "Incomplete";
                        return k.Name + " (" + k.Type + ")  " + (k.Hops < 0 ? "no route" : Util.Plural(k.Hops, "hop", "hops"));
                    }
                case 4: return "End of contacts";
                case 5:
                    {
                        SelfInfo s;
                        if (!TrySelfInfo(f, out s)) return "Incomplete";
                        return s.Name + "  " + Util.MHz(s.FreqKHz) + " MHz  SF" + s.Sf + " CR" + s.Cr;
                    }
                case 6:
                    {
                        bool fl; uint ack, to;
                        if (!TrySent(f, out fl, out ack, out to)) return "Incomplete";
                        return (fl ? "Flood" : "Direct") + "  waits up to " + (to / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " s";
                    }
                case 7: case 8: case 16: case 17:
                    {
                        IncomingMessage m;
                        if (!TryMessage(f, out m)) return "Incomplete";
                        string from = m.IsChannel ? "Channel " + m.ChannelIndex : "From " + Util.Hex(m.Prefix, 0, 6);
                        string hops = m.Hops < 0 ? "direct" : Util.Plural(m.Hops, "hop", "hops");
                        string snr = double.IsNaN(m.Snr) ? "" : "  SNR " + Snr1(m.Snr);
                        return from + "  " + hops + snr + "  " + Bytes(f);
                    }
                case 9: { uint t; return TryTime(f, out t) ? "Time " + t : "Incomplete"; }
                case 10: return "Inbox is empty";
                case 12:
                    {
                        BatteryInfo b;
                        if (!TryBattery(f, out b)) return "Incomplete";
                        return (b.MilliVolts / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " V  " + Util.BatteryPercent(b.MilliVolts) + "%";
                    }
                case 13:
                    {
                        DeviceInfo d;
                        if (!TryDeviceInfo(f, out d)) return "Incomplete";
                        return Clip(d.Model, 24) + "  " + d.Version + "  (PIN hidden)";
                    }
                case 14: return "Hidden";
                case 18:
                    {
                        Channel ch;
                        if (!TryChannel(f, out ch)) return "Incomplete";
                        return "Channel " + ch.Index + (ch.Name.Length > 0 ? " " + ch.Name : " (empty)") + "  (secret hidden)";
                    }
                case 24:
                    {
                        if (f.Length < 2) return "Incomplete";
                        var st = new StatsInfo();
                        if (!TryStats(f, st)) return "Incomplete";
                        if (st.HasCore) return "Core  up " + st.UptimeSecs + " s  queue " + st.QueueLen;
                        if (st.HasRadio) return "Radio  noise " + st.NoiseFloor + "  RSSI " + st.LastRssi + "  SNR " + Snr1(st.LastSnr);
                        return "Packets  in " + st.Recv + "  out " + st.Sent;
                    }
                case 28: return secret ? "Region (key hidden)" : "No default region";
                case 29:
                    {
                        if (secret) return "Hidden";
                        string t;
                        return TryCliReply(f, out t) ? Clip(t, 50) : "Incomplete";
                    }
                case 0x80: case 0x81: case 0x8F:
                    return f.Length >= 33 ? "Contact " + Util.Hex(f, 1, 6) : "Incomplete";
                case 0x82:
                    {
                        uint ack, trip;
                        if (!TryConfirmed(f, out ack, out trip)) return "Incomplete";
                        return "Ack " + ack.ToString("X8") + "  " + trip + " ms";
                    }
                case 0x83: return "Mail is waiting";
                case 0x88: return RadioPacket(f);
                case 0x89:
                    {
                        uint tag; int sz; byte[][] ids; double[] snr;
                        if (!TryTrace(f, out tag, out sz, out ids, out snr)) return "Incomplete";
                        return "Trace back from " + Util.Plural(ids.Length, "node", "nodes") + "  last SNR " + Snr1(snr[snr.Length - 1]) + (secret ? "  (code hidden)" : "");
                    }
                case 0x85: case 0x86:
                    {
                        bool ok, adm; byte[] pf;
                        if (!TryLoginPush(f, out ok, out adm, out pf)) return "Incomplete";
                        return (ok ? (adm ? "Logged in as admin to " : "Logged in to ") : "Login refused by ") + Util.Hex(pf, 0, 6);
                    }
                case 0x90: return "The radio cannot store more contacts";
            }
            return Bytes(f);
        }

        /// <summary>PUSH_CODE_LOG_RX_DATA (MyMesh.cpp 295): snr*4, rssi, then the raw packet: header, [4 transport bytes], path_len, path, payload (Packet.cpp writeTo).</summary>
        static string RadioPacket(byte[] f)
        {
            if (f.Length < 4) return "Incomplete";
            double snr = S8(f[1]) / 4.0;
            int rssi = S8(f[2]);
            int raw = f.Length - 3;
            int h = f[3];
            int route = h & 3, type = (h >> 2) & 15;
            bool transport = route == 0 || route == 3;
            bool direct = route >= 2;
            int pi = 4 + (transport ? 4 : 0);
            string hops;
            if (f.Length <= pi) hops = "?";
            else
            {
                byte pl = f[pi];
                hops = ValidPathLen(pl) ? Util.Plural(pl & 63, "hop", "hops") : "bad path";
            }
            return PayloadName(type) + (direct ? " direct " : " flood ") + hops + "  SNR " + Snr1(snr) + "  RSSI " + rssi + "  " + Util.Plural(raw, "byte", "bytes");
        }
    }
}
