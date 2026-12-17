// Settings (data\meshdos.ini) and chat history (data\history\<own key>\<name>.log).
// Nothing here reads or writes secrets or packets. A null Dir means "touch nothing".
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace MeshDos
{
    /// <summary>One conversation read back from its history file.</summary>
    public sealed class HistoryConversation
    {
        public string Id;
        public string Title = "";
        public readonly List<ChatMessage> Messages = new List<ChatMessage>();
    }

    public sealed class Store
    {
        const int KeepPerConversation = 500;
        const long MaxReadBytes = 8L * 1024 * 1024;
        static readonly long MinMsgId = new DateTime(2000, 1, 1).Ticks;      // message ids are local times; anything outside is a damaged line
        static readonly long MaxMsgId = new DateTime(2100, 1, 1).Ticks;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        static readonly string[] Savers = { "none", "stars", "rain", "pipes", "mesh" };

        readonly string dir;
        int writable = -1;
        string pendingError;

        public Store(string dataDir)
        {
            string d = string.IsNullOrEmpty(dataDir) ? null : dataDir;
            if (d != null)
            {
                try { d = Path.GetFullPath(d); } catch (Exception) { d = null; }
            }
            dir = d;
        }

        /// <summary>Data folder, or null when nothing may be read or written.</summary>
        public string Dir { get { return dir; } }

        /// <summary>True when the folder exists (or can be made) and accepts new files. Checked once.</summary>
        public bool Writable
        {
            get
            {
                if (dir == null) return false;
                if (writable < 0) writable = Probe() ? 1 : 0;
                return writable == 1;
            }
        }

        bool Probe()
        {
            try
            {
                Directory.CreateDirectory(dir);
                string p = Path.Combine(dir, ".probe-" + Guid.NewGuid().ToString("N"));
                using (var fs = new FileStream(p, FileMode.CreateNew, FileAccess.Write)) { fs.WriteByte(1); fs.Flush(true); }     // really on the disk, not only in memory
                File.Delete(p);
                return true;
            }
            catch (Exception) { return false; }
        }

        /// <summary>A plain-language description of the first write problem since the last call, or null.</summary>
        public string TakeError()
        {
            string e = pendingError;
            pendingError = null;
            return e;
        }

        void Problem(string what) { if (pendingError == null) pendingError = what; }

        // ------------------------------------------------------------------ settings

        public Settings LoadSettings()
        {
            var s = new Settings();
            if (dir == null) return s;
            string[] lines;
            try
            {
                string path = Path.Combine(dir, "meshdos.ini");
                if (!File.Exists(path)) return s;
                lines = File.ReadAllLines(path, Encoding.UTF8);
            }
            catch (Exception) { return s; }
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                Apply(s, line.Substring(0, eq).Trim().ToLowerInvariant(), line.Substring(eq + 1).Trim());
            }
            return s;
        }

        static void Apply(Settings s, string key, string v)
        {
            switch (key)
            {
                case "theme": s.Theme = Pick(v, Theme.Ids, s.Theme); break;
                case "font": s.Font = Pick(v, new[] { "8x16", "8x12" }, s.Font); break;
                case "scale": s.Scale = Num(v, s.Scale, 0, 8); break;
                case "fullscreen": s.FullScreen = Bool(v, s.FullScreen); break;
                case "scanlines": s.Scanlines = Bool(v, s.Scanlines); break;
                case "glow": s.Glow = Bool(v, s.Glow); break;
                case "sound": s.Sound = Bool(v, s.Sound); break;
                case "messagebeep": s.MessageBeep = Bool(v, s.MessageBeep); break;
                case "notify": s.Notify = Bool(v, s.Notify); break;
                case "bootsequence": s.BootSequence = Bool(v, s.BootSequence); break;
                case "saver": s.Saver = Pick(v, Savers, s.Saver); break;
                case "saverminutes": s.SaverMinutes = Num(v, s.SaverMinutes, 1, 240); break;
                case "autoclock": s.AutoClock = Bool(v, s.AutoClock); break;
                case "savehistory": s.SaveHistory = Bool(v, s.SaveHistory); break;
                case "clock24": s.Clock24 = Bool(v, s.Clock24); break;
                case "lastdeviceid": s.LastDeviceId = IsHex(v, 16) ? v.ToUpperInvariant() : ""; break;
                case "lastdevicename": s.LastDeviceName = Line(v, 60); break;
                case "highscore": s.HighScore = Num(v, s.HighScore, 0, 99999999); break;
            }
        }

        static string Pick(string v, string[] allowed, string def)
        {
            foreach (string a in allowed) if (string.Equals(a, v, StringComparison.OrdinalIgnoreCase)) return a;
            return def;
        }

        static bool Bool(string v, bool def)
        {
            switch (v.ToLowerInvariant())
            {
                case "1": case "true": case "yes": case "on": return true;
                case "0": case "false": case "no": case "off": return false;
            }
            return def;
        }

        static int Num(string v, int def, int lo, int hi)
        {
            double d;
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) || double.IsNaN(d)) return def;
            if (d < lo) return lo;
            if (d > hi) return hi;
            return (int)d;
        }

        static bool IsHex(string v, int maxLen)
        {
            if (v.Length > maxLen) return false;
            foreach (char c in v) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        /// <summary>Single line without control characters, at most max characters.</summary>
        static string Line(string v, int max)
        {
            var sb = new StringBuilder();
            foreach (char c in v ?? "")
            {
                if (c < 32 || c == 127) continue;
                if (sb.Length >= max) break;
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        public void SaveSettings(Settings s)
        {
            if (s == null || dir == null || !Writable) return;
            var sb = new StringBuilder();
            sb.Append("; MESHDOS settings. Safe to edit while the program is closed.\r\n");
            Kv(sb, "Theme", s.Theme); Kv(sb, "Font", s.Font); Kv(sb, "Scale", s.Scale.ToString(CultureInfo.InvariantCulture));
            Kv(sb, "FullScreen", B(s.FullScreen)); Kv(sb, "Scanlines", B(s.Scanlines)); Kv(sb, "Glow", B(s.Glow));
            Kv(sb, "Sound", B(s.Sound)); Kv(sb, "MessageBeep", B(s.MessageBeep)); Kv(sb, "Notify", B(s.Notify)); Kv(sb, "BootSequence", B(s.BootSequence));
            Kv(sb, "Saver", s.Saver); Kv(sb, "SaverMinutes", s.SaverMinutes.ToString(CultureInfo.InvariantCulture));
            Kv(sb, "AutoClock", B(s.AutoClock)); Kv(sb, "SaveHistory", B(s.SaveHistory)); Kv(sb, "Clock24", B(s.Clock24));
            Kv(sb, "LastDeviceId", IsHex(s.LastDeviceId ?? "", 16) ? s.LastDeviceId ?? "" : "");
            Kv(sb, "LastDeviceName", Line(s.LastDeviceName, 60));
            Kv(sb, "HighScore", s.HighScore.ToString(CultureInfo.InvariantCulture));
            if (!WriteAtomic(Path.Combine(dir, "meshdos.ini"), Utf8.GetBytes(sb.ToString())))
                Problem("Your settings could not be saved.");
        }

        static string B(bool v) { return v ? "true" : "false"; }
        static void Kv(StringBuilder sb, string k, string v) { sb.Append(k).Append('=').Append(Line(v, 200)).Append("\r\n"); }

        bool WriteAtomic(string path, byte[] data)
        {
            string tmp = path + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, data);
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                }
                catch (Exception)
                {
                    File.Copy(tmp, path, true);
                    File.Delete(tmp);
                }
                return true;
            }
            catch (Exception)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                return false;
            }
        }

        // ------------------------------------------------------------------ history

        static bool ValidKey(string ownHex) { return ownHex != null && ownHex.Length == 12 && IsHex(ownHex, 12); }

        string HistoryDir(string ownHex)
        {
            if (dir == null || !ValidKey(ownHex)) return null;
            return Path.Combine(Path.Combine(dir, "history"), ownHex.ToUpperInvariant());
        }

        /// <summary>File name that is safe on Windows for any conversation id. A hash of the exact id keeps names apart
        /// when they differ only in forbidden characters or letter case.</summary>
        public static string SafeFileName(string id)
        {
            if (id == null) id = "";
            var sb = new StringBuilder();
            foreach (char c in id)
            {
                if (sb.Length >= 40) break;
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
                sb.Append(ok ? c : '_');
            }
            ulong h = 14695981039346656037UL;
            foreach (byte b in Utf8.GetBytes(id)) { h ^= b; h *= 1099511628211UL; }
            return sb.ToString().ToLowerInvariant() + "-" + h.ToString("x16").Substring(6) + ".log";
        }

        string FilePath(string ownHex, string convId)
        {
            string d = HistoryDir(ownHex);
            if (d == null || string.IsNullOrEmpty(convId)) return null;
            return Path.Combine(d, SafeFileName(convId));
        }

        static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        static string Unesc(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char n = s[i + 1];
                    if (n == 't') { sb.Append('\t'); i++; continue; }
                    if (n == 'n') { sb.Append('\n'); i++; continue; }
                    if (n == 'r') { sb.Append('\r'); i++; continue; }
                    if (n == '\\') { sb.Append('\\'); i++; continue; }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        static string I(long v) { return v.ToString(CultureInfo.InvariantCulture); }

        static string MessageLine(ChatMessage m)
        {
            string snr = double.IsNaN(m.Snr) ? "" : m.Snr.ToString("0.##", CultureInfo.InvariantCulture);
            return "M\t" + I(m.Local.Ticks) + "\t" + (m.Outgoing ? "o" : "i") + "\t" + I(m.Timestamp) + "\t" + I((int)m.State) + "\t" +
                   I(m.Attempt) + "\t" + I(m.Hops) + "\t" + I(m.TripMs) + "\t" + snr + "\t" + Esc(m.Sender) + "\t" + Esc(m.Text);
        }

        static string StateLine(ChatMessage m)
        {
            return "S\t" + I(m.Local.Ticks) + "\t" + I((int)m.State) + "\t" + I(m.Attempt) + "\t" + I(m.TripMs) + "\t" + I(m.Timestamp);
        }

        public bool AppendMessage(string ownHex, string convId, string title, ChatMessage m)
        {
            return m != null && Append(ownHex, convId, title, MessageLine(m));
        }

        /// <summary>Appends a small line that changes the delivery state of an earlier message (folded when loading).</summary>
        public bool AppendState(string ownHex, string convId, string title, ChatMessage m)
        {
            return m != null && Append(ownHex, convId, title, StateLine(m));
        }

        bool Append(string ownHex, string convId, string title, string line)
        {
            string path = FilePath(ownHex, convId);
            if (path == null || !Writable) return false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using (var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
                {
                    var text = new StringBuilder();
                    bool fresh = fs.Length == 0;
                    if (!fresh)
                    {
                        fs.Seek(-1, SeekOrigin.End);
                        if (fs.ReadByte() != '\n') text.Append('\n');        // an earlier write was cut short
                    }
                    else text.Append("C\t").Append(Esc(convId)).Append('\t').Append(Esc(title)).Append('\n');
                    text.Append(line).Append('\n');
                    byte[] b = Utf8.GetBytes(text.ToString());
                    fs.Seek(0, SeekOrigin.End);
                    fs.Write(b, 0, b.Length);
                    fs.Flush(true);              // a failing drive must be noticed now, not after the program has closed
                }
                return true;
            }
            catch (Exception)
            {
                Problem("Your chat history could not be saved. Check that the data folder is writable.");
                return false;
            }
        }

        /// <summary>Deletes every saved conversation file of every radio (only *.log files below history\). False when one could not be deleted.</summary>
        public bool DeleteAllHistory()
        {
            if (dir == null) return true;
            bool ok = true;
            try
            {
                string root = Path.Combine(dir, "history");
                if (!Directory.Exists(root)) return true;
                foreach (string sub in Directory.GetDirectories(root))
                    foreach (string f in Directory.GetFiles(sub, "*.log"))
                    {
                        try { File.Delete(f); } catch (Exception) { ok = false; }
                    }
            }
            catch (Exception) { return false; }
            return ok;
        }

        public bool DeleteHistory(string ownHex, string convId)
        {
            string path = FilePath(ownHex, convId);
            if (path == null) return true;                  // nothing to delete
            try { if (File.Exists(path)) File.Delete(path); return true; }
            catch (Exception) { return false; }
        }

        /// <summary>Reads every conversation saved for this device. Damaged lines and files are skipped.</summary>
        public List<HistoryConversation> LoadHistory(string ownHex)
        {
            var res = new List<HistoryConversation>();
            string d = HistoryDir(ownHex);
            if (d == null) return res;
            string[] files;
            try
            {
                if (!Directory.Exists(d)) return res;
                files = Directory.GetFiles(d, "*.log");
            }
            catch (Exception) { return res; }
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string f in files)
            {
                HistoryConversation hc = ReadFile(f);
                if (hc != null && hc.Id != null) res.Add(hc);
            }
            return res;
        }

        /// <summary>Feeds lines to onLine until it returns false. From a non-zero offset the first (partial) line is skipped.</summary>
        static void ReadLines(string path, long from, Func<string, bool> onLine)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (from > 0) fs.Seek(from, SeekOrigin.Begin);
                    using (var r = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        if (from > 0) r.ReadLine();
                        string line;
                        while ((line = r.ReadLine()) != null) if (!onLine(line)) break;
                    }
                }
            }
            catch (Exception) { }
        }

        HistoryConversation ReadFile(string path)
        {
            var hc = new HistoryConversation();
            long len;
            try { len = new FileInfo(path).Length; } catch (Exception) { return null; }

            // The first valid C line names the conversation, even when the body is read from the tail.
            int scanned = 0;
            ReadLines(path, 0, delegate(string line)
            {
                if (++scanned > 40) return false;
                string[] f = line.Split('\t');
                if (f.Length >= 3 && f[0] == "C" && f[1].Length > 0) { hc.Id = Unesc(f[1]); hc.Title = Unesc(f[2]); return false; }
                return true;
            });
            if (hc.Id == null) return null;

            var byId = new Dictionary<long, ChatMessage>();
            ReadLines(path, len > MaxReadBytes ? len - MaxReadBytes : 0, delegate(string line)
            {
                ParseLine(line, hc, byId);
                return true;
            });
            if (hc.Messages.Count > KeepPerConversation) hc.Messages.RemoveRange(0, hc.Messages.Count - KeepPerConversation);
            return hc;
        }

        static void ParseLine(string line, HistoryConversation hc, Dictionary<long, ChatMessage> byId)
        {
            if (line.Length < 3 || line[1] != '\t') return;
            string[] f = line.Split('\t');
            long id, ts; int state, attempt, hops, trip;
            if (f[0] == "M")
            {
                if (f.Length != 11) return;
                if (!long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out id) || id < MinMsgId || id > MaxMsgId) return;
                if (f[2] != "o" && f[2] != "i") return;
                if (!long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out ts) || ts < 0 || ts > uint.MaxValue) return;
                if (!int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out state) || state < 0 || state > (int)MsgState.Failed) return;
                if (!int.TryParse(f[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out attempt) || attempt < 0 || attempt > 10) return;
                if (!int.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out hops) || hops < -1 || hops > 255) return;
                if (!int.TryParse(f[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out trip) || trip < 0) return;
                double snr = double.NaN;
                if (f[8].Length > 0 && !double.TryParse(f[8], NumberStyles.Float, CultureInfo.InvariantCulture, out snr)) return;
                if (byId.ContainsKey(id)) return;
                var m = new ChatMessage();
                m.Local = new DateTime(id, DateTimeKind.Local);
                m.Outgoing = f[2] == "o"; m.Timestamp = (uint)ts; m.State = (MsgState)state; m.Attempt = attempt;
                m.Hops = hops; m.TripMs = trip; m.Snr = snr; m.Sender = Unesc(f[9]); m.Text = Unesc(f[10]);
                byId[id] = m;
                hc.Messages.Add(m);
            }
            else if (f[0] == "S")
            {
                if (f.Length != 6) return;
                ChatMessage m;
                if (!long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out id) || !byId.TryGetValue(id, out m)) return;
                if (!int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out state) || state < 0 || state > (int)MsgState.Failed) return;
                if (!int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out attempt) || attempt < 0 || attempt > 10) return;
                if (!int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out trip) || trip < 0) return;
                if (!long.TryParse(f[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out ts) || ts < 0 || ts > uint.MaxValue) return;
                m.State = (MsgState)state; m.Attempt = attempt; m.TripMs = trip; m.Timestamp = (uint)ts;
            }
        }
    }
}
