using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace AiUsage;

/// <summary>Draws a QR code (ISO/IEC 18004) for a short text: bytes, error correction level M, versions 1 to 6, up to 106 bytes.</summary>
public static class QrCode
{
    private static readonly int[] EccPerBlock = { 0, 10, 16, 26, 18, 24, 16 }, Blocks = { 0, 1, 1, 1, 2, 2, 4 };

    /// <summary>The dark squares, [x, y], without the white edge of four squares that a scanner needs.</summary>
    public static bool[,] Of(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        int version = Enumerable.Range(1, 6).FirstOrDefault(v => Room(v) >= bytes.Length + 2); // 4 bits of mode and 8 of length
        if (version == 0) throw new ArgumentException("Too long for a QR code.", nameof(text));

        var bits = new List<bool>();
        void Put(int value, int count) { for (int i = count - 1; i >= 0; i--) bits.Add((value >> i & 1) == 1); }
        Put(4, 4);
        Put(bytes.Length, 8);
        foreach (byte b in bytes) Put(b, 8);
        int room = Room(version) * 8;
        Put(0, Math.Min(4, room - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        for (int pad = 0xEC; bits.Count < room; pad ^= 0xEC ^ 0x11) Put(pad, 8);
        var data = bits.Chunk(8).Select(c => (byte)c.Aggregate(0, (n, bit) => n << 1 | (bit ? 1 : 0))).ToArray();

        int size = version * 4 + 17;
        var dark = new bool[size, size];
        var isFixed = new bool[size, size];
        void Set(int x, int y, bool on) { dark[x, y] = on; isFixed[x, y] = true; }
        for (int i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        void Square(int cx, int cy, int reach)
        {
            for (int dy = -reach; dy <= reach; dy++)
                for (int dx = -reach; dx <= reach; dx++)
                    if (cx + dx >= 0 && cx + dx < size && cy + dy >= 0 && cy + dy < size)
                        Set(cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) is var d && (reach == 4 ? d != 2 && d != 4 : d != 1));
        }
        Square(3, 3, 4); Square(size - 4, 3, 4); Square(3, size - 4, 4);
        if (version > 1) Square(size - 7, size - 7, 2);
        Format(0);

        var all = WithErrorCorrection(data, version);
        int next = 0;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int v = 0; v < size; v++)
                for (int x = right; x > right - 2; x--)
                {
                    int y = (right + 1 & 2) == 0 ? size - 1 - v : v;
                    if (isFixed[x, y] || next >= all.Length * 8) continue;
                    dark[x, y] = (all[next >> 3] >> 7 - (next & 7) & 1) == 1;
                    next++;
                }
        }

        // Of the eight patterns that can be laid over the data, the one that is easiest to scan.
        int best = 0, least = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            Mask(mask); Format(mask);
            int penalty = Penalty(dark, size);
            if (penalty < least) (best, least) = (mask, penalty);
            Mask(mask);
        }
        Mask(best); Format(best);
        return dark;

        void Mask(int mask)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (!isFixed[x, y] && mask switch
                    {
                        0 => (x + y) % 2, 1 => y % 2, 2 => x % 3, 3 => (x + y) % 3, 4 => (x / 3 + y / 2) % 2,
                        5 => x * y % 2 + x * y % 3, 6 => (x * y % 2 + x * y % 3) % 2, _ => ((x + y) % 2 + x * y % 3) % 2,
                    } == 0) dark[x, y] ^= true;
        }
        void Format(int mask) // level M is 0
        {
            int rem = mask;
            for (int i = 0; i < 10; i++) rem = rem << 1 ^ (rem >> 9) * 0x537;
            int f = (mask << 10 | rem) ^ 0x5412;
            bool Bit(int i) => (f >> i & 1) == 1;
            for (int i = 0; i <= 5; i++) Set(8, i, Bit(i));
            Set(8, 7, Bit(6)); Set(8, 8, Bit(7)); Set(7, 8, Bit(8));
            for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
            for (int i = 0; i < 8; i++) Set(size - 1 - i, 8, Bit(i));
            for (int i = 8; i < 15; i++) Set(8, size - 15 + i, Bit(i));
            Set(8, size - 8, true);
        }
    }

    private static int Codewords(int version) => ((16 * version + 128) * version + 64 - (version > 1 ? 25 : 0)) / 8;
    private static int Room(int version) => Codewords(version) - EccPerBlock[version] * Blocks[version];

    private static byte[] WithErrorCorrection(byte[] data, int version)
    {
        int count = Blocks[version], ecc = EccPerBlock[version], total = Codewords(version), shorts = count - total % count, length = total / count - ecc;
        var divisor = new byte[ecc];
        divisor[^1] = 1;
        byte root = 1;
        for (int i = 0; i < ecc; i++, root = Times(root, 2))
            for (int j = 0; j < ecc; j++)
                divisor[j] = (byte)(Times(divisor[j], root) ^ (j + 1 < ecc ? divisor[j + 1] : 0));
        var blocks = new List<(byte[] Data, byte[] Ecc)>();
        for (int i = 0, at = 0; i < count; i++)
        {
            var part = data[at..(at += length + (i < shorts ? 0 : 1))];
            var rest = new byte[ecc];
            foreach (byte b in part)
            {
                byte factor = (byte)(b ^ rest[0]);
                Array.Copy(rest, 1, rest, 0, ecc - 1);
                rest[^1] = 0;
                for (int j = 0; j < ecc; j++) rest[j] ^= Times(divisor[j], factor);
            }
            blocks.Add((part, rest));
        }
        var all = new List<byte>();
        for (int i = 0; i <= length; i++) all.AddRange(blocks.Where(b => i < b.Data.Length).Select(b => b.Data[i]));
        for (int i = 0; i < ecc; i++) all.AddRange(blocks.Select(b => b.Ecc[i]));
        return all.ToArray();
    }

    private static byte Times(byte x, byte y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--) z = z << 1 ^ (z >> 7) * 0x11D ^ (y >> i & 1) * x;
        return (byte)z;
    }

    /// <summary>Counts what makes a code hard to scan: long runs, blocks of one color, and an uneven share of dark.</summary>
    private static int Penalty(bool[,] m, int size)
    {
        int sum = 0, darks = 0;
        for (int a = 0; a < size; a++)
            foreach (bool isRow in new[] { true, false })
            {
                int run = 0;
                bool was = false;
                for (int b = 0; b < size; b++)
                {
                    bool on = isRow ? m[b, a] : m[a, b];
                    run = b > 0 && on == was ? run + 1 : 1;
                    sum += run == 5 ? 3 : run > 5 ? 1 : 0;
                    was = on;
                    if (isRow && on) darks++;
                    if (isRow && a > 0 && b > 0 && on == m[b - 1, a] && on == m[b, a - 1] && on == m[b - 1, a - 1]) sum += 3;
                }
            }
        return sum + Math.Abs(darks * 20 - size * size * 10) / (size * size) * 10;
    }
}
