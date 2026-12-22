using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Lotse.Core
{
    /// <summary>Turns WOFF2 fonts, which the old engine does not know, into plain TrueType or OpenType fonts.</summary>
    public static class Woff2
    {
        const int Limit = 24 * 1024 * 1024;

        const string Tags = "cmapheadhheahmtxmaxpnameOS/2postcvt fpgmglyflocaprepCFF VORGEBDTEBLCgasphdmxkernLTSHPCLTVDMXvheavmtxBASEGDEFGPOSGSUBEBSCJSTFMATHCBDTCBLCCOLRCPALSVG sbixacntavarbdatblocbslncvarfdscfeatfmtxfvargvarhstyjustlcarmortmorxopbdproptrakZapfSilfGlatGlocFeatSill";
        // Of no use to the old engine, and some are large.
        static readonly HashSet<string> unused = new HashSet<string> { "DSIG", "SVG ", "COLR", "CPAL", "CBDT", "CBLC", "sbix", "fvar", "gvar", "avar", "cvar", "HVAR", "VVAR", "MVAR", "STAT", "EBDT", "EBLC", "EBSC" };

        public static bool Is(byte[] d) { return d.Length > 48 && d[0] == 'w' && d[1] == 'O' && d[2] == 'F' && d[3] == '2'; }

        class Reader
        {
            public readonly byte[] D; public int At; readonly int end;
            public Reader(byte[] d, int at, int count) { D = d; At = at; end = at + count; if (at < 0 || count < 0 || end > d.Length) throw new InvalidDataException(); }
            public int Byte() { if (At >= end) throw new InvalidDataException(); return D[At++]; }
            public int Short() { int a = Byte(); return a << 8 | Byte(); }
            public int Int() { int a = Short(); return a << 16 | Short(); }
            public int Number()
            {
                int c = Byte();
                return c == 253 ? Short() : c == 255 ? Byte() + 253 : c == 254 ? Byte() + 506 : c;
            }
            public int Base128()
            {
                uint n = 0;
                for (int i = 0; i < 5; i++) { int b = Byte(); n = n << 7 | (uint)(b & 127); if (b < 128) { if (n > Limit) break; return (int)n; } }
                throw new InvalidDataException();
            }
            public void Copy(MemoryStream to, int count) { if (count < 0 || At + count > end) throw new InvalidDataException(); to.Write(D, At, count); At += count; }
        }

        class Table { public string Tag; public int Length, Packed, At; public bool Changed; public byte[] Data; }

        static void Short(MemoryStream s, int v) { s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static void Int(MemoryStream s, uint v) { Short(s, (int)(v >> 16)); Short(s, (int)(v & 65535)); }

        /// <summary>Returns null when the font is broken or of a kind that cannot be converted.</summary>
        public static byte[] ToFont(byte[] data, Func<byte[]> dictionary)
        {
            try { return Convert(data, dictionary); }
            catch (InvalidDataException) { return null; }
            catch (IndexOutOfRangeException) { return null; }
            catch (ArgumentException) { return null; }
        }

        static byte[] Convert(byte[] data, Func<byte[]> dictionary)
        {
            var r = new Reader(data, 4, data.Length - 4);
            int flavor = r.Int();
            r.Int();
            int count = r.Short();
            r.Short(); r.Int();
            int packed = r.Int();
            r.At = 48;
            if (flavor == 0x74746366) return null; // several fonts in one file
            var tables = new List<Table>();
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                int flags = r.Byte();
                var t = new Table();
                if ((flags & 63) == 63) t.Tag = new string(new[] { (char)r.Byte(), (char)r.Byte(), (char)r.Byte(), (char)r.Byte() });
                else t.Tag = Tags.Substring((flags & 63) * 4, 4);
                t.Length = t.Packed = r.Base128();
                int version = flags >> 6;
                t.Changed = t.Tag == "glyf" || t.Tag == "loca" ? version == 0 : version != 0;
                if (t.Changed) t.Packed = r.Base128();
                t.At = total;
                total += t.Packed;
                if (total > Limit) return null;
                tables.Add(t);
            }
            if (r.At + (long)packed > data.Length) return null;
            var all = Brotli.Decode(data, r.At, packed, total, Limit, dictionary);
            if (all.Length < total) return null;
            foreach (var t in tables) if (!t.Changed) { t.Data = new byte[t.Packed]; Array.Copy(all, t.At, t.Data, 0, t.Packed); }

            Func<string, Table> find = tag => tables.FirstOrDefault(t => t.Tag == tag);
            Table glyf = find("glyf"), loca = find("loca"), hmtx = find("hmtx");
            int[] left = null;
            if (glyf != null && glyf.Changed)
            {
                if (loca == null) return null;
                Glyphs(new Reader(all, glyf.At, glyf.Packed), glyf, loca, out left);
            }
            if (hmtx != null && hmtx.Changed)
            {
                var head = find("hhea");
                if (left == null || head == null || head.Data.Length < 36) return null;
                Widths(new Reader(all, hmtx.At, hmtx.Packed), hmtx, head.Data[34] << 8 | head.Data[35], left);
            }
            return Write(flavor, tables.Where(t => t.Data != null && !unused.Contains(t.Tag)).OrderBy(t => t.Tag, StringComparer.Ordinal).ToList());
        }

        // ---- glyphs ----

        static int Signed(int flag, int value) { return (flag & 1) != 0 ? value : -value; }

        static void Glyphs(Reader r, Table glyf, Table loca, out int[] left)
        {
            r.Short();
            int options = r.Short(), count = r.Short(), format = r.Short();
            var sizes = new int[7];
            for (int i = 0; i < 7; i++) sizes[i] = r.Int();
            var streams = new Reader[7];
            int at = r.At;
            for (int i = 0; i < 7; i++) { streams[i] = new Reader(r.D, at, sizes[i]); at += sizes[i]; }
            Reader contours = streams[0], points = streams[1], flags = streams[2], glyphs = streams[3], composites = streams[4], boxes = streams[5], instructions = streams[6];
            int bits = boxes.At, overlaps = (options & 1) != 0 ? at : -1;
            boxes.At += (count + 31 >> 5) * 4;

            left = new int[count];
            var output = new MemoryStream(glyf.Length + 1024);
            var starts = new int[count + 1];
            int[] xs = new int[256], ys = new int[256];
            var on = new bool[256];
            for (int g = 0; g < count; g++)
            {
                starts[g] = (int)output.Position;
                int n = (short)contours.Short();
                bool box = (r.D[bits + (g >> 3)] & 128 >> (g & 7)) != 0;
                if (n == 0) { if (box) throw new InvalidDataException(); continue; }
                if (n < 0)
                {
                    if (!box) throw new InvalidDataException();
                    int from = composites.At, part;
                    bool instructed = false;
                    do
                    {
                        part = composites.Short();
                        instructed |= (part & 0x100) != 0;
                        composites.At += 2 + ((part & 1) != 0 ? 4 : 2) + ((part & 8) != 0 ? 2 : (part & 0x40) != 0 ? 4 : (part & 0x80) != 0 ? 8 : 0);
                    } while ((part & 0x20) != 0);
                    int size = composites.At - from;
                    composites.At = from;
                    Short(output, n);
                    left[g] = (short)(r.D[boxes.At] << 8 | r.D[boxes.At + 1]);
                    boxes.Copy(output, 8);
                    composites.Copy(output, size);
                    if (instructed) { int length = glyphs.Number(); Short(output, length); instructions.Copy(output, length); }
                }
                else
                {
                    var ends = new int[n];
                    int total = 0;
                    for (int i = 0; i < n; i++) { total += points.Number(); ends[i] = total - 1; }
                    if (total > xs.Length) { xs = new int[total * 2]; ys = new int[total * 2]; on = new bool[total * 2]; }
                    int x = 0, y = 0, minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
                    for (int i = 0; i < total; i++)
                    {
                        int f = flags.Byte(), dx, dy;
                        on[i] = f < 128;
                        f &= 127;
                        int a = glyphs.Byte();
                        if (f < 10) { dx = 0; dy = Signed(f, ((f & 14) << 7) + a); }
                        else if (f < 20) { dx = Signed(f, ((f - 10 & 14) << 7) + a); dy = 0; }
                        else if (f < 84) { int b = f - 20; dx = Signed(f, 1 + (b & 0x30) + (a >> 4)); dy = Signed(f >> 1, 1 + ((b & 0x0c) << 2) + (a & 15)); }
                        else if (f < 120) { int b = f - 84; dx = Signed(f, 1 + (b / 12 << 8) + a); dy = Signed(f >> 1, 1 + (b % 12 >> 2 << 8) + glyphs.Byte()); }
                        else if (f < 124) { int b = glyphs.Byte(); dx = Signed(f, (a << 4) + (b >> 4)); dy = Signed(f >> 1, ((b & 15) << 8) + glyphs.Byte()); }
                        else { dx = Signed(f, (a << 8) + glyphs.Byte()); dy = Signed(f >> 1, glyphs.Short()); }
                        x += dx; y += dy;
                        xs[i] = dx; ys[i] = dy;
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                    }
                    Short(output, n);
                    if (box) { left[g] = (short)(r.D[boxes.At] << 8 | r.D[boxes.At + 1]); boxes.Copy(output, 8); }
                    else
                    {
                        if (total == 0) minX = minY = maxX = maxY = 0;
                        left[g] = minX;
                        Short(output, minX); Short(output, minY); Short(output, maxX); Short(output, maxY);
                    }
                    foreach (int e in ends) Short(output, e);
                    int length = glyphs.Number();
                    Short(output, length);
                    instructions.Copy(output, length);
                    bool overlap = overlaps >= 0 && (r.D[overlaps + (g >> 3)] & 128 >> (g & 7)) != 0;
                    Points(output, xs, ys, on, total, overlap);
                }
                while ((output.Position & 3) != 0) output.WriteByte(0);
            }
            starts[count] = (int)output.Position;
            glyf.Data = output.ToArray();
            var index = new MemoryStream(count * 4 + 4);
            foreach (int s in starts) if (format == 0) Short(index, s >> 1); else Int(index, (uint)s);
            loca.Data = index.ToArray();
        }

        static int Flag(int d, int small, int same) { return d == 0 ? same : d > -256 && d < 256 ? small | (d > 0 ? same : 0) : 0; }

        static void Points(MemoryStream output, int[] xs, int[] ys, bool[] on, int total, bool overlap)
        {
            for (int i = 0; i < total;)
            {
                int f = (on[i] ? 1 : 0) | Flag(xs[i], 2, 16) | Flag(ys[i], 4, 32) | (i == 0 && overlap ? 64 : 0), times = 0;
                for (i++; i < total && times < 255 && f == ((on[i] ? 1 : 0) | Flag(xs[i], 2, 16) | Flag(ys[i], 4, 32)); i++) times++;
                output.WriteByte((byte)(times > 0 ? f | 8 : f));
                if (times > 0) output.WriteByte((byte)times);
            }
            foreach (var list in new[] { xs, ys })
                for (int i = 0; i < total; i++)
                {
                    int d = list[i];
                    if (d == 0) continue;
                    if (d > -256 && d < 256) output.WriteByte((byte)Math.Abs(d)); else Short(output, d);
                }
        }

        static void Widths(Reader r, Table hmtx, int full, int[] left)
        {
            int flags = r.Byte(), count = left.Length;
            if (full > count) throw new InvalidDataException();
            var widths = new int[full];
            for (int i = 0; i < full; i++) widths[i] = r.Short();
            var output = new MemoryStream(hmtx.Length);
            for (int i = 0; i < count; i++)
            {
                if (i < full) Short(output, widths[i]);
                bool known = (flags & (i < full ? 1 : 2)) != 0;
                Short(output, known ? left[i] : r.Short());
            }
            hmtx.Data = output.ToArray();
        }

        // ---- the file ----

        static uint Sum(byte[] d)
        {
            uint sum = 0;
            for (int i = 0; i < d.Length; i++) sum += (uint)d[i] << 24 - (i & 3) * 8;
            return sum;
        }

        static byte[] Write(int flavor, List<Table> tables)
        {
            var output = new MemoryStream(tables.Sum(t => t.Data.Length + 20) + 12);
            int power = 1, exponent = 0;
            while (power * 2 <= tables.Count) { power *= 2; exponent++; }
            Int(output, (uint)flavor);
            Short(output, tables.Count); Short(output, power * 16); Short(output, exponent); Short(output, (tables.Count - power) * 16);
            int at = 12 + tables.Count * 16, head = -1;
            foreach (var t in tables)
            {
                if (t.Tag == "head" && t.Data.Length >= 54) { head = at; for (int i = 8; i < 12; i++) t.Data[i] = 0; }
                // The old engine refuses fonts that do not allow to be installed, although browsers may use them on pages.
                if (t.Tag == "OS/2" && t.Data.Length > 9) t.Data[8] = t.Data[9] = 0;
                foreach (char c in t.Tag) output.WriteByte((byte)c);
                Int(output, Sum(t.Data)); Int(output, (uint)at); Int(output, (uint)t.Data.Length);
                at += t.Data.Length + 3 & ~3;
            }
            foreach (var t in tables) { output.Write(t.Data, 0, t.Data.Length); while ((output.Position & 3) != 0) output.WriteByte(0); }
            var file = output.ToArray();
            if (head >= 0)
            {
                uint adjust = 0xB1B0AFBA - Sum(file);
                for (int i = 0; i < 4; i++) file[head + 8 + i] = (byte)(adjust >> 24 - i * 8);
            }
            return file;
        }
    }
}
