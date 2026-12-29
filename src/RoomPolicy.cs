// SPDX-License-Identifier: MIT
using System;

namespace Desert31
{
    // One instance per room, used only by the simulation thread. All times are match milliseconds.
    public sealed class RoomPolicy
    {
#if DESERT_FP32
        public const string ModelName = "desert31.fp32.dgr";
        public const int ModelBits = 32, ModelBytes = 10504968;
        public const string ModelSHA256 = "6325b6348c1e4707bc743a6adb7eb0083b37cfd4cb7434075f365d15372e5c78";
#else
        public const string ModelName = "desert31.fp16.dgr";
        public const int ModelBits = 16, ModelBytes = 5252488;
#if LEGACY_LAUNCHER
        public const string ModelSHA256 = "451e2fd1711df012b44674b9998dc944ba09319124bfbc1a9669b06d8f250a2b";
#else
        public const string ModelSHA256 = "db81ec92fde6e1c81d19004a704872ff420cfd70fa8f9eb25565358f920d9538";
#endif
#endif
        public const int IntervalMs = 500, Bots = 15;
        public const int SelfSize = 84, EntitySize = 200, VisibilitySize = 20;
        readonly DesertActors actors;
        readonly float[] blank = new float[DesertActors.MemorySize];
        readonly float[][] memory = new float[Bots + 1][];
        readonly int[] sides = new int[Bots + 1], last = new int[Bots + 1];
        float[] next = new float[DesertActors.MemorySize];

        RoomPolicy(string file) : this(new DesertActors(file)) {}

        internal RoomPolicy(DesertActors model)
        {
            actors = model;
            for (int i = 1; i <= Bots; ++i)
            {
                memory[i] = new float[DesertActors.MemorySize];
                Reset(i);
            }
        }

        public static bool Supports(int map, int mode, int players)
        {
            return map == 31 && mode == 6 && players == Bots + 1;
        }

        // Never open a file for an unrelated room. The caller can keep its normal bot logic.
        public static RoomPolicy Open(string file, int map, int mode, int players)
        {
            return Supports(map, mode, players) ? new RoomPolicy(file) : null;
        }

        public void Reset(int seat)
        {
            if (seat < 1 || seat > Bots) return;
            sides[seat] = -1;
            last[seat] = -1;
            Array.Clear(memory[seat], 0, memory[seat].Length);
        }

        public void ResetRound()
        {
            for (int seat = 1; seat <= Bots; seat++) Reset(seat);
        }

        // 0 human, 1 mutant, 2 hero. A mask bit set to 1 permits that action.
        // A false result never commits an action or advances the per-seat clock.
        public bool TryStep(int seat, int side, int now, float[] self, float[] entities, byte[] visible,
                            int maskA, int maskB, out int a, out int b)
        {
            a = b = -1;
            if (seat < 1 || seat > Bots || side < 0 || side > 2 || now < 0 || now < last[seat]) return false;
            bool changed = side != sides[seat];
            if (!changed && last[seat] >= 0 && now - last[seat] < IntervalMs) return false;
            int move, control;
            if (!actors.TryChoose(seat, side, self, entities, visible, maskA, maskB,
                                  changed ? blank : memory[seat], next, out move, out control)) return false;
            if ((maskA & (1 << move)) == 0 || (maskB & (1 << control)) == 0) return false;
            var swap = memory[seat];
            memory[seat] = next;
            next = swap;
            last[seat] = now;
            sides[seat] = side;
            a = move;
            b = control;
            return true;
        }
    }
}
