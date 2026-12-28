using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace MyCodex.WinForms.Forms
{
    /// <summary>
    /// Minimal zero-dependency ISO/IEC 18004 QR Code encoder (Byte mode, ECC Level M, Versions 1..10)
    /// sufficient for payment QR URLs up to 213 UTF-8 bytes.
    /// </summary>
    internal static class QrCodeRenderer
    {
        // ECC Level M table for Versions 1..10: { dataCodewords, ecPerBlock, blocksG1, dataG1, blocksG2, dataG2 }
        private static readonly int[][] VersionSpecM =
        {
            null,
            new[] { 16, 10, 1, 16, 0, 0 },     // V1  (21x21)
            new[] { 28, 16, 1, 28, 0, 0 },     // V2  (25x25)
            new[] { 44, 26, 1, 44, 0, 0 },     // V3  (29x29)
            new[] { 64, 18, 2, 32, 0, 0 },     // V4  (33x33)
            new[] { 86, 24, 2, 43, 0, 0 },     // V5  (37x37)
            new[] { 108, 16, 4, 27, 0, 0 },    // V6  (41x41)
            new[] { 124, 18, 4, 31, 0, 0 },    // V7  (45x45)
            new[] { 154, 22, 2, 38, 2, 39 },   // V8  (49x49)
            new[] { 182, 22, 3, 36, 2, 37 },   // V9  (53x53)
            new[] { 216, 26, 4, 43, 1, 44 },   // V10 (57x57)
        };

        private static readonly int[][] AlignmentCenters =
        {
            null,
            Array.Empty<int>(),
            new[] { 6, 18 },
            new[] { 6, 22 },
            new[] { 6, 26 },
            new[] { 6, 30 },
            new[] { 6, 34 },
            new[] { 6, 22, 38 },
            new[] { 6, 24, 42 },
            new[] { 6, 26, 46 },
            new[] { 6, 28, 50 },
        };

        private static readonly int[] VersionBits =
        {
            0, 0, 0, 0, 0, 0, 0,
            0x07C94, // V7
            0x085BC, // V8
            0x09A99, // V9
            0x0A4D3, // V10
        };

        // Precomputed format info bits for ECC Level M (00) with mask 0..7 (masked with 0x5412)
        private static readonly int[] FormatBitsM =
        {
            0x5412, 0x5125, 0x5E7C, 0x5B4B, 0x45F9, 0x40CE, 0x4F97, 0x4AA0
        };

        public static bool[,] Encode(string text)
        {
            if (string.IsNullOrEmpty(text)) throw new ArgumentException("QR text cannot be empty.", nameof(text));
            var payload = Encoding.UTF8.GetBytes(text);
            int version = SelectVersion(payload.Length);
            var spec = VersionSpecM[version];
            int totalData = spec[0];
            int ecPerBlock = spec[1];

            var bits = new List<int>(totalData * 8);
            AppendBits(bits, 0x4, 4); // Byte mode
            AppendBits(bits, payload.Length, version <= 9 ? 8 : 16);
            foreach (var b in payload) AppendBits(bits, b, 8);

            int maxBits = totalData * 8;
            int term = Math.Min(4, maxBits - bits.Count);
            AppendBits(bits, 0, term);
            while (bits.Count % 8 != 0) bits.Add(0);

            var dataBytes = new List<byte>(totalData);
            for (int i = 0; i < bits.Count; i += 8)
            {
                int val = 0;
                for (int j = 0; j < 8; j++) val = (val << 1) | bits[i + j];
                dataBytes.Add((byte)val);
            }
            byte[] pad = { 0xEC, 0x11 };
            int p = 0;
            while (dataBytes.Count < totalData) dataBytes.Add(pad[p++ & 1]);

            var codewords = InterleaveBlocks(dataBytes, spec[2], spec[3], spec[4], spec[5], ecPerBlock);
            int size = version * 4 + 17;
            var modules = new bool[size, size];
            var isFunc = new bool[size, size];

            DrawFunctionPatterns(modules, isFunc, version, size);
            PlaceDataBits(modules, isFunc, codewords, size);

            int bestMask = 0;
            int bestPenalty = int.MaxValue;
            bool[,] bestMatrix = null;
            for (int mask = 0; mask < 8; mask++)
            {
                var candidate = (bool[,])modules.Clone();
                ApplyMask(candidate, isFunc, mask, size);
                DrawFormatBits(candidate, FormatBitsM[mask], size);
                int penalty = EvaluatePenalty(candidate, size);
                if (penalty < bestPenalty)
                {
                    bestPenalty = penalty;
                    bestMask = mask;
                    bestMatrix = candidate;
                }
            }
            _ = bestMask;
            return bestMatrix;
        }

        public static Bitmap RenderBitmap(bool[,] matrix, int side)
        {
            int n = matrix.GetLength(0);
            // Keep every module on whole pixels and leave at least four white modules on each edge.
            int pixelsPerModule = side / (n + 8);
            if (pixelsPerModule < 1) throw new ArgumentOutOfRangeException(nameof(side));
            int offset = (side - n * pixelsPerModule) / 2;
            var bmp = new Bitmap(side, side);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                for (int y = 0; y < n; y++)
                {
                    for (int x = 0; x < n; x++)
                    {
                        if (matrix[y, x])
                            g.FillRectangle(Brushes.Black, offset + x * pixelsPerModule, offset + y * pixelsPerModule, pixelsPerModule, pixelsPerModule);
                    }
                }
            }
            return bmp;
        }

        private static int SelectVersion(int byteLen)
        {
            for (int v = 1; v < VersionSpecM.Length; v++)
            {
                int headerBits = 4 + (v <= 9 ? 8 : 16);
                int capacityBytes = (VersionSpecM[v][0] * 8 - headerBits) / 8;
                if (byteLen <= capacityBytes) return v;
            }
            throw new ArgumentOutOfRangeException(nameof(byteLen), "QR payload exceeds supported length.");
        }

        private static void AppendBits(List<int> dst, int value, int count)
        {
            for (int i = count - 1; i >= 0; i--) dst.Add((value >> i) & 1);
        }

        private static byte[] InterleaveBlocks(List<byte> data, int b1, int d1, int b2, int d2, int ecLen)
        {
            var dataBlocks = new List<byte[]>(b1 + b2);
            var ecBlocks = new List<byte[]>(b1 + b2);
            int offset = 0;
            for (int i = 0; i < b1; i++)
            {
                var blk = data.GetRange(offset, d1).ToArray();
                offset += d1;
                dataBlocks.Add(blk);
                ecBlocks.Add(ReedSolomonCompute(blk, ecLen));
            }
            for (int i = 0; i < b2; i++)
            {
                var blk = data.GetRange(offset, d2).ToArray();
                offset += d2;
                dataBlocks.Add(blk);
                ecBlocks.Add(ReedSolomonCompute(blk, ecLen));
            }

            var result = new List<byte>(data.Count + (b1 + b2) * ecLen);
            int maxData = Math.Max(d1, d2);
            for (int i = 0; i < maxData; i++)
                foreach (var blk in dataBlocks)
                    if (i < blk.Length) result.Add(blk[i]);
            for (int i = 0; i < ecLen; i++)
                foreach (var ec in ecBlocks)
                    result.Add(ec[i]);
            return result.ToArray();
        }

        private static byte[] ReedSolomonCompute(byte[] data, int degree)
        {
            var gen = new byte[degree];
            gen[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    gen[j] = GfMul(gen[j], (byte)root);
                    if (j + 1 < degree) gen[j] ^= gen[j + 1];
                }
                root = GfMul((byte)root, 2);
            }
            var rem = new byte[degree];
            foreach (var b in data)
            {
                byte factor = (byte)(b ^ rem[0]);
                Array.Copy(rem, 1, rem, 0, degree - 1);
                rem[degree - 1] = 0;
                for (int i = 0; i < degree; i++) rem[i] ^= GfMul(gen[i], factor);
            }
            return rem;
        }

        private static byte GfMul(byte x, byte y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return (byte)z;
        }

        private static void DrawFunctionPatterns(bool[,] m, bool[,] fn, int version, int size)
        {
            // Timing patterns
            for (int i = 0; i < size; i++)
            {
                SetFn(m, fn, 6, i, i % 2 == 0);
                SetFn(m, fn, i, 6, i % 2 == 0);
            }
            // Three finder patterns
            DrawFinder(m, fn, 3, 3, size);
            DrawFinder(m, fn, size - 4, 3, size);
            DrawFinder(m, fn, 3, size - 4, size);

            // Alignment patterns
            var centers = AlignmentCenters[version];
            for (int i = 0; i < centers.Length; i++)
            {
                for (int j = 0; j < centers.Length; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == centers.Length - 1) || (i == centers.Length - 1 && j == 0)) continue;
                    DrawAlignment(m, fn, centers[i], centers[j]);
                }
            }

            // Reserve format info areas & dark module
            for (int i = 0; i <= 5; i++) SetFn(m, fn, 8, i, false);
            SetFn(m, fn, 8, 7, false);
            SetFn(m, fn, 8, 8, false);
            SetFn(m, fn, 7, 8, false);
            for (int i = 9; i < 15; i++) SetFn(m, fn, 14 - i, 8, false);
            for (int i = 0; i < 8; i++) SetFn(m, fn, size - 1 - i, 8, false);
            for (int i = 8; i < 15; i++) SetFn(m, fn, 8, size - 15 + i, false);
            SetFn(m, fn, 8, size - 8, true); // Dark module

            if (version >= 7)
            {
                int bits = VersionBits[version];
                for (int i = 0; i < 18; i++)
                {
                    bool bit = ((bits >> i) & 1) != 0;
                    int a = size - 11 + i % 3;
                    int b = i / 3;
                    SetFn(m, fn, a, b, bit);
                    SetFn(m, fn, b, a, bit);
                }
            }
        }

        private static void DrawFinder(bool[,] m, bool[,] fn, int cx, int cy, int size)
        {
            for (int dy = -4; dy <= 4; dy++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || x >= size || y < 0 || y >= size) continue;
                    int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    SetFn(m, fn, x, y, dist != 2 && dist != 4);
                }
            }
        }

        private static void DrawAlignment(bool[,] m, bool[,] fn, int cx, int cy)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    SetFn(m, fn, cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
        }

        private static void SetFn(bool[,] m, bool[,] fn, int x, int y, bool dark)
        {
            m[y, x] = dark;
            fn[y, x] = true;
        }

        private static void PlaceDataBits(bool[,] m, bool[,] fn, byte[] data, int size)
        {
            int bitIndex = 0;
            int totalBits = data.Length * 8;
            for (int right = size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                bool upward = ((right + 1) & 2) == 0;
                for (int vert = 0; vert < size; vert++)
                {
                    int y = upward ? size - 1 - vert : vert;
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        if (fn[y, x]) continue;
                        bool dark = false;
                        if (bitIndex < totalBits)
                            dark = ((data[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1) != 0;
                        m[y, x] = dark;
                        bitIndex++;
                    }
                }
            }
        }

        private static void ApplyMask(bool[,] m, bool[,] fn, int mask, int size)
        {
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (fn[y, x]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = (x * y) % 2 + (x * y) % 3 == 0; break;
                        case 6: invert = ((x * y) % 2 + (x * y) % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + (x * y) % 3) % 2 == 0; break;
                    }
                    if (invert) m[y, x] = !m[y, x];
                }
            }
        }

        private static void DrawFormatBits(bool[,] m, int bits, int size)
        {
            for (int i = 0; i <= 5; i++) m[i, 8] = ((bits >> i) & 1) != 0;
            m[7, 8] = ((bits >> 6) & 1) != 0;
            m[8, 8] = ((bits >> 7) & 1) != 0;
            m[8, 7] = ((bits >> 8) & 1) != 0;
            for (int i = 9; i < 15; i++) m[8, 14 - i] = ((bits >> i) & 1) != 0;
            for (int i = 0; i < 8; i++) m[8, size - 1 - i] = ((bits >> i) & 1) != 0;
            for (int i = 8; i < 15; i++) m[size - 15 + i, 8] = ((bits >> i) & 1) != 0;
        }

        private static int EvaluatePenalty(bool[,] m, int size)
        {
            int penalty = 0;
            for (int y = 0; y < size; y++)
            {
                int run = 1;
                for (int x = 1; x < size; x++)
                {
                    if (m[y, x] == m[y, x - 1]) { run++; if (run == 5) penalty += 3; else if (run > 5) penalty += 1; }
                    else run = 1;
                }
            }
            for (int x = 0; x < size; x++)
            {
                int run = 1;
                for (int y = 1; y < size; y++)
                {
                    if (m[y, x] == m[y - 1, x]) { run++; if (run == 5) penalty += 3; else if (run > 5) penalty += 1; }
                    else run = 1;
                }
            }
            for (int y = 0; y < size - 1; y++)
                for (int x = 0; x < size - 1; x++)
                    if (m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1])
                        penalty += 3;
            return penalty;
        }
    }
}
