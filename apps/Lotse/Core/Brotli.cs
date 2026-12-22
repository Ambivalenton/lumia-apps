using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Lotse.Core
{
    /// <summary>Unpacks Brotli data (RFC 7932), which modern fonts are packed with.</summary>
    class Brotli
    {
        /// <summary>The words that every Brotli decoder knows, 122784 bytes.</summary>
        static byte[] words;

        readonly byte[] input;
        int position, end, bits;
        uint hold;
        byte[] output;
        int length;

        Brotli(byte[] input, int start, int count, int size) { this.input = input; position = start; end = start + count; output = new byte[Math.Max(size, 1024)]; }

        /// <summary>Throws InvalidDataException when the data is broken. "size" is what to expect, "limit" ends attempts to fill the memory.</summary>
        public static byte[] Decode(byte[] input, int start, int count, int size, int limit, Func<byte[]> dictionary)
        {
            if (words == null) words = dictionary();
            var b = new Brotli(input, start, count, size);
            b.Run(limit);
            if (b.output.Length != b.length) Array.Resize(ref b.output, b.length);
            return b.output;
        }

        // ---- bits ----

        void Fill()
        {
            while (bits <= 24)
            {
                // Zeros behind the end, but not for long.
                if (position < end) hold |= (uint)input[position] << bits; else if (position > end + 8) throw new InvalidDataException();
                position++;
                bits += 8;
            }
        }

        int Bits(int n)
        {
            if (n == 0) return 0;
            if (n > 16) { int low = Bits(16); return low | Bits(n - 16) << 16; }
            if (bits < n) Fill();
            int v = (int)(hold & (1u << n) - 1);
            hold >>= n;
            bits -= n;
            return v;
        }

        // ---- prefix codes ----

        sealed class Code
        {
            const int Fast = 9;
            readonly short[] quick = new short[1 << Fast]; // symbol * 16 + length, 0 for longer codes
            readonly ushort[] symbols;
            readonly int[] counts = new int[16];
            readonly int only = -1;

            public Code(int symbol) { only = symbol; }

            public Code(byte[] lengths, int size)
            {
                var next = new int[16];
                int used = 0, last = 0;
                for (int i = 0; i < size; i++) if (lengths[i] != 0) { counts[lengths[i]]++; used++; last = i; }
                if (used <= 1) { only = last; return; }
                symbols = new ushort[used];
                var offsets = new int[16];
                for (int i = 1; i < 15; i++) { offsets[i + 1] = offsets[i] + counts[i]; next[i + 1] = next[i] + counts[i] << 1; }
                for (int i = 0; i < size; i++)
                {
                    int n = lengths[i];
                    if (n == 0) continue;
                    symbols[offsets[n]++] = (ushort)i;
                    int code = next[n]++;
                    if (n > Fast) continue;
                    int turned = 0;
                    for (int b = 0; b < n; b++) turned |= (code >> b & 1) << n - 1 - b;
                    for (; turned < 1 << Fast; turned += 1 << n) quick[turned] = (short)(i << 4 | n);
                }
            }

            public int Read(Brotli b)
            {
                if (only >= 0) return only;
                if (b.bits < 15) b.Fill();
                int hit = quick[b.hold & (1 << Fast) - 1];
                if (hit != 0) { b.hold >>= hit & 15; b.bits -= hit & 15; return hit >> 4; }
                int code = 0, first = 0, index = 0;
                for (int n = 1; n < 16; n++)
                {
                    code |= (int)(b.hold >> n - 1 & 1);
                    int count = counts[n];
                    if (code - count < first) { b.hold >>= n; b.bits -= n; return symbols[index + code - first]; }
                    index += count;
                    first = first + count << 1;
                    code <<= 1;
                }
                throw new InvalidDataException();
            }
        }

        static readonly byte[] lengthOrder = { 1, 2, 3, 4, 0, 5, 17, 6, 16, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
        static readonly byte[] lengthBits = { 2, 2, 2, 3, 2, 2, 2, 4, 2, 2, 2, 3, 2, 2, 2, 4 }, lengthValue = { 0, 4, 3, 2, 0, 4, 3, 1, 0, 4, 3, 2, 0, 4, 3, 5 };

        Code ReadCode(int alphabet)
        {
            var lengths = new byte[alphabet];
            int skip = Bits(2);
            if (skip == 1)
            {
                int width = 0, count = Bits(2) + 1;
                while (alphabet - 1 >> width != 0) width++;
                var s = new int[count];
                for (int i = 0; i < count; i++) { s[i] = Bits(width); if (s[i] >= alphabet) throw new InvalidDataException(); }
                if (count == 1) return new Code(s[0]);
                var shape = count == 2 ? new byte[] { 1, 1 } : count == 3 ? new byte[] { 1, 2, 2 } : Bits(1) == 0 ? new byte[] { 2, 2, 2, 2 } : new byte[] { 1, 2, 3, 3 };
                for (int i = 0; i < count; i++) { if (lengths[s[i]] != 0) throw new InvalidDataException(); lengths[s[i]] = shape[i]; }
                return new Code(lengths, alphabet);
            }
            var first = new byte[18];
            int space = 32, codes = 0;
            for (int i = skip; i < 18 && space > 0; i++)
            {
                if (bits < 4) Fill();
                int k = (int)(hold & 15);
                hold >>= lengthBits[k];
                bits -= lengthBits[k];
                int n = first[lengthOrder[i]] = lengthValue[k];
                if (n != 0) { space -= 32 >> n; codes++; }
            }
            if (codes != 1 && space != 0) throw new InvalidDataException();
            var code = new Code(first, 18);
            int at = 0, repeat = 0, repeated = 0;
            byte previous = 8;
            space = 32768;
            while (at < alphabet && space > 0)
            {
                int n = code.Read(this);
                if (n < 16)
                {
                    repeat = 0;
                    lengths[at++] = (byte)n;
                    if (n != 0) { previous = (byte)n; space -= 32768 >> n; }
                    continue;
                }
                byte value = n == 16 ? previous : (byte)0;
                if (repeated != value) { repeat = 0; repeated = value; }
                int old = repeat, extra = n - 14;
                if (repeat > 0) repeat = repeat - 2 << extra;
                repeat += Bits(extra) + 3;
                int more = repeat - old;
                if (at + more > alphabet) throw new InvalidDataException();
                for (int i = 0; i < more; i++) lengths[at++] = value;
                if (value != 0) space -= more << 15 - value;
            }
            if (space != 0) throw new InvalidDataException();
            return new Code(lengths, alphabet);
        }

        int Count()
        {
            if (Bits(1) == 0) return 1;
            int n = Bits(3);
            return 1 + (1 << n) + Bits(n);
        }

        byte[] ContextMap(int size, out int trees)
        {
            var map = new byte[size];
            trees = Count();
            if (trees == 1) return map;
            int runs = Bits(1) == 0 ? 0 : Bits(4) + 1;
            var code = ReadCode(trees + runs);
            for (int i = 0; i < size;)
            {
                int s = code.Read(this);
                if (s == 0) i++;
                else if (s <= runs) { i += (1 << s) + Bits(s); if (i > size) throw new InvalidDataException(); }
                else map[i++] = (byte)(s - runs);
            }
            if (Bits(1) == 0) return map;
            var recent = new byte[256];
            for (int i = 0; i < 256; i++) recent[i] = (byte)i;
            for (int i = 0; i < size; i++)
            {
                int k = map[i];
                byte v = map[i] = recent[k];
                for (; k > 0; k--) recent[k] = recent[k - 1];
                recent[0] = v;
            }
            return map;
        }

        // ---- the blocks of one kind: literals, commands or distances ----

        static readonly int[] blockBase = { 1, 5, 9, 13, 17, 25, 33, 41, 49, 65, 81, 97, 113, 145, 177, 209, 241, 305, 369, 497, 753, 1265, 2289, 4337, 8433, 16625 };
        static readonly byte[] blockBits = { 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 6, 6, 7, 8, 9, 10, 11, 12, 13, 24 };

        sealed class Blocks
        {
            readonly Brotli b;
            readonly Code types, sizes;
            public readonly int Kinds;
            public int Type, Left = 1 << 28;
            int before = 1;

            public Blocks(Brotli b)
            {
                this.b = b;
                Kinds = b.Count();
                if (Kinds < 2) return;
                types = b.ReadCode(Kinds + 2);
                sizes = b.ReadCode(26);
                Size();
            }

            void Size() { int s = sizes.Read(b); Left = blockBase[s] + b.Bits(blockBits[s]); }

            public void Next()
            {
                if (Kinds < 2) { Left = 1 << 28; return; }
                int s = types.Read(b), type = s == 0 ? before : s == 1 ? Type + 1 : s - 2;
                if (type >= Kinds) type -= Kinds;
                before = Type;
                Type = type;
                Size();
            }
        }

        // ---- data ----

        static readonly byte[] insertFrom = { 0, 0, 0, 0, 8, 8, 0, 16, 8, 16, 16 }, copyFrom = { 0, 8, 0, 8, 0, 8, 16, 0, 16, 8, 16 };
        static readonly int[] insertBase = { 0, 1, 2, 3, 4, 5, 6, 8, 10, 14, 18, 26, 34, 50, 66, 98, 130, 194, 322, 578, 1090, 2114, 6210, 22594 };
        static readonly byte[] insertBits = { 0, 0, 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 7, 8, 9, 10, 12, 14, 24 };
        static readonly int[] copyBase = { 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 14, 18, 22, 30, 38, 54, 70, 102, 134, 198, 326, 582, 1094, 2118 };
        static readonly byte[] copyBits = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 7, 8, 9, 10, 24 };
        static readonly byte[] ringIndex = { 3, 2, 1, 0, 3, 3, 3, 3, 3, 3, 2, 2, 2, 2, 2, 2 };
        static readonly sbyte[] ringOffset = { 0, 0, 0, 0, -1, 1, -2, 2, -3, 3, -1, 1, -2, 2, -3, 3 };

        // How a literal depends on the two bytes before it.
        static readonly byte[] text0 = Table(new byte[] { 0,0,0,0,0,0,0,0,0,4,4,0,0,4,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,8,12,16,12,12,20,12,16,24,28,12,12,32,12,36,12,44,44,44,44,44,44,44,44,44,44,32,32,24,40,28,12,12,48,52,52,52,48,52,52,52,48,52,52,52,52,52,48,52,52,52,52,52,48,52,52,52,52,52,24,12,28,12,12,12,56,60,60,60,56,60,60,60,56,60,60,60,60,60,56,60,60,60,60,60,56,60,60,60,60,60,24,12,28,12,0 }, i => i < 192 ? i & 1 : 2 + (i & 1));
        static readonly byte[] text1 = Table(null, i => i < 33 ? 0 : i < 48 ? 1 : i < 58 ? 2 : i < 65 ? 1 : i < 91 ? 2 : i < 97 ? 1 : i < 123 ? 3 : i < 127 ? 1 : i < 224 ? 0 : 2);
        static readonly byte[] number = Table(null, i => i == 0 ? 0 : i < 16 ? 1 : i < 64 ? 2 : i < 128 ? 3 : i < 192 ? 4 : i < 240 ? 5 : i < 255 ? 6 : 7);

        static byte[] Table(byte[] start, Func<int, int> rest)
        {
            var t = new byte[256];
            for (int i = 0; i < 256; i++) t[i] = start != null && i < start.Length ? start[i] : (byte)rest(i);
            return t;
        }

        void Room(int more, int limit)
        {
            if (more < 0 || length + (long)more > limit) throw new InvalidDataException();
            if (length + more > output.Length) Array.Resize(ref output, (int)Math.Min(limit, Math.Max(length + (long)more, output.Length * 2L)));
        }

        void Run(int limit)
        {
            int window = 16;
            if (Bits(1) != 0)
            {
                int n = Bits(3);
                if (n != 0) window = 17 + n;
                else { n = Bits(3); if (n == 1) throw new InvalidDataException(); window = n == 0 ? 17 : 8 + n; }
            }
            int far = (1 << window) - 16;
            var ring = new[] { 16, 15, 11, 4 };
            int newest = 3;
            while (true)
            {
                bool last = Bits(1) != 0;
                if (last && Bits(1) != 0) return;
                int nibbles = Bits(2);
                if (nibbles == 3)
                {
                    if (last || Bits(1) != 0) throw new InvalidDataException();
                    int n = Bits(2), skip = n == 0 ? 0 : Bits(n * 8) + 1;
                    Align();
                    position += skip;
                    continue;
                }
                int left = Bits(16 + nibbles * 4) + 1;
                Room(left, limit);
                if (!last && Bits(1) != 0)
                {
                    Align();
                    if (position + left > end) throw new InvalidDataException();
                    Array.Copy(input, position, output, length, left);
                    position += left;
                    length += left;
                    continue;
                }
                Data(length + left, far, ring, ref newest, limit);
                if (last) return;
            }
        }

        /// <summary>Goes on with the next whole byte.</summary>
        void Align() { position -= bits / 8; bits = 0; hold = 0; }

        void Data(int stop, int far, int[] ring, ref int newest, int limit)
        {
            Blocks literals = new Blocks(this), commands = new Blocks(this), distances = new Blocks(this);
            int postfix = Bits(2), direct = Bits(4) << postfix, mask = (1 << postfix) - 1;
            var modes = new int[literals.Kinds];
            for (int i = 0; i < modes.Length; i++) modes[i] = Bits(2);
            int literalTrees, distanceTrees;
            var literalMap = ContextMap(literals.Kinds * 64, out literalTrees);
            var distanceMap = ContextMap(distances.Kinds * 4, out distanceTrees);
            var literalCodes = Codes(literalTrees, 256);
            var commandCodes = Codes(commands.Kinds, 704);
            var distanceCodes = Codes(distanceTrees, 16 + direct + (48 << postfix));

            while (length < stop)
            {
                if (commands.Left-- == 0) { commands.Next(); commands.Left--; }
                int s = commandCodes[commands.Type].Read(this), range = s >> 6;
                int insert = insertFrom[range] + (s >> 3 & 7), copy = copyFrom[range] + (s & 7);
                int inserted = insertBase[insert] + Bits(insertBits[insert]), copied = copyBase[copy] + Bits(copyBits[copy]);
                if (inserted > stop - length) throw new InvalidDataException();
                for (; inserted > 0; inserted--)
                {
                    if (literals.Left-- == 0) { literals.Next(); literals.Left--; }
                    int p1 = length > 0 ? output[length - 1] : 0, p2 = length > 1 ? output[length - 2] : 0, context;
                    switch (modes[literals.Type])
                    {
                        case 0: context = p1 & 63; break;
                        case 1: context = p1 >> 2; break;
                        case 2: context = text0[p1] | text1[p2]; break;
                        default: context = number[p1] << 3 | number[p2]; break;
                    }
                    output[length++] = (byte)literalCodes[literalMap[literals.Type * 64 + context]].Read(this);
                }
                if (length >= stop) return;

                int distance, code = 0;
                if (range >= 2)
                {
                    if (distances.Left-- == 0) { distances.Next(); distances.Left--; }
                    code = distanceCodes[distanceMap[distances.Type * 4 + Math.Min(copied, 5) - 2]].Read(this);
                }
                if (code < 16) distance = ring[newest + 1 + ringIndex[code] & 3] + ringOffset[code];
                else if (code < 16 + direct) distance = code - 15;
                else
                {
                    code -= direct + 16;
                    int high = code >> postfix, extra = 1 + (high >> 1);
                    distance = ((2 + (high & 1) << extra) - 4 + Bits(extra) << postfix) + (code & mask) + direct + 1;
                    code = 16;
                }
                if (distance <= 0) throw new InvalidDataException();
                int most = Math.Min(far, length);
                if (distance > most) { Word(copied, distance - most - 1, limit); continue; }
                if (code != 0) { newest = newest + 1 & 3; ring[newest] = distance; }
                if (copied > stop - length) throw new InvalidDataException();
                for (int from = length - distance; copied > 0; copied--) output[length++] = output[from++];
            }
        }

        Code[] Codes(int count, int alphabet) { var c = new Code[count]; for (int i = 0; i < count; i++) c[i] = ReadCode(alphabet); return c; }

        // ---- the built-in words ----

        static readonly byte[] wordBits = { 0, 0, 0, 0, 10, 10, 11, 11, 10, 10, 10, 10, 10, 9, 9, 8, 7, 7, 8, 7, 7, 6, 6, 5, 5 };
        // In front, change, behind. Changes: 1 to 9 leave out the last letters, 10 and 11 make the first or all letters large, 12 to 20 leave out the first letters.
        static readonly string[] changes = (
            "|0|~|0| ~ |0| ~|12|~|10| ~|0| the ~ |0|~s |0| ~|0| of ~|10|~|0| and ~|13|~|1|~, |0| ~|0|, ~ |10| ~|0| in ~|0| to ~e |0| ~|0|\"~|0|.~|0|\">~|0|\n~|3|~|" +
            "0|]~|0| for ~|14|~|2|~|0| a ~|0| that ~ |10|~|0|. ~.|0|~ |0|, ~|15|~|0| with ~|0|'~|0| from ~|0| by ~|16|~|17|~ the |0|~|4|~|0|. The ~|11|~|0| on ~|0|" +
            " as ~|0| is ~|7|~|1|ing ~|0|\n\t~|0|:~ |0|. ~|0|ed ~|20|~|18|~|6|~|0|(~|10|, ~|8|~|0| at ~|0|ly ~ the |0| of ~|5|~|9|~ |10|, ~|10|\"~.|0|(~|11| ~|10|" +
            "\">~|0|=\"~ |0|.~.com/|0|~ the |0| of the ~|10|'~|0|. This ~|0|,~.|0| ~|10|(~|10|.~|0| not ~ |0|=\"~|0|er ~ |11| ~|0|al ~ |11|~|0|='~|11|\"~|10|. ~ |0" +
            "|(~|0|ful ~ |10|. ~|0|ive ~|0|less ~|11|'~|0|est ~ |10|.~|11|\">~ |0|='~|10|,~|0|ize ~|11|.~\u00c2\u00a0|0|~ |0|,~|10|=\"~|11|=\"~|0|ous ~|11|, ~|10|=" +
            "'~ |10|,~ |11|=\"~ |11|, ~|11|,~|11|(~|11|. ~ |11|.~|11|='~ |11|. ~ |10|=\"~ |11|='~ |10|='").Split('~');

        void Word(int size, int number, int limit)
        {
            if (size < 4 || size > 24) throw new InvalidDataException();
            int start = 0;
            for (int i = 4; i < size; i++) start += i << wordBits[i];
            start += (number & (1 << wordBits[size]) - 1) * size;
            int change = number >> wordBits[size];
            if (change >= changes.Length) throw new InvalidDataException();
            var parts = changes[change].Split('|');
            int kind = int.Parse(parts[1]), stop = start + size;
            Room(size + 32, limit + 64);
            foreach (char c in parts[0]) output[length++] = (byte)c;
            if (kind > 0 && kind < 10) stop -= kind; else if (kind > 11) start += kind - 11;
            int at = length;
            for (int i = start; i < stop; i++) output[length++] = words[i];
            for (int i = at; i < length && (kind == 11 || kind == 10 && i == at);)
            {
                byte c = output[i];
                if (c < 0xC0) { if (c >= 'a' && c <= 'z') output[i] ^= 32; i++; }
                else if (c < 0xE0) { output[i + 1] ^= 32; i += 2; }
                else { output[i + 2] ^= 5; i += 3; }
            }
            foreach (char c in parts[2]) output[length++] = (byte)c;
        }
    }
}
