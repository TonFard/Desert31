// SPDX-License-Identifier: MIT
// Single-threaded forward pass. A room owns one instance. See RoomPolicy for seat handling.
using System;
using System.IO;
using System.Security.Cryptography;

namespace Desert31
{
    internal sealed class DesertActors
    {
        internal const int MemorySize = 384;
        const int SelfDim = 84, MaxEntities = 20;
        readonly Actor[] actors = new Actor[3];

        internal DesertActors(string path) : this(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {}

        // Takes ownership of the stream, including on a bad length or digest.
        internal DesertActors(Stream stream)
        {
            using (stream)
            using (var sha = SHA256.Create())
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length != RoomPolicy.ModelBytes)
                    throw new InvalidDataException("Model length");
                string hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                if (!String.Equals(hash, RoomPolicy.ModelSHA256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Model SHA-256");
                stream.Position = 0;
                if (reader.ReadUInt32() != 0x31524744 || reader.ReadInt32() != RoomPolicy.ModelBits)
                    throw new InvalidDataException("Expected DGR1 FP" + RoomPolicy.ModelBits);
                for (int i = 0; i < 3; i++) actors[i] = new Actor(reader, i == 2 ? 10 : 12);
                if (stream.Position != stream.Length) throw new InvalidDataException("Model layout");
            }
        }

        static bool Valid(float[] x, int length)
        {
            if (x == null || x.Length != length) return false;
            foreach (float v in x) if (float.IsNaN(v) || float.IsInfinity(v)) return false;
            return true;
        }

        // Seat zero always belongs to the local player.
        internal bool TryChoose(int seat, int side, float[] self, float[] entities, byte[] visible,
                              int maskA, int maskB, float[] previous, float[] next, out int a, out int b)
        {
            a = b = -1;
            if (seat < 1 || seat > 15 || side < 0 || side > 2 ||
                maskA <= 0 || maskA >= (side == 2 ? 1024 : 4096) || maskB <= 0 || maskB >= 64 ||
                !Valid(self, SelfDim) || !Valid(entities, 200) || !Valid(previous, MemorySize) ||
                next == null || next == previous || next.Length != MemorySize ||
                visible == null || visible.Length != MaxEntities) return false;
            foreach (byte v in visible) if (v > 1) return false;
            actors[side].Forward(self, entities, visible, previous, next, maskA, maskB, out a, out b);
            return a >= 0 && b >= 0 && Valid(next, MemorySize);
        }

        static float[] ReadVector(BinaryReader r, int n)
        {
            var x = new float[n];
            for (int i = 0; i < n; ++i)
            {
#if DESERT_FP32
                x[i] = r.ReadSingle();
                if (float.IsNaN(x[i]) || float.IsInfinity(x[i])) throw new InvalidDataException("Non-finite parameter");
#else
                int bits = r.ReadUInt16(), exp = (bits >> 10) & 31, m = bits & 1023;
                if (exp == 31) throw new InvalidDataException("Non-finite parameter");
                float v = exp == 0 ? m / 16777216f : (1024f + m) * (1 << exp) / 33554432f;
                x[i] = (bits & 32768) == 0 ? v : -v;
#endif
            }
            return x;
        }

        static float Dot(float[] x, int ix, float[] y, int iy, int n)
        {
            int end = ix + n;
#if DESERT_FP32
            // Four independent wide accumulators reduce drift across GRU updates.
            double a = 0, b = 0, c = 0, d = 0;
            for (; ix + 3 < end; ix += 4, iy += 4)
            {
                a += (double)x[ix] * y[iy];
                b += (double)x[ix+1] * y[iy+1];
                c += (double)x[ix+2] * y[iy+2];
                d += (double)x[ix+3] * y[iy+3];
            }
            for (; ix < end; ix++, iy++) a += (double)x[ix] * y[iy];
            return (float)((a + b) + (c + d));
#else
            float sum = 0;
            for (; ix + 3 < end; ix += 4, iy += 4)
                sum += x[ix] * y[iy] + x[ix+1] * y[iy+1] + x[ix+2] * y[iy+2] + x[ix+3] * y[iy+3];
            for (; ix < end; ix++, iy++) sum += x[ix] * y[iy];
            return sum;
#endif
        }

        sealed class Dense
        {
            readonly float[] weights, bias;
            readonly int cols;
            public Dense(BinaryReader r, int inputs, int outputs)
            {
                cols = inputs;
                weights = ReadVector(r, checked(outputs * cols));
                bias = ReadVector(r, outputs);
            }

            public void Run(float[] input, float[] output, int offset = 0)
            {
                for (int i = 0; i < bias.Length; ++i)
                    output[i] = bias[i] + Dot(weights, i * cols, input, offset, cols);
            }
        }

        static float Sigmoid(float v) { return (float)(1.0 / (1.0 + Math.Exp(-v))); }

        sealed class Norm
        {
            readonly float[] w, b;
            public Norm(BinaryReader r, int n) { w = ReadVector(r, n); b = ReadVector(r, n); }
            public void Run(float[] input, float[] output, bool silu = false)
            {
                double mean = 0, variance = 0;
                for (int i = 0; i < w.Length; ++i) mean += input[i];
                mean /= w.Length;
                for (int i = 0; i < w.Length; ++i)
                {
                    double d = input[i] - mean;
                    variance += d * d;
                }
                double factor = 1.0 / Math.Sqrt(variance / w.Length + 1e-5);
                for (int i = 0; i < w.Length; ++i)
                {
                    float v = (float)((input[i] - mean) * factor) * w[i] + b[i];
                    output[i] = silu ? v * Sigmoid(v) : v;
                }
            }
        }

        static float[][] Rows(int cols)
        {
            var rows = new float[MaxEntities][];
            for (int i = 0; i < rows.Length; ++i) rows[i] = new float[cols];
            return rows;
        }

        sealed class Actor
        {
            readonly Dense selfIn, entIn, qkv, attnOut, ff1, ff2, query, key, value, fuse, ih, hh, headA, headB;
            readonly Norm selfNorm, entNorm, preAttn, preFF, fuseNorm, headNorm;
            readonly float[] coupling;
            readonly float[][] e = Rows(64), projected = Rows(192), values = Rows(64);
            readonly float[] context = new float[256], encoded = new float[256], scores = new float[MaxEntities];
            readonly float[] buf = new float[64], attention = new float[64], ff = new float[128], q = new float[64];
            readonly float[] gi = new float[1152], gh = new float[1152], features = new float[384];
            readonly float[] logitsA, logitsB = new float[6];

            public Actor(BinaryReader r, int nA)
            {
                selfIn = new Dense(r, SelfDim, 128);
                selfNorm = new Norm(r, 128);
                entIn = new Dense(r, 10, 64);
                entNorm = new Norm(r, 64);
                preAttn = new Norm(r, 64);
                qkv = new Dense(r, 64, 192);
                attnOut = new Dense(r, 64, 64);
                preFF = new Norm(r, 64);
                ff1 = new Dense(r, 64, 128);
                ff2 = new Dense(r, 128, 64);
                query = new Dense(r, 128, 64);
                key = new Dense(r, 64, 64);
                value = new Dense(r, 64, 64);
                fuse = new Dense(r, 256, 256);
                fuseNorm = new Norm(r, 256);
                ih = new Dense(r, 256, 1152);
                hh = new Dense(r, 384, 1152);
                headNorm = new Norm(r, 384);
                headA = new Dense(r, 384, nA);
                headB = new Dense(r, 384, 6);
                coupling = ReadVector(r, nA * 6);
                logitsA = new float[nA];
            }

            void Softmax(int n)
            {
                float top = scores[0], total = 0;
                for (int j = 1; j < n; ++j) top = Math.Max(scores[j], top);
                for (int j = 0; j < n; ++j) total += scores[j] = (float)Math.Exp(scores[j] - top);
                for (int j = 0; j < n; ++j) scores[j] /= total;
            }

            void Encode(float[] self, float[] entities, byte[] valid)
            {
                selfIn.Run(self, context);
                selfNorm.Run(context, context, true);
                Array.Clear(context, 128, 128);
                int n = 0;
                for (int i = 0; i < MaxEntities; ++i)
                {
                    if (valid[i] == 0) continue;
                    entIn.Run(entities, e[n], 10 * i);
                    entNorm.Run(e[n], e[n], true);
                    preAttn.Run(e[n], buf);
                    qkv.Run(buf, projected[n]);
                    ++n;
                }
                if (n == 0) return;
                for (int i = 0; i < n; ++i)
                {
                    Array.Clear(attention, 0, 64);
                    for (int h = 0; h < 64; h += 32)
                    {
                        for (int j = 0; j < n; ++j)
                            scores[j] = Dot(projected[i], h, projected[j], 64 + h, 32) * 0.1767766953f;
                        Softmax(n);
                        for (int j = 0; j < n; ++j)
                            for (int k = h; k < h + 32; ++k)
                                attention[k] += scores[j] * projected[j][128 + k];
                    }
                    attnOut.Run(attention, buf);
                    for (int k = 0; k < 64; ++k) e[i][k] += buf[k];
                    preFF.Run(e[i], buf);
                    ff1.Run(buf, ff);
                    for (int k = 0; k < 128; ++k) ff[k] *= Sigmoid(ff[k]);
                    ff2.Run(ff, buf);
                    for (int k = 0; k < 64; ++k)
                    {
                        e[i][k] += buf[k];
                        context[192 + k] += e[i][k];
                    }
                }
                query.Run(context, q);
                for (int i = 0; i < n; ++i)
                {
                    key.Run(e[i], buf);
                    scores[i] = Dot(q, 0, buf, 0, 64) / 8;
                    value.Run(e[i], values[i]);
                }
                Softmax(n);
                for (int k = 0; k < 64; ++k)
                {
                    for (int i = 0; i < n; ++i) context[128 + k] += scores[i] * values[i][k];
                    context[192 + k] /= n;
                }
            }

            static int Choose(float[] scores, int mask)
            {
                int best = -1;
                for (int i = 0; i < scores.Length; i++)
                    if ((mask & (1 << i)) != 0)
                    {
                        if (float.IsNaN(scores[i]) || float.IsInfinity(scores[i])) return -1;
                        if (best < 0 || scores[i] > scores[best]) best = i;
                    }
                return best;
            }

            public void Forward(float[] self, float[] entities, byte[] valid, float[] previous,
                                float[] next, int maskA, int maskB, out int a, out int b)
            {
                Encode(self, entities, valid);
                fuse.Run(context, encoded);
                fuseNorm.Run(encoded, encoded, true);
                ih.Run(encoded, gi);
                hh.Run(previous, gh);
                for (int i = 0; i < MemorySize; ++i)
                {
                    float reset = Sigmoid(gi[i] + gh[i]);
                    float update = Sigmoid(gi[384+i] + gh[384+i]);
                    float candidate = (float)Math.Tanh(gi[768+i] + reset * gh[768+i]);
                    next[i] = candidate + update * (previous[i] - candidate);
                }
                headNorm.Run(next, features);
                headA.Run(features, logitsA);
                a = Choose(logitsA, maskA);
                b = -1;
                if (a < 0) return;
                headB.Run(features, logitsB);
                for (int j = 0; j < 6; ++j) logitsB[j] += coupling[6*a + j];
                b = Choose(logitsB, maskB);
            }
        }
    }
}
