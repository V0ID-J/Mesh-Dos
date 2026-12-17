// Room passwords the owner asked to remember. Lives in <data folder>\rooms.json, each password encrypted for this
// Windows user (DPAPI). A null folder means memory only. Never throws, never logs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MeshDos
{
    public sealed class RoomVault
    {
        const int MaxPasswordChars = 64;
        const int MaxEntries = 200;
        const long MaxFileBytes = 1024 * 1024;
        static readonly byte[] Entropy = Encoding.ASCII.GetBytes("MESHDOS room vault 1");

        readonly string path;
        readonly Dictionary<string, string> mem = new Dictionary<string, string>(StringComparer.Ordinal);      // key -> base64 of the encrypted password (memory only: the password itself)
        readonly bool memoryOnly;

        public RoomVault(string dir)
        {
            memoryOnly = string.IsNullOrEmpty(dir);
            path = memoryOnly ? null : Path.Combine(dir, "rooms.json");
            if (!memoryOnly) Load();
        }

        /// <summary>12 upper-case hex digits, or null.</summary>
        static string Norm(string keyHex)
        {
            if (keyHex == null || keyHex.Length < 12) return null;
            string k = keyHex.Substring(0, 12).ToUpperInvariant();
            foreach (char c in k) if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'))) return null;
            return k;
        }

        void Load()
        {
            try
            {
                if (!File.Exists(path)) return;
                if (new FileInfo(path).Length > MaxFileBytes) return;
                object v;
                if (!Json.TryParse(File.ReadAllText(path, Encoding.UTF8), out v)) return;
                var root = v as Dictionary<string, object>;
                if (root == null) return;
                object r;
                var rooms = root.TryGetValue("rooms", out r) ? r as Dictionary<string, object> : null;
                if (rooms == null) return;
                foreach (KeyValuePair<string, object> kv in rooms)
                {
                    string k = Norm(kv.Key);
                    string s = kv.Value as string;
                    if (k == null || kv.Key.Length != 12 || s == null || mem.Count >= MaxEntries) continue;
                    mem[k] = s;
                }
            }
            catch (Exception) { }
        }

        bool Save()
        {
            if (memoryOnly) return true;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var rooms = new Dictionary<string, object>();
                foreach (KeyValuePair<string, string> kv in mem) rooms[kv.Key] = kv.Value;
                return FileUtil.WriteAtomic(path, Json.Write(Json.O("v", 1, "rooms", rooms)));
            }
            catch (Exception) { return false; }
        }

        public bool Has(string keyHex12)
        {
            string k = Norm(keyHex12);
            return k != null && mem.ContainsKey(k);
        }

        /// <summary>The remembered password, or null when there is none or it cannot be read (another Windows user, damaged file).</summary>
        public string Get(string keyHex12)
        {
            try
            {
                string k = Norm(keyHex12), s;
                if (k == null || !mem.TryGetValue(k, out s)) return null;
                if (memoryOnly) return s;
                byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(s), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plain);
            }
            catch (Exception) { return null; }
        }

        /// <summary>False when the password is too long or empty, or the file could not be written (then nothing is kept).</summary>
        public bool Set(string keyHex12, string password)
        {
            try
            {
                string k = Norm(keyHex12);
                if (k == null || string.IsNullOrEmpty(password) || password.Length > MaxPasswordChars) return false;
                if (!mem.ContainsKey(k) && mem.Count >= MaxEntries) return false;
                string old;
                bool had = mem.TryGetValue(k, out old);
                mem[k] = memoryOnly ? password
                    : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), Entropy, DataProtectionScope.CurrentUser));
                if (Save()) return true;
                if (had) mem[k] = old; else mem.Remove(k);
                return false;
            }
            catch (Exception) { return false; }
        }

        public void Remove(string keyHex12)
        {
            try
            {
                string k = Norm(keyHex12);
                if (k == null || !mem.Remove(k)) return;
                Save();
            }
            catch (Exception) { }
        }
    }
}
