using System;
using System.Security.Cryptography;
using System.Text;

namespace SplatterVault.Voice.Core
{
    /// <summary>RFC 4648 §5 base64url without padding.</summary>
    internal static class Base64Url
    {
        public static string Encode(byte[] data)
        {
            if (data == null) return null;
            return Encode(data, 0, data.Length);
        }

        public static string Encode(byte[] data, int offset, int count)
        {
            string s = Convert.ToBase64String(data, offset, count);
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '=') break;
                sb.Append(c == '+' ? '-' : c == '/' ? '_' : c);
            }
            return sb.ToString();
        }

        public static bool TryDecode(string s, out byte[] bytes)
        {
            bytes = null;
            if (s == null) return false;
            if (s.Length % 4 == 1) return false;
            var sb = new StringBuilder(s.Length + 3);
            foreach (char c in s)
            {
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')) sb.Append(c);
                else if (c == '-') sb.Append('+');
                else if (c == '_') sb.Append('/');
                else return false; // padding and standard-alphabet characters are refused
            }
            while (sb.Length % 4 != 0) sb.Append('=');
            try
            {
                bytes = Convert.FromBase64String(sb.ToString());
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        public static byte[] Decode(string s)
        {
            if (!TryDecode(s, out var b))
                throw new FormatException("not base64url");
            return b;
        }
    }

    internal static class Hex
    {
        private const string Digits = "0123456789abcdef";

        public static string Lower(byte[] data)
        {
            var c = new char[data.Length * 2];
            for (int i = 0; i < data.Length; i++)
            {
                c[2 * i] = Digits[data[i] >> 4];
                c[2 * i + 1] = Digits[data[i] & 0xF];
            }
            return new string(c);
        }

        /// <summary>Participant ids are 16 lowercase hex characters = 8 bytes, big-endian (token pid).</summary>
        public static string ParticipantId(ulong pid)
        {
            var c = new char[16];
            for (int i = 15; i >= 0; i--)
            {
                c[i] = Digits[(int)(pid & 0xF)];
                pid >>= 4;
            }
            return new string(c);
        }

        public static bool TryParseParticipantId(string id, out ulong pid)
        {
            pid = 0;
            if (id == null || id.Length != 16) return false;
            foreach (char ch in id)
            {
                int v = ch >= '0' && ch <= '9' ? ch - '0'
                    : ch >= 'a' && ch <= 'f' ? ch - 'a' + 10
                    : ch >= 'A' && ch <= 'F' ? ch - 'A' + 10
                    : -1;
                if (v < 0) { pid = 0; return false; }
                pid = (pid << 4) | (uint)v;
            }
            return true;
        }
    }

    internal static class Sha256
    {
        public static byte[] Hash(byte[] data)
        {
            using (var sha = SHA256.Create())
                return sha.ComputeHash(data ?? Array.Empty<byte>());
        }

        public static string HexOf(byte[] data) => Hex.Lower(Hash(data));
    }

    internal static class Utf8
    {
        private static readonly UTF8Encoding Strict = new UTF8Encoding(false, false);

        public static byte[] Bytes(string s) => s == null ? Array.Empty<byte>() : Strict.GetBytes(s);

        /// <summary>Decodes a NUL-terminated fixed-size UTF-8 field from a native struct.</summary>
        public static unsafe string FromFixed(byte* p, int capacity)
        {
            int n = 0;
            while (n < capacity && p[n] != 0) n++;
            return n == 0 ? string.Empty : Strict.GetString(p, n);
        }

        public static string FromBuffer(byte[] buf, int len)
        {
            if (buf == null || len <= 0) return string.Empty;
            int n = 0;
            while (n < len && n < buf.Length && buf[n] != 0) n++;
            return Strict.GetString(buf, 0, n);
        }
    }

    internal static class Num
    {
        public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : (float.IsNaN(v) ? 0f : v);
        public static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
