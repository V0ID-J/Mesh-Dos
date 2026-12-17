// Region names (scopes), their keys, and the secrets of hashtag channels. Pure functions, nothing is stored.
// Sources (MeshCore v1.19.0): TransportKeyStore.cpp getAutoKeyFor and calcTransportCode, RegionMap.cpp (a "#" is put before the name),
// docs/companion_protocol.md (hashtag channels, Public).
using System;
using System.Security.Cryptography;
using System.Text;

namespace MeshDos
{
    public static class RegionKit
    {
        public const int MaxRegion = 29;                // bytes, so that "#" and the closing zero fit in the radio's 31
        public const int MaxChannelName = 31;           // the firmware keeps 32 bytes with a closing zero

        /// <summary>Cleans a typed region name. "" and "*" mean everywhere (name = "*"). On false, why is plain text.</summary>
        public static bool TryRegion(string typed, out string name, out string why)
        {
            name = null; why = "";
            string s = (typed ?? "").Trim().ToLowerInvariant();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length == 0 || s == "*") { name = "*"; return true; }
            if (s.Length > MaxRegion) { why = "A region name has at most 29 letters."; return false; }
            foreach (char c in s)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) { why = "Use only the letters a to z, digits and hyphens in a region name."; return false; }
            name = s;
            return true;
        }

        static byte[] Sha16(string s)
        {
            byte[] h;
            using (SHA256 sha = SHA256.Create()) h = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
            var r = new byte[16];
            Array.Copy(h, r, 16);
            return r;
        }

        /// <summary>The transport key of a public region: the first 16 bytes of SHA-256 of "#" and the name.</summary>
        public static byte[] RegionKey(string name) { return Sha16("#" + name); }

        /// <summary>The code a scoped flood packet carries: HMAC-SHA-256 of the payload type and the payload, first two bytes (little endian); 0000 and FFFF are reserved.</summary>
        public static ushort TransportCode(byte[] key16, byte payloadType, byte[] payload)
        {
            var data = new byte[1 + payload.Length];
            data[0] = payloadType;
            Array.Copy(payload, 0, data, 1, payload.Length);
            byte[] m;
            using (var h = new HMACSHA256(key16)) m = h.ComputeHash(data);
            int code = m[0] | (m[1] << 8);
            if (code == 0) code = 1; else if (code == 0xFFFF) code = 0xFFFE;
            return (ushort)code;
        }

        /// <summary>Cleans a typed hashtag channel name: "#" and lower-case letters, digits and hyphens.</summary>
        public static bool TryHashtag(string typed, out string name, out string why)
        {
            name = null; why = "";
            string s = (typed ?? "").Trim().ToLowerInvariant();
            if (!s.StartsWith("#", StringComparison.Ordinal)) s = "#" + s;
            if (s.Length < 2) { why = "Type the name of the channel."; return false; }
            if (s.Length > MaxChannelName) { why = "That channel name is too long. Use at most 30 letters after the #."; return false; }
            for (int i = 1; i < s.Length; i++)
            {
                char c = s[i];
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) { why = "Use only the letters a to z, digits and hyphens after the #."; return false; }
            }
            name = s;
            return true;
        }

        /// <summary>The secret of a hashtag channel: the first 16 bytes of SHA-256 of the name with "#". Everybody who knows the name can make it.</summary>
        public static byte[] HashtagSecret(string name) { return Sha16(name); }

        /// <summary>The key of the Public channel. It is printed in the MeshCore documentation and is the same on every radio.</summary>
        public static byte[] PublicSecret()
        {
            return new byte[] { 0x8b, 0x33, 0x87, 0xe9, 0xc5, 0xcd, 0xea, 0x6a, 0xc9, 0xe5, 0xed, 0xba, 0xa1, 0x15, 0xcd, 0x72 };
        }

        /// <summary>A typed channel key: 32 hex digits or base64 of 16 bytes. All zero is refused: such a channel is open to every radio.</summary>
        public static bool TryKey(string typed, out byte[] key)
        {
            key = null;
            string s = (typed ?? "").Trim().Replace('-', '+').Replace('_', '/');
            byte[] k = null;
            if (s.Length == 32)
            {
                k = new byte[16];
                for (int i = 0; i < 16 && k != null; i++)
                {
                    if (!Uri.IsHexDigit(s[2 * i]) || !Uri.IsHexDigit(s[2 * i + 1])) k = null;
                    else k[i] = Convert.ToByte(s.Substring(2 * i, 2), 16);
                }
            }
            else if (s.Length == 22 || s.Length == 24)
            {
                try { k = Convert.FromBase64String(s.Length == 22 ? s + "==" : s); } catch (FormatException) { k = null; }
            }
            if (k == null || k.Length != 16) return false;
            int any = 0;
            foreach (byte b in k) any |= b;
            if (any == 0) return false;
            key = k;
            return true;
        }

        /// <summary>Degrees to the radio's whole millionths. False when out of range, not a number, or 0,0 (which means "no location").</summary>
        public static bool TryLocation(double lat, double lon, out int latE6, out int lonE6)
        {
            latE6 = 0; lonE6 = 0;
            if (double.IsNaN(lat) || double.IsNaN(lon) || lat < -90 || lat > 90 || lon < -180 || lon > 180) return false;
            latE6 = (int)Math.Round(lat * 1e6); lonE6 = (int)Math.Round(lon * 1e6);
            return latE6 != 0 || lonE6 != 0;
        }
    }
}