using System;
using System.IO;

namespace Lotse.Core
{
    /// <summary>
    /// Turns WebP pictures, which the old engine does not know, into PNG. Shows the first picture of an animation.
    /// The decoders follow golang.org/x/image (vp8, vp8l), Copyright 2009 The Go Authors, BSD licence, see WebP.LICENSE.
    /// </summary>
    public static class WebP
    {
        const int MaxPixels = 24 * 1000 * 1000;

        /// <summary>Returns a PNG file, or null when the data is broken or too large.</summary>
        public static byte[] ToPng(byte[] data)
        {
            try
            {
                int width, height;
                bool alpha;
                var pixels = Decode(data, out width, out height, out alpha);
                return pixels == null ? null : Png(pixels, width, height, alpha);
            }
            catch (IndexOutOfRangeException) { return null; }
            catch (InvalidDataException) { return null; }
        }

        static int Int24(byte[] d, int p) { return d[p] | d[p + 1] << 8 | d[p + 2] << 16; }

        /// <summary>Pixels as 0xAARRGGBB, row by row.</summary>
        public static uint[] Decode(byte[] d, out int width, out int height, out bool alpha)
        {
            width = height = 0;
            alpha = false;
            if (d.Length < 20 || d[0] != 'R' || d[8] != 'W' || d[9] != 'E') return null;
            int alphaAt = -1, alphaLength = 0;
            for (int p = 12; p + 8 <= d.Length;)
            {
                string type = "" + (char)d[p] + (char)d[p + 1] + (char)d[p + 2] + (char)d[p + 3];
                int length = Math.Min(Int24(d, p + 4) | (d[p + 7] & 0x7f) << 24, d.Length - p - 8);
                p += 8;
                if (type == "ANMF") { p += 16; continue; } // the chunks of the first picture follow
                if (type == "ALPH") { alphaAt = p; alphaLength = length; }
                if (type == "VP8L") { alpha = true; return new Lossless(d, p, p + length).Picture(out width, out height); }
                if (type == "VP8 ")
                {
                    var pixels = new Lossy(d, p, p + length).Picture(out width, out height);
                    if (alphaAt >= 0) { alpha = true; Transparency(d, alphaAt, alphaLength, pixels, width, height); }
                    return pixels;
                }
                p += length + (length & 1);
            }
            return null;
        }

        static void Transparency(byte[] d, int at, int length, uint[] pixels, int width, int height)
        {
            int compression = d[at] & 3, filter = d[at] >> 2 & 3;
            var a = new byte[width * height];
            if (compression == 0) Array.Copy(d, at + 1, a, 0, Math.Min(a.Length, length - 1));
            else
            {
                var green = new Lossless(d, at + 1, at + length).Plane(width, height);
                for (int i = 0; i < a.Length; i++) a[i] = (byte)(green[i] >> 8);
            }
            for (int y = 0, i = 0; y < height; y++)
                for (int x = 0; x < width; x++, i++)
                {
                    if (filter != 0 && i > 0)
                    {
                        int left = x > 0 ? a[i - 1] : a[i - width], top = y > 0 ? a[i - width] : a[i - 1], guess;
                        if (filter == 1) guess = left;
                        else if (filter == 2) guess = top;
                        else guess = x == 0 || y == 0 ? (y == 0 ? left : top) : Math.Max(0, Math.Min(255, left + top - a[i - width - 1]));
                        a[i] += (byte)guess;
                    }
                    pixels[i] = pixels[i] & 0xffffff | (uint)a[i] << 24;
                }
        }

        // ---- PNG without compression, because the file only travels inside the phone ----

        static uint[] crcTable;

        static byte[] Png(uint[] pixels, int width, int height, bool alpha)
        {
            int per = alpha ? 4 : 3, row = width * per + 1, raw = row * height, blocks = (raw + 65534) / 65535;
            var png = new byte[8 + 25 + 12 + 2 + blocks * 5 + raw + 4 + 12];
            int p = 0;
            foreach (byte b in new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) png[p++] = b;
            int start = Begin(png, ref p, 13, "IHDR");
            Int(png, ref p, (uint)width);
            Int(png, ref p, (uint)height);
            png[p++] = 8;
            png[p++] = (byte)(alpha ? 6 : 2);
            p += 3;
            End(png, ref p, start);
            start = Begin(png, ref p, 2 + blocks * 5 + raw + 4, "IDAT");
            png[p++] = 0x78;
            png[p++] = 1;
            uint a = 1, s = 0;
            int left = 0, open = raw, x = -1, i = 0, part = 0;
            uint pixel = 0;
            for (int done = 0; done < raw; done++)
            {
                if (left == 0)
                {
                    left = Math.Min(65535, open);
                    open -= left;
                    png[p++] = (byte)(open == 0 ? 1 : 0);
                    png[p++] = (byte)left;
                    png[p++] = (byte)(left >> 8);
                    png[p++] = (byte)~left;
                    png[p++] = (byte)(~left >> 8);
                }
                byte value;
                if (x < 0) { value = 0; x = 0; }
                else
                {
                    if (part == 0) pixel = pixels[i++];
                    value = (byte)(part == 0 ? pixel >> 16 : part == 1 ? pixel >> 8 : part == 2 ? pixel : pixel >> 24);
                    if (++part == per) { part = 0; if (++x == width) x = -1; }
                }
                png[p++] = value;
                left--;
                a += value;
                if (a >= 65521) a -= 65521;
                s += a;
                if (s >= 65521) s -= 65521;
            }
            Int(png, ref p, s << 16 | a);
            End(png, ref p, start);
            End(png, ref p, Begin(png, ref p, 0, "IEND"));
            return png;
        }

        static void Int(byte[] d, ref int p, uint v) { d[p++] = (byte)(v >> 24); d[p++] = (byte)(v >> 16); d[p++] = (byte)(v >> 8); d[p++] = (byte)v; }

        static int Begin(byte[] d, ref int p, int length, string type)
        {
            Int(d, ref p, (uint)length);
            int start = p;
            foreach (char c in type) d[p++] = (byte)c;
            return start;
        }

