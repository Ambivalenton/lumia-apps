using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Lotse.Core
{
    public static class Charsets
    {
        // The part of Windows-1252 that differs from Latin-1.
        const string High = "\u20AC\u0081\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u008D\u017D\u008F\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178";
        static readonly Regex Declared = new Regex("charset\\s*=\\s*[\"']?\\s*([\\w-]+)", RegexOptions.IgnoreCase);
        static readonly Regex Meta = new Regex("<meta[^>]+charset\\s*=\\s*[\"']?\\s*([\\w-]+)", RegexOptions.IgnoreCase);

        static string Windows1252(byte[] data, int start, int length)
        {
            var chars = new char[length];
            for (int i = 0; i < length; i++) { byte b = data[start + i]; chars[i] = b >= 0x80 && b < 0xA0 ? High[b - 0x80] : (char)b; }
            return new string(chars);
        }

        /// <summary>Header values arrive as single bytes but often contain UTF-8.</summary>
        public static string FromLatin1(string text)
        {
            bool ascii = true;
            foreach (char c in text) if (c > 127) { ascii = false; break; }
            if (ascii) return text;
            var bytes = new byte[text.Length];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)text[i];
            try { return new UTF8Encoding(false, true).GetString(bytes, 0, bytes.Length); }
            catch (Exception) { return text; }
        }

        public static string Decode(byte[] data, string contentType, bool html)
        {
            int start = 0;
            string name = null;
            if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) { name = "utf-8"; start = 3; }
            else if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) { name = "utf-16"; start = 2; }
            else if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) { name = "utf-16be"; start = 2; }
            if (name == null && contentType != null) { var m = Declared.Match(contentType); if (m.Success) name = m.Groups[1].Value; }
            if (name == null && html) { var m = Meta.Match(Windows1252(data, 0, Math.Min(data.Length, 4096))); if (m.Success) name = m.Groups[1].Value; }
            int length = data.Length - start;
            switch ((name ?? "").ToLowerInvariant())
            {
                case "":
                    try { return new UTF8Encoding(false, true).GetString(data, start, length); }
                    catch (Exception) { return Windows1252(data, start, length); }
                case "utf-8": case "utf8": return Encoding.UTF8.GetString(data, start, length);
                case "iso-8859-1": case "latin1": case "windows-1252": case "us-ascii": case "ascii": return Windows1252(data, start, length);
                case "iso-8859-15": return Windows1252(data, start, length).Replace('\u00A4', '\u20AC');
                default:
                    try { return Encoding.GetEncoding(name).GetString(data, start, length); }
                    catch (Exception) { return Encoding.UTF8.GetString(data, start, length); }
            }
        }
    }
}
