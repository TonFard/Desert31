// SPDX-License-Identifier: MIT
// Offline simulation with synthetic inputs. No client, server or assets required.
using System;
using System.IO;
using Desert31;

static class LocalRoom
{
    static int Main(string[] args)
    {
        if (args.Length > 1)
        {
            Console.Error.WriteLine("Usage: LocalRoom.exe [model-file]");
            return 2;
        }
        try
        {
            RoomPolicy policy = null;
            if (args.Length == 1)
            {
                policy = RoomPolicy.Open(Path.GetFullPath(args[0]), 31, 6, RoomPolicy.Bots + 1);
                if (policy == null) throw new InvalidOperationException("Unsupported room");
            }
            Run(policy);
            return 0;
        }
        catch (Exception err)
        {
            Console.Error.WriteLine(err.Message);
            return 1;
        }
    }

    internal static int Run(RoomPolicy policy)
    {
        var self = new float[RoomPolicy.SelfSize];
        var entities = new float[RoomPolicy.EntitySize];
        var visible = new byte[RoomPolicy.VisibilitySize];
        visible[0] = 1;
        int decisions = 0, fallback = 0;
        for (int round = 0; round < 2; ++round)
        {
            if (policy != null) policy.ResetRound();
            for (int tick = 0; tick < 2; ++tick)
            {
                // Seat 0 belongs to the user. Spread the other seats over a single interval.
                for (int seat = 1; seat <= RoomPolicy.Bots; ++seat)
                {
                    int role = (seat - 1) % 3;
                    int ms = tick * RoomPolicy.IntervalMs +
                        (seat - 1) * RoomPolicy.IntervalMs / RoomPolicy.Bots;
                    self[0] = seat / (float)RoomPolicy.Bots;
                    entities[0] = tick == 0 ? 0.25f : -0.25f;
                    // Allow actions 0 and 1 on both outputs. 0 is the host's neutral action.
                    int move = 0, control = 0;
                    if (policy != null && policy.TryStep(seat, role, ms, self, entities, visible,
                                                        3, 3, out move, out control))
                        ++decisions;
                    else
                    {
                        move = control = 0;
                        ++fallback;
                    }
                    if (tick == 0 && seat <= 3)
                        Console.WriteLine("round={0} seat={1} time={2}ms role={3} move={4} control={5}",
                            round + 1, seat, ms, role, move, control);
                }
            }
        }
        Console.WriteLine("2 rounds | {0} model decisions | {1} neutral defaults", decisions, fallback);
        if (policy != null && fallback != 0) throw new InvalidOperationException("Decision failed");
        return decisions;
    }
}