        static void End(byte[] d, ref int p, int start)
        {
            if (crcTable == null)
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ c >> 1 : c >> 1; t[n] = c; }
                crcTable = t;
            }
            uint crc = 0xffffffff;
            for (int i = start; i < p; i++) crc = crcTable[(crc ^ d[i]) & 255] ^ crc >> 8;
            Int(d, ref p, ~crc);
        }

        // ---- lossy pictures (VP8 key frames, RFC 6386) ----

        class Lossy
        {
            /// <summary>Reads bits with known probabilities.</summary>
            class Bits
            {
                readonly byte[] d;
                int p;
                readonly int end;
                uint range = 254, bits;
                int count;

                public Bits(byte[] d, int p, int end) { this.d = d; this.p = p; this.end = Math.Min(end, d.Length); }

                public int Bit(int probability)
                {
                    if (count < 8)
                    {
                        if (p < end) bits |= (uint)d[p] << 8 - count; // a picture cut off in the middle ends in zeros
                        p++;
                        count += 8;
                    }
                    uint split = (range * (uint)probability >> 8) + 1;
                    int bit;
                    if (bits >= split << 8) { range -= split; bits -= split << 8; bit = 1; }
                    else { range = split - 1; bit = 0; }
                    while (range < 127) { range = range << 1 | 1; bits <<= 1; count--; }
                    return bit;
                }

                public int Number(int n) { int u = 0; while (n-- > 0) u = u << 1 | Bit(128); return u; }
                public int Optional(int n) { if (Bit(128) == 0) return 0; int u = Number(n); return Bit(128) == 0 ? u : -u; }
                public bool Flag() { return Bit(128) != 0; }
            }

            struct Filter { public int Level, Inner, Variance; public bool Edges; }

            const int DC = 0, TM = 1, VE = 2, HE = 3, RD = 4, VR = 5, LD = 6, VL = 7, HD = 8, HU = 9;
            const int Stride = 32; // of the workspace: luma at row 1, column 8; chroma at row 18, columns 8 and 24

            readonly byte[] d;
            readonly int end, width, height, columns, rows;
            readonly Bits head;
            readonly Bits[] parts;
            readonly byte[] y, u, v, work = new byte[26 * Stride], probabilities = (byte[])DefaultProbabilities.Clone();
            readonly short[] coefficients = new short[400];
            readonly int[] m = new int[16];
            readonly int[,] quant = new int[4, 6];
            readonly Filter[,] filters = new Filter[4, 2];
            readonly Filter[] perBlock;
            readonly int[] segmentQuant = new int[4], segmentLevel = new int[4], segmentTree = { 255, 255, 255 };
            readonly bool segments, segmentMap, segmentsRelative, simple;
            readonly int level, skip;
            // What the neighbours above and to the left had.
            readonly byte[] topModes, topNonZero, topNonZero16;
            readonly byte[] leftModes = new byte[4], leftNonZero = new byte[8];
            byte leftNonZero16;
            int segment;

            public Lossy(byte[] d, int p, int end)
            {
                this.d = d;
                this.end = end;
                int tag = Int24(d, p);
                if ((tag & 1) != 0 || d[p + 3] != 0x9d || d[p + 4] != 1 || d[p + 5] != 0x2a) throw new InvalidDataException();
                width = (d[p + 6] | d[p + 7] << 8) & 0x3fff;
                height = (d[p + 8] | d[p + 9] << 8) & 0x3fff;
                if (width == 0 || height == 0 || (long)width * height > MaxPixels) throw new InvalidDataException();
                columns = width + 15 >> 4;
                rows = height + 15 >> 4;
                p += 10;
                head = new Bits(d, p, p + (tag >> 5));
                p += tag >> 5;
                head.Flag();
                head.Flag();
                segments = head.Flag();
                if (segments)
                {
                    segmentMap = head.Flag();
                    if (head.Flag())
                    {
                        segmentsRelative = !head.Flag();
                        for (int i = 0; i < 4; i++) segmentQuant[i] = head.Optional(7);
                        for (int i = 0; i < 4; i++) segmentLevel[i] = head.Optional(6);
                    }
                    if (segmentMap) for (int i = 0; i < 3; i++) segmentTree[i] = head.Flag() ? head.Number(8) : 255;
                }
                simple = head.Flag();
                level = head.Number(6);
                int sharpness = head.Number(3), deltaFrame = 0, deltaMode = 0;
                bool deltas = head.Flag();
                if (deltas && head.Flag())
                {
                    for (int i = 0; i < 4; i++) { int n = head.Optional(6); if (i == 0) deltaFrame = n; }
                    for (int i = 0; i < 4; i++) { int n = head.Optional(6); if (i == 0) deltaMode = n; }
                }
                for (int s = 0; s < 4; s++)
                    for (int inner = 0; inner < 2; inner++)
                    {
                        int l = segments ? segmentLevel[s] + (segmentsRelative ? level : 0) : level;
                        if (deltas) l += deltaFrame + (inner != 0 ? deltaMode : 0);
                        var f = new Filter { Edges = inner != 0 };
                        if (l > 0)
                        {
                            l = Math.Min(l, 63);
                            int i = l;
                            if (sharpness > 0) i = Math.Min(i >> (sharpness > 4 ? 2 : 1), 9 - sharpness);
                            f.Inner = Math.Max(1, i);
                            f.Level = 2 * l + f.Inner;
                            f.Variance = l < 15 ? 0 : l < 40 ? 1 : 2;
                        }
                        filters[s, inner] = f;
                    }

                parts = new Bits[1 << head.Number(2)];
                int at = p + 3 * (parts.Length - 1);
                for (int i = 0; i < parts.Length; i++)
                {
                    int stop = i == parts.Length - 1 ? end : Math.Min(end, at + Int24(d, p + 3 * i));
                    parts[i] = new Bits(d, at, stop);
                    at = stop;
                }

                int q0 = head.Number(7), y1dc = head.Optional(4), y2dc = head.Optional(4), y2ac = head.Optional(4), uvdc = head.Optional(4), uvac = head.Optional(4);
                for (int s = 0; s < 4; s++)
                {
                    int q = segments ? segmentQuant[s] + (segmentsRelative ? q0 : 0) : q0;
                    quant[s, 0] = QuantDc[Clip(q + y1dc, 127)];
                    quant[s, 1] = QuantAc[Clip(q, 127)];
                    quant[s, 2] = QuantDc[Clip(q + y2dc, 127)] * 2;
                    quant[s, 3] = Math.Max(8, QuantAc[Clip(q + y2ac, 127)] * 155 / 100);
                    quant[s, 4] = QuantDc[Clip(q + uvdc, 117)];
                    quant[s, 5] = QuantAc[Clip(q + uvac, 127)];
                }
                head.Flag();
                for (int i = 0; i < probabilities.Length; i++) if (head.Bit(UpdateProbabilities[i]) != 0) probabilities[i] = (byte)head.Number(8);
                skip = head.Flag() ? head.Number(8) : -1;

                y = new byte[columns * rows * 256];
                u = new byte[columns * rows * 64];
                v = new byte[columns * rows * 64];
                perBlock = new Filter[columns * rows];
                topModes = new byte[columns * 4];
                topNonZero = new byte[columns * 8];
                topNonZero16 = new byte[columns];
            }

            static int Clip(int x, int max) { return x < 0 ? 0 : x > max ? max : x; }
            static byte Clip8(int x) { return (byte)(x < 0 ? 0 : x > 255 ? 255 : x); }

            public uint[] Picture(out int width, out int height)
            {
                width = this.width;
                height = this.height;
                for (int my = 0; my < rows; my++)
                {
                    Array.Clear(leftModes, 0, 4);
                    Array.Clear(leftNonZero, 0, 8);
                    leftNonZero16 = 0;
                    for (int mx = 0; mx < columns; mx++) Block(mx, my);
                }
                if (level != 0) Smooth();
                var pixels = new uint[width * height];
                for (int py = 0, i = 0; py < height; py++)
                {
                    int yi = py * columns * 16, ci = (py >> 1) * columns * 8;
                    for (int px = 0; px < width; px++, i++)
                    {
                        // Same numbers as libwebp, so that colours match other browsers.
                        int l = y[yi + px] * 19077 >> 8, cu = u[ci + (px >> 1)], cv = v[ci + (px >> 1)];
                        int r = l + (cv * 26149 >> 8) - 14234 >> 6, g = l - (cu * 6419 >> 8) - (cv * 13320 >> 8) + 8708 >> 6, b = l + (cu * 33050 >> 8) - 17685 >> 6;
                        pixels[i] = 0xff000000 | (uint)Clip8(r) << 16 | (uint)Clip8(g) << 8 | Clip8(b);
                    }
                }
                return pixels;
            }

            void Block(int mx, int my)
            {
                if (segmentMap) segment = head.Bit(segmentTree[0]) == 0 ? head.Bit(segmentTree[1]) : 2 + head.Bit(segmentTree[2]);
                bool empty = skip >= 0 && head.Bit(skip) != 0;
                Array.Clear(coefficients, 0, coefficients.Length);
                Surroundings(mx, my);

                bool whole = head.Bit(145) != 0;
                int mode16 = 0;
                var modes = new byte[16];
                if (whole)
                {
                    mode16 = head.Bit(156) == 0 ? (head.Bit(163) == 0 ? DC : VE) : head.Bit(128) == 0 ? HE : TM;
                    for (int i = 0; i < 4; i++) topModes[mx * 4 + i] = leftModes[i] = (byte)mode16;
                }
                else
                    for (int j = 0; j < 4; j++)
                    {
                        byte left = leftModes[j];
                        for (int i = 0; i < 4; i++) modes[j * 4 + i] = topModes[mx * 4 + i] = left = Mode4(topModes[mx * 4 + i] * 90 + left * 9);
                        leftModes[j] = left;
                    }
                int chroma = head.Bit(142) == 0 ? DC : head.Bit(114) == 0 ? VE : head.Bit(183) == 0 ? HE : TM;

                if (!empty) empty = !Residuals(mx, parts[my & parts.Length - 1], whole);
                else
                {
                    if (whole) leftNonZero16 = topNonZero16[mx] = 0;
                    Array.Clear(leftNonZero, 0, 8);
                    Array.Clear(topNonZero, mx * 8, 8);
                }

                if (whole) PredictSquare(Stride + 8, 16, mode16, mx, my);
                for (int n = 0; n < 16; n++)
                {
                    int at = (1 + (n >> 2) * 4) * Stride + 8 + (n & 3) * 4;
                    if (!whole) Predict4(at, modes[n]);
                    Transform(at, n * 16);
                }
                PredictSquare(18 * Stride + 8, 8, chroma, mx, my);
                PredictSquare(18 * Stride + 24, 8, chroma, mx, my);
                for (int n = 0; n < 4; n++)
                {
                    int at = (18 + (n >> 1) * 4) * Stride + 8 + (n & 1) * 4;
                    Transform(at, 256 + n * 16);
                    Transform(at + 16, 320 + n * 16);
                }

                for (int j = 0; j < 16; j++) Array.Copy(work, (1 + j) * Stride + 8, y, ((my * 16 + j) * columns + mx) * 16, 16);
                for (int j = 0; j < 8; j++)
                {
                    int to = ((my * 8 + j) * columns + mx) * 8;
                    Array.Copy(work, (18 + j) * Stride + 8, u, to, 8);
                    Array.Copy(work, (18 + j) * Stride + 24, v, to, 8);
                }
                var f = filters[segment, whole ? 0 : 1];
                f.Edges |= !empty;
                perBlock[my * columns + mx] = f;
            }

            byte Mode4(int p)
            {
                var t = ModeProbabilities;
                if (head.Bit(t[p]) == 0) return DC;
                if (head.Bit(t[p + 1]) == 0) return TM;
                if (head.Bit(t[p + 2]) == 0) return VE;
                if (head.Bit(t[p + 3]) == 0) return (byte)(head.Bit(t[p + 4]) == 0 ? HE : head.Bit(t[p + 5]) == 0 ? RD : VR);
                if (head.Bit(t[p + 6]) == 0) return LD;
                if (head.Bit(t[p + 7]) == 0) return VL;
                return (byte)(head.Bit(t[p + 8]) == 0 ? HD : HU);
            }

            /// <summary>Puts the pixels around the block in the workspace, which the predictions start from.</summary>
            void Surroundings(int mx, int my)
            {
                for (int j = 0; j < 26; j++)
                {
                    int row = j * Stride;
                    work[row + 7] = mx == 0 ? (byte)0x81 : work[row + (j < 17 ? 23 : 15)];
                    if (j >= 17) work[row + 23] = mx == 0 ? (byte)0x81 : work[row + 31];
                }
                if (my == 0)
                {
                    for (int x = 7; x < 28; x++) work[x] = 0x7f;
                    for (int x = 7; x < 32; x++) if (x < 16 || x >= 23) work[17 * Stride + x] = 0x7f;
                }
                else
                {
                    int above = ((my * 16 - 1) * columns + mx) * 16, aboveC = ((my * 8 - 1) * columns + mx) * 8;
                    Array.Copy(y, above, work, 8, 16);
                    for (int i = 0; i < 4; i++) work[24 + i] = y[mx == columns - 1 ? above + 15 : above + 16 + i];
                    Array.Copy(u, aboveC, work, 17 * Stride + 8, 8);
                    Array.Copy(v, aboveC, work, 17 * Stride + 24, 8);
                }
                for (int j = 4; j < 16; j += 4) Array.Copy(work, 24, work, j * Stride + 24, 4);
            }

            /// <summary>Reads the coefficients. False when all are zero.</summary>
            bool Residuals(int mx, Bits r, bool whole)
            {
                bool any = false;
                int plane = 3;
                if (whole)
                {
                    leftNonZero16 = topNonZero16[mx] = Residual(r, 1, leftNonZero16 + topNonZero16[mx], 2, 0, 384);
                    if (leftNonZero16 != 0) Hadamard();
                    plane = 0;
                }
                for (int n = 0; n < 16; n++)
                {
                    int top = mx * 8 + (n & 3), left = n >> 2;
                    leftNonZero[left] = topNonZero[top] = Residual(r, plane, leftNonZero[left] + topNonZero[top], 0, whole ? 1 : 0, n * 16);
                    any |= leftNonZero[left] != 0 || coefficients[n * 16] != 0;
                }
                for (int n = 0; n < 8; n++)
                {
                    int c = 4 + (n >> 2) * 2, top = mx * 8 + c + (n & 1), left = c + (n >> 1 & 1);
                    leftNonZero[left] = topNonZero[top] = Residual(r, 2, leftNonZero[left] + topNonZero[top], 4, 0, 256 + n * 16);
                    any |= leftNonZero[left] != 0;
                }
                return any;
            }

            byte Residual(Bits r, int plane, int context, int q, int n, int to)
            {
                var t = probabilities;
                plane *= 264;
                int p = plane + Bands[n] * 33 + context * 11;
                if (r.Bit(t[p]) == 0) return 0;
                while (n != 16)
                {
                    n++;
                    int next = plane + Bands[n] * 33, value;
                    if (r.Bit(t[p + 1]) == 0) { p = next; continue; }
                    if (r.Bit(t[p + 2]) == 0) { value = 1; p = next + 11; }
                    else
                    {
                        if (r.Bit(t[p + 3]) == 0) value = r.Bit(t[p + 4]) == 0 ? 2 : 3 + r.Bit(t[p + 5]);
                        else if (r.Bit(t[p + 6]) == 0) value = r.Bit(t[p + 7]) == 0 ? 5 + r.Bit(159) : 7 + 2 * r.Bit(165) + r.Bit(145);
                        else
                        {
                            int high = r.Bit(t[p + 8]), category = 2 * high + r.Bit(t[p + 9 + high]);
                            value = 0;
                            foreach (int bit in Categories[category]) value = value * 2 + r.Bit(bit);
                            value += 3 + (8 << category);
                        }
                        p = next + 22;
                    }
                    int z = Zigzag[n - 1];
                    value *= quant[segment, z > 0 ? q + 1 : q];
                    coefficients[to + z] = (short)(r.Bit(128) != 0 ? -value : value);
                    if (n == 16 || r.Bit(t[p]) == 0) return 1;
                }
                return 1;
            }

            void Hadamard()
            {
                var c = coefficients;
                for (int i = 0; i < 4; i++)
                {
                    int a0 = c[384 + i] + c[396 + i], a1 = c[388 + i] + c[392 + i], a2 = c[388 + i] - c[392 + i], a3 = c[384 + i] - c[396 + i];
                    m[i] = a0 + a1;
                    m[8 + i] = a0 - a1;
                    m[4 + i] = a3 + a2;
                    m[12 + i] = a3 - a2;
                }
                for (int i = 0; i < 4; i++)
                {
                    int dc = m[i * 4] + 3, a0 = dc + m[3 + i * 4], a1 = m[1 + i * 4] + m[2 + i * 4], a2 = m[1 + i * 4] - m[2 + i * 4], a3 = dc - m[3 + i * 4];
                    c[i * 64] = (short)(a0 + a1 >> 3);
                    c[i * 64 + 16] = (short)(a3 + a2 >> 3);
                    c[i * 64 + 32] = (short)(a0 - a1 >> 3);
                    c[i * 64 + 48] = (short)(a3 - a2 >> 3);
                }
            }

            /// <summary>Adds the inverse cosine transform to the prediction.</summary>
            void Transform(int at, int from)
            {
                var c = coefficients;
                bool flat = true;
                for (int i = 1; i < 16; i++) if (c[from + i] != 0) { flat = false; break; }
                if (flat)
                {
                    int dc = c[from] + 4 >> 3;
                    if (dc != 0) for (int j = 0; j < 4; j++) for (int i = 0; i < 4; i++) work[at + j * Stride + i] = Clip8(work[at + j * Stride + i] + dc);
                    return;
                }
                const int c1 = 85627, c2 = 35468; // cosine and sine of pi/8
                for (int i = 0; i < 4; i++, from++)
                {
                    int a = c[from] + c[from + 8], b = c[from] - c[from + 8];
                    int e = (c[from + 4] * c2 >> 16) - (c[from + 12] * c1 >> 16), f = (c[from + 4] * c1 >> 16) + (c[from + 12] * c2 >> 16);
                    m[i * 4] = a + f;
                    m[i * 4 + 1] = b + e;
                    m[i * 4 + 2] = b - e;
                    m[i * 4 + 3] = a - f;
                }
                for (int j = 0; j < 4; j++, at += Stride)
                {
                    int dc = m[j] + 4, a = dc + m[8 + j], b = dc - m[8 + j];
                    int e = (m[4 + j] * c2 >> 16) - (m[12 + j] * c1 >> 16), f = (m[4 + j] * c1 >> 16) + (m[12 + j] * c2 >> 16);
                    work[at] = Clip8(work[at] + (a + f >> 3));
                    work[at + 1] = Clip8(work[at + 1] + (b + e >> 3));
                    work[at + 2] = Clip8(work[at + 2] + (b - e >> 3));
                    work[at + 3] = Clip8(work[at + 3] + (a - f >> 3));
                }
            }

            void PredictSquare(int at, int size, int mode, int mx, int my)
            {
                var w = work;
                int above = at - Stride, average = 0x80;
                if (mode == DC && mx + my > 0)
                {
                    int sum = 0, count = 0;
                    if (my > 0) { for (int i = 0; i < size; i++) sum += w[above + i]; count += size; }
                    if (mx > 0) { for (int j = 0; j < size; j++) sum += w[at + j * Stride - 1]; count += size; }
                    average = (sum + count / 2) / count;
                }
                for (int j = 0; j < size; j++)
                {
                    int row = at + j * Stride, left = w[row - 1], delta = left - w[above - 1];
                    for (int i = 0; i < size; i++) w[row + i] = mode == DC ? (byte)average : mode == VE ? w[above + i] : mode == HE ? (byte)left : Clip8(delta + w[above + i]);
                }
            }

            static byte Three(int a, int b, int c) { return (byte)(a + 2 * b + c + 2 >> 2); }
            static byte Two(int a, int b) { return (byte)(a + b + 1 >> 1); }

            void Predict4(int at, int mode)
            {
                var w = work;
                int o = at - Stride;
                // The edge as one line: s r q p from bottom to top, the corner a, then b to i along the top.
                int s = w[at + 3 * Stride - 1], r = w[at + 2 * Stride - 1], q = w[at + Stride - 1], p = w[at - 1], a = w[o - 1], b = w[o], c = w[o + 1], e = w[o + 2], f = w[o + 3], g = w[o + 4], h = w[o + 5], k = w[o + 6], l = w[o + 7];
                switch (mode)
                {
                    case DC:
                        byte average = (byte)(b + c + e + f + p + q + r + s + 4 >> 3);
                        for (int j = 0; j < 4; j++) for (int i = 0; i < 4; i++) w[at + j * Stride + i] = average;
                        break;
                    case TM:
                        for (int j = 0; j < 4; j++) { int delta = w[at + j * Stride - 1] - a; for (int i = 0; i < 4; i++) w[at + j * Stride + i] = Clip8(delta + w[o + i]); }
                        break;
                    case VE:
                        byte v0 = Three(a, b, c), v1 = Three(b, c, e), v2 = Three(c, e, f), v3 = Three(e, f, g);
                        for (int j = 0; j < 4; j++) Row(at, j, v0, v1, v2, v3);
                        break;
                    case HE:
                        byte h0 = Three(a, p, q), h1 = Three(p, q, r), h2 = Three(q, r, s), h3 = Three(r, s, s);
                        Row(at, 0, h0, h0, h0, h0);
                        Row(at, 1, h1, h1, h1, h1);
                        Row(at, 2, h2, h2, h2, h2);
                        Row(at, 3, h3, h3, h3, h3);
                        break;
                    case RD:
                        Row(at, 0, Three(p, a, b), Three(a, b, c), Three(b, c, e), Three(c, e, f));
                        Row(at, 1, Three(q, p, a), Three(p, a, b), Three(a, b, c), Three(b, c, e));
                        Row(at, 2, Three(r, q, p), Three(q, p, a), Three(p, a, b), Three(a, b, c));
                        Row(at, 3, Three(s, r, q), Three(r, q, p), Three(q, p, a), Three(p, a, b));
                        break;
                    case VR:
                        Row(at, 0, Two(a, b), Two(b, c), Two(c, e), Two(e, f));
                        Row(at, 1, Three(p, a, b), Three(a, b, c), Three(b, c, e), Three(c, e, f));
                        Row(at, 2, Three(q, p, a), Two(a, b), Two(b, c), Two(c, e));
                        Row(at, 3, Three(r, q, p), Three(p, a, b), Three(a, b, c), Three(b, c, e));
                        break;
                    case LD:
                        Row(at, 0, Three(b, c, e), Three(c, e, f), Three(e, f, g), Three(f, g, h));
                        Row(at, 1, Three(c, e, f), Three(e, f, g), Three(f, g, h), Three(g, h, k));
                        Row(at, 2, Three(e, f, g), Three(f, g, h), Three(g, h, k), Three(h, k, l));
                        Row(at, 3, Three(f, g, h), Three(g, h, k), Three(h, k, l), Three(k, l, l));
                        break;
                    case VL:
                        Row(at, 0, Two(b, c), Two(c, e), Two(e, f), Two(f, g));
                        Row(at, 1, Three(b, c, e), Three(c, e, f), Three(e, f, g), Three(f, g, h));
                        Row(at, 2, Two(c, e), Two(e, f), Two(f, g), Three(g, h, k));
                        Row(at, 3, Three(c, e, f), Three(e, f, g), Three(f, g, h), Three(h, k, l));
                        break;
                    case HD:
                        Row(at, 0, Two(p, a), Three(p, a, b), Three(a, b, c), Three(b, c, e));
                        Row(at, 1, Two(q, p), Three(q, p, a), Two(p, a), Three(p, a, b));
                        Row(at, 2, Two(r, q), Three(r, q, p), Two(q, p), Three(q, p, a));
                        Row(at, 3, Two(s, r), Three(s, r, q), Two(r, q), Three(r, q, p));
                        break;
                    default:
                        byte last = (byte)s;
                        Row(at, 0, Two(p, q), Three(p, q, r), Two(q, r), Three(q, r, s));
                        Row(at, 1, Two(q, r), Three(q, r, s), Two(r, s), Three(r, s, s));
                        Row(at, 2, Two(r, s), Three(r, s, s), last, last);
                        Row(at, 3, last, last, last, last);
                        break;
                }
            }

            void Row(int at, int row, byte a, byte b, byte c, byte e) { at += row * Stride; work[at] = a; work[at + 1] = b; work[at + 2] = c; work[at + 3] = e; }

            /// <summary>Smooths the edges between the blocks.</summary>
            void Smooth()
            {
                int ys = columns * 16, cs = columns * 8;
                for (int my = 0; my < rows; my++)
                    for (int mx = 0; mx < columns; mx++)
                    {
                        var f = perBlock[my * columns + mx];
                        if (f.Level == 0) continue;
                        int yi = (my * ys + mx) * 16, ci = (my * cs + mx) * 8;
                        for (int direction = 0; direction < 2; direction++)
                        {
                            // First the upright edges from left to right, then the level ones from top to bottom.
                            bool level = direction == 1;
                            int along = level ? 1 : ys, across = level ? ys : 1, alongC = level ? 1 : cs, acrossC = level ? cs : 1;
                            if ((level ? my : mx) > 0)
                            {
                                Edge(y, 16, f.Level + 4, f, yi, along, across, false);
                                if (!simple) { Edge(u, 8, f.Level + 4, f, ci, alongC, acrossC, false); Edge(v, 8, f.Level + 4, f, ci, alongC, acrossC, false); }
                            }
                            if (!f.Edges) continue;
                            for (int n = 4; n < 16; n += 4) Edge(y, 16, f.Level, f, yi + n * across, along, across, true);
                            if (!simple) { Edge(u, 8, f.Level, f, ci + 4 * acrossC, alongC, acrossC, true); Edge(v, 8, f.Level, f, ci + 4 * acrossC, alongC, acrossC, true); }
                        }
                    }
            }

            static int Abs(int x) { return x < 0 ? -x : x; }
            static int Signed(int x) { return x < -128 ? -128 : x > 127 ? 127 : x; }
            static int Small(int x) { return x < -16 ? -16 : x > 15 ? 15 : x; }

            void Edge(byte[] d, int n, int limit, Filter f, int i, int along, int s, bool inside)
            {
                for (; n > 0; n--, i += along)
                {
                    int p1 = d[i - 2 * s], p0 = d[i - s], q0 = d[i], q1 = d[i + s];
                    if ((Abs(p0 - q0) << 1) + (Abs(p1 - q1) >> 1) > limit) continue;
                    int a;
                    if (!simple)
                    {
                        int p3 = d[i - 4 * s], p2 = d[i - 3 * s], q2 = d[i + 2 * s], q3 = d[i + 3 * s], near = f.Inner;
                        if (Abs(p3 - p2) > near || Abs(p2 - p1) > near || Abs(p1 - p0) > near || Abs(q1 - q0) > near || Abs(q2 - q1) > near || Abs(q3 - q2) > near) continue;
                        if (Abs(p1 - p0) <= f.Variance && Abs(q1 - q0) <= f.Variance)
                        {
                            if (inside)
                            {
                                a = 3 * (q0 - p0);
                                int b1 = Small(a + 4 >> 3), b2 = Small(a + 3 >> 3), b3 = b1 + 1 >> 1;
                                d[i - 2 * s] = Clip8(p1 + b3);
                                d[i - s] = Clip8(p0 + b2);
                                d[i] = Clip8(q0 - b1);
                                d[i + s] = Clip8(q1 - b3);
                            }
                            else
                            {
                                a = Signed(3 * (q0 - p0) + Signed(p1 - q1));
                                int b1 = 27 * a + 63 >> 7, b2 = 18 * a + 63 >> 7, b3 = 9 * a + 63 >> 7;
                                d[i - 3 * s] = Clip8(p2 + b3);
                                d[i - 2 * s] = Clip8(p1 + b2);
                                d[i - s] = Clip8(p0 + b1);
                                d[i] = Clip8(q0 - b1);
                                d[i + s] = Clip8(q1 - b2);
                                d[i + 2 * s] = Clip8(q2 - b3);
                            }
                            continue;
                        }
                    }
                    a = 3 * (q0 - p0) + Signed(p1 - q1);
                    d[i - s] = Clip8(p0 + Small(a + 3 >> 3));
                    d[i] = Clip8(q0 - Small(a + 4 >> 3));
                }
            }
        }

        // ---- lossless pictures (VP8L) ----

        class Lossless
        {
            readonly byte[] d;
            int p;
            readonly int end;
            ulong bits;
            int count;

            public Lossless(byte[] d, int p, int end) { this.d = d; this.p = p; this.end = Math.Min(end, d.Length); }

            int Read(int n)
            {
                Fill(n);
                int value = (int)(bits & (1u << n) - 1);
                bits >>= n;
                count -= n;
                return value;
            }

            void Fill(int n)
            {
                while (count < n)
                {
                    if (p > end + 8) throw new InvalidDataException();
                    bits |= (ulong)(p < end ? d[p] : 0) << count;
                    p++;
                    count += 8;
                }
            }

            /// <summary>Prefix codes: short ones by table, longer ones bit by bit.</summary>
            class Codes
            {
                const int Quick = 8;
                readonly ushort[] table = new ushort[1 << Quick]; // symbol << 4 | length
                readonly int[] counts = new int[16];
                readonly ushort[] symbols;
                readonly int single = -1;

                public Codes(int only) { single = only; }

                public Codes(byte[] lengths)
                {
                    int used = 0, last = 0;
                    for (int i = 0; i < lengths.Length; i++) if (lengths[i] != 0) { counts[lengths[i]]++; used++; last = i; }
                    if (used <= 1) { single = last; return; }
                    var next = new int[16];
                    for (int l = 1, sum = 0; l < 16; l++) { next[l] = sum; sum += counts[l]; }
                    symbols = new ushort[used];
                    for (int i = 0; i < lengths.Length; i++) if (lengths[i] != 0) symbols[next[lengths[i]]++] = (ushort)i;
                    int code = 0, index = 0;
                    for (int l = 1; l < 16; l++, code <<= 1)
                    {
                        for (int k = 0; k < counts[l]; k++, code++, index++)
                        {
                            if (code >= 1 << l) throw new InvalidDataException();
                            if (l > Quick) continue;
                            int reversed = 0;
                            for (int b = 0; b < l; b++) if ((code >> b & 1) != 0) reversed |= 1 << l - 1 - b;
                            for (; reversed < 1 << Quick; reversed += 1 << l) table[reversed] = (ushort)(symbols[index] << 4 | l);
                        }
                    }
                }

                public int Next(Lossless r)
                {
                    if (single >= 0) return single;
                    r.Fill(15);
                    int entry = table[(int)(r.bits & (1 << Quick) - 1)];
                    if (entry != 0) { r.bits >>= entry & 15; r.count -= entry & 15; return entry >> 4; }
                    int code = 0, first = 0, index = 0;
                    for (int l = 1; l < 16; l++)
                    {
                        code |= (int)(r.bits & 1);
                        r.bits >>= 1;
                        r.count--;
                        int n = counts[l];
                        if (code - n < first) return symbols[index + code - first];
                        index += n;
                        first = first + n << 1;
                        code <<= 1;
                    }
                    throw new InvalidDataException();
                }
            }

            Codes ReadCodes(int size)
            {
                var lengths = new byte[size];
                if (Read(1) != 0)
                {
                    bool two = Read(1) != 0;
                    int first = Read(Read(1) != 0 ? 8 : 1);
                    if (!two) return new Codes(first);
                    int second = Read(8);
                    if (first == second) return new Codes(first);
                    lengths[first] = lengths[second] = 1;
                    return new Codes(lengths);
                }
                var codeLengths = new byte[19];
                for (int i = 0, n = 4 + Read(4); i < n; i++) codeLengths[LengthOrder[i]] = (byte)Read(3);
                var codes = new Codes(codeLengths);
                int most = size;
                if (Read(1) != 0) most = 2 + Read(2 + 2 * Read(3));
                byte previous = 8;
                for (int i = 0; i < size && most-- > 0;)
                {
                    int l = codes.Next(this);
                    if (l < 16) { lengths[i++] = (byte)l; if (l != 0) previous = (byte)l; continue; }
                    int repeat = l == 16 ? 3 + Read(2) : l == 17 ? 3 + Read(3) : 11 + Read(7);
                    while (repeat-- > 0) lengths[i++] = l == 16 ? previous : (byte)0;
                }
                return new Codes(lengths);
            }

            static int Tiles(int size, int bits) { return size + (1 << bits) - 1 >> bits; }

            int Extended(int symbol)
            {
                if (symbol < 4) return symbol + 1;
                int extra = symbol - 2 >> 1;
                return (2 + (symbol & 1) << extra) + Read(extra) + 1;
            }

            uint[] Pixels(int w, int h, bool top)
            {
                int cacheBits = Read(1) != 0 ? Read(4) : 0;
                if (cacheBits > 11) throw new InvalidDataException();
                var cache = cacheBits > 0 ? new uint[1 << cacheBits] : null;
                uint[] map = null;
                int mapBits = 0, groups = 1;
                if (top && Read(1) != 0)
                {
                    mapBits = Read(3) + 2;
                    map = Pixels(Tiles(w, mapBits), Tiles(h, mapBits), false);
                    foreach (uint m in map) groups = Math.Max(groups, (int)(m >> 8 & 0xffff) + 1);
                }
                var codes = new Codes[groups * 5];
                for (int i = 0; i < codes.Length; i++) codes[i] = ReadCodes(i % 5 == 0 ? 280 + (cache == null ? 0 : cache.Length) : i % 5 == 4 ? 40 : 256);

                var pixels = new uint[w * h];
                int at = 0, cached = 0, x = 0, y = 0, mask = map == null ? -1 : (1 << mapBits) - 1, perRow = Tiles(w, mapBits), g = 0;
                bool look = map != null;
                while (at < pixels.Length)
                {
                    if (look) g = 5 * (int)(map[(y >> mapBits) * perRow + (x >> mapBits)] >> 8 & 0xffff);
                    int green = codes[g].Next(this);
                    if (green >= 256 && green < 280)
                    {
                        int length = Extended(green - 256), code = Extended(codes[g + 4].Next(this)), distance;
                        if (code > 120) distance = code - 120;
                        else { int near = Distances[code - 1]; distance = Math.Max(1, (near >> 4) * w + 8 - (near & 15)); }
                        if (distance > at || length > pixels.Length - at) throw new InvalidDataException();
                        for (int i = 0; i < length; i++, at++) pixels[at] = pixels[at - distance];
                        x += length;
                        while (x >= w) { x -= w; y++; }
                        look = map != null;
                        continue;
                    }
                    if (green < 256)
                    {
                        uint red = (uint)codes[g + 1].Next(this), blue = (uint)codes[g + 2].Next(this), alpha = (uint)codes[g + 3].Next(this);
                        pixels[at++] = alpha << 24 | red << 16 | (uint)green << 8 | blue;
                    }
                    else
                    {
                        for (; cached < at; cached++) cache[(int)(unchecked(pixels[cached] * 0x1e35a7bd) >> 32 - cacheBits)] = pixels[cached];
                        pixels[at++] = cache[green - 280];
                    }
                    if (++x == w) { x = 0; y++; }
                    look = map != null && (x & mask) == 0;
                }
                return pixels;
            }

            public uint[] Picture(out int width, out int height)
            {
                if (Read(8) != 0x2f) throw new InvalidDataException();
                width = Read(14) + 1;
                height = Read(14) + 1;
                Read(4);
                return Plane(width, height);
            }

            struct Step { public int Type, Bits, Width; public uint[] Data; }

            /// <summary>A picture without its own header, as also used for transparency.</summary>
            public uint[] Plane(int width, int height)
            {
                if ((long)width * height > MaxPixels) throw new InvalidDataException();
                var steps = new Step[4];
                int n = 0;
                while (Read(1) != 0)
                {
                    if (n == 4) throw new InvalidDataException();
                    var s = new Step { Type = Read(2), Width = width };
                    if (s.Type < 2) { s.Bits = Read(3) + 2; s.Data = Pixels(Tiles(width, s.Bits), Tiles(height, s.Bits), false); }
                    else if (s.Type == 3)
                    {
                        int colours = Read(8) + 1;
                        s.Bits = colours <= 2 ? 3 : colours <= 4 ? 2 : colours <= 16 ? 1 : 0;
                        var table = Pixels(colours, 1, false);
                        s.Data = new uint[256];
                        for (int i = 0; i < colours; i++) s.Data[i] = i == 0 ? table[0] : Add(table[i], s.Data[i - 1]);
                        width = Tiles(width, s.Bits);
                    }
                    steps[n++] = s;
                }
                var pixels = Pixels(width, height, true);
                while (n-- > 0)
                {
                    var s = steps[n];
                    if (s.Type == 0) Predict(s, pixels, height);
                    else if (s.Type == 1) CrossColour(s, pixels, height);
                    else if (s.Type == 2) for (int i = 0; i < pixels.Length; i++) { uint g = pixels[i] >> 8 & 255; pixels[i] = Add(pixels[i], g << 16 | g); }
                    else pixels = Palette(s, pixels, height);
                }
                return pixels;
            }

            // Four bytes at once.
            static uint Add(uint a, uint b) { return (a & 0xff00ff00) + (b & 0xff00ff00) & 0xff00ff00 | (a & 0x00ff00ff) + (b & 0x00ff00ff) & 0x00ff00ff; }
            static uint Average(uint a, uint b) { return (((a ^ b) & 0xfefefefe) >> 1) + (a & b); }
            static int Part(uint a, int shift) { return (int)(a >> shift & 255); }
            static uint Clip(int x) { return (uint)(x < 0 ? 0 : x > 255 ? 255 : x); }

            static uint Guess(uint mode, uint left, uint[] d, int top)
            {
                uint r = 0;
                switch (mode)
                {
                    case 1: return left;
                    case 2: return d[top];
                    case 3: return d[top + 1];
                    case 4: return d[top - 1];
                    case 5: return Average(Average(left, d[top + 1]), d[top]);
                    case 6: return Average(left, d[top - 1]);
                    case 7: return Average(left, d[top]);
                    case 8: return Average(d[top - 1], d[top]);
                    case 9: return Average(d[top], d[top + 1]);
                    case 10: return Average(Average(left, d[top - 1]), Average(d[top], d[top + 1]));
                    case 11:
                        uint corner = d[top - 1], above = d[top];
                        int l = 0, t = 0;
                        for (int s = 0; s < 32; s += 8) { l += Math.Abs(Part(corner, s) - Part(above, s)); t += Math.Abs(Part(corner, s) - Part(left, s)); }
                        return l < t ? left : above;
                    case 12:
                        for (int s = 0; s < 32; s += 8) r |= Clip(Part(left, s) + Part(d[top], s) - Part(d[top - 1], s)) << s;
                        return r;
                    case 13:
                        uint average = Average(left, d[top]);
                        for (int s = 0; s < 32; s += 8) { int a = Part(average, s); r |= Clip(a + (a - Part(d[top - 1], s)) / 2) << s; }
                        return r;
                    default: return 0xff000000;
                }
            }

            static void Predict(Step s, uint[] d, int height)
            {
                int w = s.Width, perRow = Tiles(w, s.Bits);
                d[0] = Add(d[0], 0xff000000);
                for (int x = 1; x < w; x++) d[x] = Add(d[x], d[x - 1]);
                for (int y = 1, i = w; y < height; y++)
                {
                    d[i] = Add(d[i], d[i - w]);
                    i++;
                    int row = (y >> s.Bits) * perRow;
                    for (int x = 1; x < w; x++, i++) d[i] = Add(d[i], Guess(s.Data[row + (x >> s.Bits)] >> 8 & 15, d[i - 1], d, i - w));
                }
            }

            static void CrossColour(Step s, uint[] d, int height)
            {
                int perRow = Tiles(s.Width, s.Bits);
                for (int y = 0, i = 0; y < height; y++)
                    for (int x = 0; x < s.Width; x++, i++)
                    {
                        uint t = s.Data[(y >> s.Bits) * perRow + (x >> s.Bits)], c = d[i];
                        int green = (sbyte)(c >> 8), red = (int)(c >> 16) + ((sbyte)t * green >> 5) & 255;
                        int blue = (int)c + ((sbyte)(t >> 8) * green >> 5) + ((sbyte)(t >> 16) * (sbyte)red >> 5) & 255;
                        d[i] = c & 0xff00ff00 | (uint)red << 16 | (uint)blue;
                    }
            }

            static uint[] Palette(Step s, uint[] d, int height)
            {
                var result = new uint[s.Width * height];
                int perRow = Tiles(s.Width, s.Bits), size = 8 >> s.Bits, inTile = (1 << s.Bits) - 1, mask = (1 << size) - 1;
                for (int y = 0, i = 0; y < height; y++)
                    for (int x = 0; x < s.Width; x++, i++)
                        result[i] = s.Data[(d[y * perRow + (x >> s.Bits)] >> 8 & 255) >> (x & inTile) * size & (uint)mask];
                return result;
            }
        }

        // ---- tables of the standards ----

        static readonly int[] Bands = { 0, 1, 2, 3, 6, 4, 5, 6, 6, 6, 6, 6, 6, 6, 6, 7, 0 }, Zigzag = { 0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15 };
        static readonly int[] LengthOrder = { 17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
        static readonly int[][] Categories = { new[] { 173, 148, 140 }, new[] { 176, 155, 140, 135 }, new[] { 180, 157, 141, 134, 130 }, new[] { 254, 254, 243, 230, 196, 177, 153, 140, 133, 130, 129 } };
        static readonly int[] QuantDc = {
            4,5,6,7,8,9,10,10,11,12,13,14,15,16,17,17,18,19,20,20,21,21,22,22,23,23,24,25,25,26,27,28,
            29,30,31,32,33,34,35,36,37,37,38,39,40,41,42,43,44,45,46,46,47,48,49,50,51,52,53,54,55,56,57,58,
            59,60,61,62,63,64,65,66,67,68,69,70,71,72,73,74,75,76,76,77,78,79,80,81,82,83,84,85,86,87,88,89,
            91,93,95,96,98,100,101,102,104,106,108,110,112,114,116,118,122,124,126,128,130,132,134,136,138,140,143,145,148,151,154,157,
        }, QuantAc = {
            4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31,32,33,34,35,
            36,37,38,39,40,41,42,43,44,45,46,47,48,49,50,51,52,53,54,55,56,57,58,60,62,64,66,68,70,72,74,76,
            78,80,82,84,86,88,90,92,94,96,98,100,102,104,106,108,110,112,114,116,119,122,125,128,131,134,137,140,143,146,149,152,
            155,158,161,164,167,170,173,177,181,185,189,193,197,201,205,209,213,217,221,225,229,234,239,245,249,254,259,264,269,274,279,284,
        };
        static readonly byte[] Distances = {
            24,7,23,25,40,6,39,41,22,26,38,42,56,5,55,57,21,27,54,58,37,43,72,4,71,73,20,28,53,59,
            70,74,36,44,88,69,75,52,60,3,87,89,19,29,86,90,35,45,68,76,85,91,51,61,104,2,103,105,18,30,
            102,106,34,46,84,92,67,77,101,107,50,62,120,1,119,121,83,93,17,31,100,108,66,78,118,122,33,47,117,123,
            49,63,99,109,82,94,0,116,124,65,79,16,32,98,110,48,115,125,81,95,64,114,126,97,111,80,113,127,96,112,
        }, ModeProbabilities = {
            231,120,48,89,115,113,120,152,112,152,179,64,126,170,118,46,70,95,175,69,143,80,85,82,72,155,103,56,58,10,171,218,189,17,13,152,114,26,17,163,44,195,21,10,173,
            121,24,80,195,26,62,44,64,85,144,71,10,38,171,213,144,34,26,170,46,55,19,136,160,33,206,71,63,20,8,114,114,208,12,9,226,81,40,11,96,182,84,29,16,36,
            134,183,89,137,98,101,106,165,148,72,187,100,130,157,111,32,75,80,66,102,167,99,74,62,40,234,128,41,53,9,178,241,141,26,8,107,74,43,26,146,73,166,49,23,157,
            65,38,105,160,51,52,31,115,128,104,79,12,27,217,255,87,17,7,87,68,71,44,114,51,15,186,23,47,41,14,110,182,183,21,17,194,66,45,25,102,197,189,23,18,22,
            88,88,147,150,42,46,45,196,205,43,97,183,117,85,38,35,179,61,39,53,200,87,26,21,43,232,171,56,34,51,104,114,102,29,93,77,39,28,85,171,58,165,90,98,64,
            34,22,116,206,23,34,43,166,73,107,54,32,26,51,1,81,43,31,68,25,106,22,64,171,36,225,114,34,19,21,102,132,188,16,76,124,62,18,78,95,85,57,50,48,51,
            193,101,35,159,215,111,89,46,111,60,148,31,172,219,228,21,18,111,112,113,77,85,179,255,38,120,114,40,42,1,196,245,209,10,25,109,88,43,29,140,166,213,37,43,154,
            61,63,30,155,67,45,68,1,209,100,80,8,43,154,1,51,26,71,142,78,78,16,255,128,34,197,171,41,40,5,102,211,183,4,1,221,51,50,17,168,209,192,23,25,82,
            138,31,36,171,27,166,38,44,229,67,87,58,169,82,115,26,59,179,63,59,90,180,59,166,93,73,154,40,40,21,116,143,209,34,39,175,47,15,16,183,34,223,49,45,183,
            46,17,33,183,6,98,15,32,183,57,46,22,24,128,1,54,17,37,65,32,73,115,28,128,23,128,205,40,3,9,115,51,192,18,6,223,87,37,9,115,59,77,64,21,47,
            104,55,44,218,9,54,53,130,226,64,90,70,205,40,41,23,26,57,54,57,112,184,5,41,38,166,213,30,34,26,133,152,116,10,32,134,39,19,53,221,26,114,32,73,255,
            31,9,65,234,2,15,1,118,73,75,32,12,51,192,255,160,43,51,88,31,35,67,102,85,55,186,85,56,21,23,111,59,205,45,37,192,55,38,70,124,73,102,1,34,98,
            125,98,42,88,104,85,117,175,82,95,84,53,89,128,100,113,101,45,75,79,123,47,51,128,81,171,1,57,17,5,71,102,57,53,41,49,38,33,13,121,57,73,26,1,85,
            41,10,67,138,77,110,90,47,114,115,21,2,10,102,255,166,23,6,101,29,16,10,85,128,101,196,26,57,18,10,102,102,213,34,20,43,117,20,15,36,163,128,68,1,26,
            102,61,71,37,34,53,31,243,192,69,60,71,38,73,119,28,222,37,68,45,128,34,1,47,11,245,171,62,17,19,70,146,85,55,62,70,37,43,37,154,100,163,85,160,1,
            63,9,92,136,28,64,32,201,85,75,15,9,9,64,255,184,119,16,86,6,28,5,64,255,25,248,1,56,8,17,132,137,255,55,116,128,58,15,20,82,135,57,26,121,40,
            164,50,31,137,154,133,25,35,218,51,103,44,131,131,123,31,6,158,86,40,64,135,148,224,45,183,128,22,26,17,131,240,154,14,1,209,45,16,21,91,64,222,7,1,197,
            56,21,39,155,60,138,23,102,213,83,12,13,54,192,255,68,47,28,85,26,85,85,128,128,32,146,171,18,11,7,63,144,171,4,4,246,35,27,10,146,174,171,12,26,128,
            190,80,35,99,180,80,126,54,45,85,126,47,87,176,51,41,20,32,101,75,128,139,118,146,116,128,85,56,41,15,176,236,85,37,9,62,71,30,17,119,118,255,17,18,138,
            101,38,60,138,55,70,43,26,142,146,36,19,30,171,255,97,27,20,138,45,61,62,219,1,81,188,64,32,41,20,117,151,142,20,21,163,112,19,12,61,195,128,48,4,24,
        };
        static readonly byte[] UpdateProbabilities = {
            255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            176,246,255,255,255,255,255,255,255,255,255,223,241,252,255,255,255,255,255,255,255,255,249,253,253,255,255,255,255,255,255,255,255,
            255,244,252,255,255,255,255,255,255,255,255,234,254,254,255,255,255,255,255,255,255,255,253,255,255,255,255,255,255,255,255,255,255,
            255,246,254,255,255,255,255,255,255,255,255,239,253,254,255,255,255,255,255,255,255,255,254,255,254,255,255,255,255,255,255,255,255,
            255,248,254,255,255,255,255,255,255,255,255,251,255,254,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,253,254,255,255,255,255,255,255,255,255,251,254,254,255,255,255,255,255,255,255,255,254,255,254,255,255,255,255,255,255,255,255,
            255,254,253,255,254,255,255,255,255,255,255,250,255,254,255,254,255,255,255,255,255,255,254,255,255,255,255,255,255,255,255,255,255,
            255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            217,255,255,255,255,255,255,255,255,255,255,225,252,241,253,255,255,254,255,255,255,255,234,250,241,250,253,255,253,254,255,255,255,
            255,254,255,255,255,255,255,255,255,255,255,223,254,254,255,255,255,255,255,255,255,255,238,253,254,254,255,255,255,255,255,255,255,
            255,248,254,255,255,255,255,255,255,255,255,249,254,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,253,255,255,255,255,255,255,255,255,255,247,254,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,253,254,255,255,255,255,255,255,255,255,252,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,254,254,255,255,255,255,255,255,255,255,253,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,254,253,255,255,255,255,255,255,255,255,250,255,255,255,255,255,255,255,255,255,255,254,255,255,255,255,255,255,255,255,255,255,
            255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            186,251,250,255,255,255,255,255,255,255,255,234,251,244,254,255,255,255,255,255,255,255,251,251,243,253,254,255,254,255,255,255,255,
            255,253,254,255,255,255,255,255,255,255,255,236,253,254,255,255,255,255,255,255,255,255,251,253,253,254,254,255,255,255,255,255,255,
            255,254,254,255,255,255,255,255,255,255,255,254,254,254,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,254,255,255,255,255,255,255,255,255,255,254,254,255,255,255,255,255,255,255,255,255,254,255,255,255,255,255,255,255,255,255,255,
            255,255,255,255,255,255,255,255,255,255,255,254,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            248,255,255,255,255,255,255,255,255,255,255,250,254,252,254,255,255,255,255,255,255,255,248,254,249,253,255,255,255,255,255,255,255,
            255,253,253,255,255,255,255,255,255,255,255,246,253,253,255,255,255,255,255,255,255,255,252,254,251,254,254,255,255,255,255,255,255,
            255,254,252,255,255,255,255,255,255,255,255,248,254,253,255,255,255,255,255,255,255,255,253,255,254,254,255,255,255,255,255,255,255,
            255,251,254,255,255,255,255,255,255,255,255,245,251,254,255,255,255,255,255,255,255,255,253,253,254,255,255,255,255,255,255,255,255,
            255,251,253,255,255,255,255,255,255,255,255,252,253,254,255,255,255,255,255,255,255,255,255,254,255,255,255,255,255,255,255,255,255,
            255,252,255,255,255,255,255,255,255,255,255,249,255,254,255,255,255,255,255,255,255,255,255,255,254,255,255,255,255,255,255,255,255,
            255,255,253,255,255,255,255,255,255,255,255,250,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
            255,255,255,255,255,255,255,255,255,255,255,254,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,255,
        }, DefaultProbabilities = {
            128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,
            253,136,254,255,228,219,128,128,128,128,128,189,129,242,255,227,213,255,219,128,128,128,106,126,227,252,214,209,255,255,128,128,128,
            1,98,248,255,236,226,255,255,128,128,128,181,133,238,254,221,234,255,154,128,128,128,78,134,202,247,198,180,255,219,128,128,128,
            1,185,249,255,243,255,128,128,128,128,128,184,150,247,255,236,224,128,128,128,128,128,77,110,216,255,236,230,128,128,128,128,128,
            1,101,251,255,241,255,128,128,128,128,128,170,139,241,252,236,209,255,255,128,128,128,37,116,196,243,228,255,255,255,128,128,128,
            1,204,254,255,245,255,128,128,128,128,128,207,160,250,255,238,128,128,128,128,128,128,102,103,231,255,211,171,128,128,128,128,128,
            1,152,252,255,240,255,128,128,128,128,128,177,135,243,255,234,225,128,128,128,128,128,80,129,211,255,194,224,128,128,128,128,128,
            1,1,255,128,128,128,128,128,128,128,128,246,1,255,128,128,128,128,128,128,128,128,255,128,128,128,128,128,128,128,128,128,128,
            198,35,237,223,193,187,162,160,145,155,62,131,45,198,221,172,176,220,157,252,221,1,68,47,146,208,149,167,221,162,255,223,128,
            1,149,241,255,221,224,255,255,128,128,128,184,141,234,253,222,220,255,199,128,128,128,81,99,181,242,176,190,249,202,255,255,128,
            1,129,232,253,214,197,242,196,255,255,128,99,121,210,250,201,198,255,202,128,128,128,23,91,163,242,170,187,247,210,255,255,128,
            1,200,246,255,234,255,128,128,128,128,128,109,178,241,255,231,245,255,255,128,128,128,44,130,201,253,205,192,255,255,128,128,128,
            1,132,239,251,219,209,255,165,128,128,128,94,136,225,251,218,190,255,255,128,128,128,22,100,174,245,186,161,255,199,128,128,128,
            1,182,249,255,232,235,128,128,128,128,128,124,143,241,255,227,234,128,128,128,128,128,35,77,181,251,193,211,255,205,128,128,128,
            1,157,247,255,236,231,255,255,128,128,128,121,141,235,255,225,227,255,255,128,128,128,45,99,188,251,195,217,255,224,128,128,128,
            1,1,251,255,213,255,128,128,128,128,128,203,1,248,255,255,128,128,128,128,128,128,137,1,177,255,224,255,128,128,128,128,128,
            253,9,248,251,207,208,255,192,128,128,128,175,13,224,243,193,185,249,198,255,255,128,73,17,171,221,161,179,236,167,255,234,128,
            1,95,247,253,212,183,255,255,128,128,128,239,90,244,250,211,209,255,255,128,128,128,155,77,195,248,188,195,255,255,128,128,128,
            1,24,239,251,218,219,255,205,128,128,128,201,51,219,255,196,186,128,128,128,128,128,69,46,190,239,201,218,255,228,128,128,128,
            1,191,251,255,255,128,128,128,128,128,128,223,165,249,255,213,255,128,128,128,128,128,141,124,248,255,255,128,128,128,128,128,128,
            1,16,248,255,255,128,128,128,128,128,128,190,36,230,255,236,255,128,128,128,128,128,149,1,255,128,128,128,128,128,128,128,128,
            1,226,255,128,128,128,128,128,128,128,128,247,192,255,128,128,128,128,128,128,128,128,240,128,255,128,128,128,128,128,128,128,128,
            1,134,252,255,255,128,128,128,128,128,128,213,62,250,255,255,128,128,128,128,128,128,55,93,255,128,128,128,128,128,128,128,128,
            128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,128,
            202,24,213,235,186,191,220,160,240,175,255,126,38,182,232,169,184,228,174,255,187,128,61,46,138,219,151,178,240,170,255,216,128,
            1,112,230,250,199,191,247,159,255,255,128,166,109,228,252,211,215,255,174,128,128,128,39,77,162,232,172,180,245,178,255,255,128,
            1,52,220,246,198,199,249,220,255,255,128,124,74,191,243,183,193,250,221,255,255,128,24,71,130,219,154,170,243,182,255,255,128,
            1,182,225,249,219,240,255,224,128,128,128,149,150,226,252,216,205,255,171,128,128,128,28,108,170,242,183,194,254,223,255,255,128,
            1,81,230,252,204,203,255,192,128,128,128,123,102,209,247,188,196,255,233,128,128,128,20,95,153,243,164,173,255,203,128,128,128,
            1,222,248,255,216,213,128,128,128,128,128,168,175,246,252,235,205,255,255,128,128,128,47,116,215,255,211,212,255,255,128,128,128,
            1,121,236,253,212,214,255,255,128,128,128,141,84,213,252,201,202,255,219,128,128,128,42,80,160,240,162,185,255,205,128,128,128,
            1,1,255,128,128,128,128,128,128,128,128,244,1,255,128,128,128,128,128,128,128,128,238,1,255,128,128,128,128,128,128,128,128,
        };
    }
}
