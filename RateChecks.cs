using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace QingXi
{
    // Synthetic snapshots exercise scanner timing without opening or adjusting any process.
    internal static class RateChecks
    {
        private const long MiB = 1024 * 1024;
        private const string Image = @"C:\Fixture\Browser.exe";

        private static Member Process(int id, long created, long cpu, long io)
        {
            return new Member { Id = id, Created = created, Time = cpu, Io = io, Path = Image };
        }

        private static Group Read(Scanner scanner, double seconds, ulong time, params Member[] members)
        {
            Group g = new Group { Path = Image };
            g.Roots.AddRange(members);
            g.Members.AddRange(members);
            scanner.UpdateRates(new List<Group> { g }, time, (long)(seconds * Stopwatch.Frequency));
            return g;
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("FAIL rates: " + message);
        }

        internal static void Run()
        {
            var scanner = new Scanner();
            Group g = Read(scanner, 0, 1000, Process(9, 10, 10, 0), Process(3, 20, 20, 0));
            string root = g.Key;
            Check(g.Cpu == -1 && g.IoRate == -1 && !g.Transferring, "first observation");

            g = Read(scanner, 2, 2000, Process(3, 20, 70, 4 * MiB), Process(9, 10, 110, 4 * MiB));
            Check(g.Key == root && g.Cpu == 15 && g.IoRate == 4 * MiB && g.Transferring,
                "two members together reach exactly 4 MiB/s");
            g = Read(scanner, 2.05, 2010, Process(9, 10, 130, 5 * MiB), Process(3, 20, 90, 5 * MiB));
            Check(g.Cpu == 15 && g.IoRate == 4 * MiB && g.Transferring, "rapid refresh retains last rates");
            g = Read(scanner, 6, 4000, Process(9, 10, 310, 16 * MiB), Process(1, 30, 999, 200 * MiB));
            Check(g.Key == root && g.Cpu == 10 && g.IoRate == 3 * MiB && !g.Transferring,
                "slow poll keeps original baseline across child replacement");
            Check(g.Members[1].Cpu == -1 && g.Members[1].IoDelta == -1, "new child has no baseline");

            g = Read(scanner, 6.5, 4100, Process(9, 10, 310, 19 * MiB));
            Check(g.Key == root && g.Cpu == 0 && Math.Abs(g.IoRate / MiB - 6) < 0.001 && g.Transferring,
                "half-second interval and child exit");
            g = Read(scanner, 7.5, 4200, Process(9, 10, 310, 23 * MiB - 1));
            Check(g.IoRate == 4 * MiB - 1 && !g.Transferring, "one byte below threshold");
            g = Read(scanner, 8.5, 4300, Process(9, 50, 600, 100 * MiB));
            Check(g.Key != root && g.Cpu == -1 && g.IoRate == -1 && !g.Transferring,
                "reused PID starts a new observation");
            g = Read(scanner, 40, 4400, Process(9, 50, 660, 500 * MiB));
            Check(g.Cpu == -1 && g.IoRate == -1 && !g.Transferring, "long pause resets baseline");
            g = Read(scanner, 41, 4500, Process(9, 50, 665, 501 * MiB));
            Check(g.Cpu == 5 && g.IoRate == MiB, "normal sampling resumes after pause");
            g = Read(scanner, 42, 4600, Process(9, 50, 2, 10));
            Check(g.Cpu == -1 && g.IoRate == -1, "member counters rolled back");
            g = Read(scanner, 43, 100, Process(9, 50, 9, 100 * MiB));
            Check(g.Cpu == -1 && g.IoRate == -1 && !g.Transferring, "system counter rolled back");
            g = Read(scanner, 44, 200, Process(9, 50, 10, -1));
            Check(g.Cpu == 1 && g.IoRate == -1 && !g.Transferring, "unavailable I/O counter");
            Console.WriteLine("PASS group rates, threshold, timing, PID reuse, counter resets and child churn");
        }
    }
}
