// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.IO;
using Desert31;

static class Check
{
    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    static void CheckRooms()
    {
        Require(RoomPolicy.Supports(31, 6, 16), "expected room");
        Require(RoomPolicy.Open(null, 31, 14, 16) == null &&
                RoomPolicy.Open(null, 31, 6, 8) == null &&
                RoomPolicy.Open(null, 921, 6, 16) == null, "room filter");
    }

    static void CheckWithoutModel()
    {
        // Use a nonexistent name and our own small assembly. No model or game files needed.
        string missing = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Path.GetRandomFileName());
        bool rejected = false;
        try { RoomPolicy.Open(missing, 31, 6, 16); }
        catch (FileNotFoundException) { rejected = true; }
        Require(rejected, "missing model accepted");
        rejected = false;
        try { RoomPolicy.Open(typeof(RoomPolicy).Assembly.Location, 31, 6, 16); }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected, "invalid model accepted");
        Console.WriteLine("OK room filter, missing and invalid model checks | inference skipped");
    }

    static int Main(string[] args)
    {
        try
        {
            CheckRooms();
            if (args.Length == 1 && args[0] == "--no-model")
            {
                CheckWithoutModel();
                return 0;
            }
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, RoomPolicy.ModelName);
            if (args.Length > 0) path = Path.GetFullPath(args[0]);
            var room = RoomPolicy.Open(path, 31, 6, 16);
            float[] s = new float[84], e = new float[200];
            byte[] v = new byte[20];
            int a, b;
            Require(!room.TryStep(0, 0, 0, s, e, v, 1, 1, out a, out b) &&
                    !room.TryStep(16, 0, 0, s, e, v, 1, 1, out a, out b) &&
                    !room.TryStep(1, 3, 0, s, e, v, 1, 1, out a, out b), "seat/role guard");
            Require(!room.TryStep(1, 0, 0, s, e, v, 0, 1, out a, out b) &&
                    !room.TryStep(1, 2, 0, s, e, v, 1024, 1, out a, out b) &&
                    !room.TryStep(1, 0, 0, s, e, v, 1, 64, out a, out b), "action mask");
            s[0] = float.NaN;
            Require(!room.TryStep(1, 0, 0, s, e, v, 1, 1, out a, out b), "bad observation");
            s[0] = 1;
            v[0] = 2;
            Require(!room.TryStep(1, 0, 0, s, e, v, 1, 1, out a, out b), "bad visibility");
            v[0] = 0;
            Require(room.TryStep(1, 0, 0, s, e, v, 1, 1, out a, out b) && a == 0 && b == 0, "empty scene");
            Require(!room.TryStep(1, 2, 100, s, e, v, 0, 1, out a, out b), "invalid switch");
            Require(!room.TryStep(1, 0, 499, s, e, v, 1, 1, out a, out b), "early tick");
            Require(room.TryStep(1, 0, 500, s, e, v, 1, 1, out a, out b), "due tick");
            Require(!room.TryStep(1, 1, 490, s, e, v, 1, 1, out a, out b), "time reversal");
            Require(room.TryStep(1, 2, 501, s, e, v, 512, 32, out a, out b) && a == 9 && b == 5, "role change");
            room.Reset(1);
            Require(room.TryStep(1, 2, 502, s, e, v, 1, 1, out a, out b), "respawn");
            var timer = Stopwatch.StartNew();
            int count = 0;
            string first = null;
            for (int pass = 0; pass < 2; pass++)
            {
                room.ResetRound();
                var stream = new System.Text.StringBuilder();
                for (int step = 0; step < 6; step++)
                    for (int seat = 1; seat <= 15; seat++)
                    {
                        int side = (seat - 1) % 3;
                        for (int j = 0; j < s.Length; j++) s[j] = ((step+1)*seat+j*17)%101 / 100f;
                        for (int j = 0; j < e.Length; j++) e[j] = ((seat+j*3+step)%51-25) / 25f;
                        for (int j = 0; j < v.Length; j++) v[j] = (byte)((seat+step+j)%2);
                        int ma = side == 2 ? 1023 : 4095;
                        Require(room.TryStep(seat, side, step*500, s, e, v, ma, 63, out a, out b), "forward");
                        Require((ma & 1 << a) != 0 && b >= 0 && b < 6, "invalid output");
                        stream.Append((char)(65 + a)).Append((char)(65 + b));
                        count++;
                    }
                if (pass == 0) first = stream.ToString();
                else Require(first == stream.ToString(), "round reset");
            }
            Console.WriteLine("OK DGR1 FP" + RoomPolicy.ModelBits + " | map 31 / mode 6 / 16 seats | 3 roles | " +
                              count + " decisions in " + timer.ElapsedMilliseconds + " ms | seat 0 excluded");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Check failed: " + e.Message);
            return 1;
        }
    }
}
