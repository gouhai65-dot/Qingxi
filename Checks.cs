using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace QingXi
{
    // Real Windows operations on a dedicated child only. Times and pressure readings are synthetic.
    internal static class Checks
    {
        [DllImport("kernel32.dll")]
        private static extern bool GetProcessDefaultCpuSets(Handle h, [Out] uint[] ids, uint count, out uint used);
        [DllImport("kernel32.dll")]
        private static extern bool SetProcessDefaultCpuSets(Handle h, [In] uint[] ids, uint count);

        private static Process child;
        private static Member identity;
        private static Group group;
        private static Handle handle;
        private const long MB = 1048576;
        private static readonly double origin = Engine.Now;

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new Exception("FAIL " + message);
            Console.WriteLine("PASS " + message);
        }
        private static uint CpuSetCount()
        {
            uint used;
            if (!GetProcessDefaultCpuSets(handle, new uint[64], 64, out used)) throw new Exception("CPU set lookup failed");
            return used;
        }
        private static void Status(bool lowered)
        {
            Native.Power p;
            uint priority = Native.GetPriorityClass(handle);
            if (!Native.ReadPower(handle, out p)) throw new Exception("Power state lookup failed");
            uint cpus = CpuSetCount();
            Check(priority == (lowered ? Native.Below : Native.Normal) &&
                (p.Control & 1) == (lowered ? 1 : 0) && (p.State & 1) == (lowered ? 1 : 0) &&
                (lowered || cpus == 0),
                String.Format("priority 0x{0:X}, EcoQoS {1}/{2}, preferred CPUs {3}", priority, p.Control, p.State, cpus));
        }
        private static void VerifyData()
        {
            child.StandardInput.WriteLine("verify");
            Check(child.StandardOutput.ReadLine() == "intact" && Native.WorkingSet(handle) >= 64 * MB,
                "66 MiB data intact and resident again");
        }
        private static void Guard()
        {
            if (child.HasExited || group == null || group.Roots.Count != 1 || group.Members.Count != 1 ||
                group.Path != identity.Path || group.Members[0].Path != identity.Path ||
                group.Members[0].Id != child.Id || group.Members[0].Key != identity.Key ||
                group.Roots[0].Key != identity.Key) throw new Exception("Unrecognized fixture");
        }
        private static void Step(Engine engine, double elapsed, double ram, double cpu, bool manual = false,
            int audio = 0, bool io = false, double systemCpu = 80)
        {
            Guard();
            group.Bytes = group.Members[0].Bytes = Native.WorkingSet(handle);
            group.Cpu = group.Members[0].Cpu = cpu;
            group.Transferring = io;
            var sample = new Meter().Read();
            sample.CpuPercent = systemCpu;
            sample.MemoryPercent = ram;
            var snapshot = new Frame {
                Sample = sample, Groups = new List<Group> { group },
                Audio = audio < 0 ? null : audio == 0 ? new HashSet<int>() : new HashSet<int> { child.Id }
            };
            engine.Step(snapshot, manual, origin + elapsed);
        }
        private static void Memory()
        {
            using (var engine = new Engine())
            {
                Step(engine, 0, 85, 0);
                Step(engine, 3, 85, 0);
                Step(engine, 6, 85, 0);
                Check(engine.TrimCount == 0, "initial 12-second guard despite high RAM");
                Step(engine, 12, 84.99, 0);
                Step(engine, 14, 85, 0);
                Step(engine, 16, 85, 0);
                Check(engine.TrimCount == 0, "84.99% resets streak; two 85% samples do not trigger");
                long before = Native.WorkingSet(handle);
                Step(engine, 18, 85, 0);
                long after = Native.WorkingSet(handle);
                Check(engine.TrimCount == 1 && before >= 64 * MB && after >= 0 && after < before,
                    String.Format("automatic trim at third 85% sample, actual WS {0} -> {1} bytes", before, after));
                Status(false);
                Step(engine, 20, 85, 0);
                Check(engine.Status(group) == "复测中" && engine.History.Any(s => s.Contains("工作集") && s.Contains("→")),
                    "early working set remeasurement");
                Step(engine, 48, 85, 0);
                Check(engine.Status(group) == "整理冷却", "no rebound at 30s keeps the normal cooldown");
                VerifyData();
                Step(engine, 317, 86, 0);
                Check(engine.TrimCount == 1, "automatic cooldown at 299 seconds");
                Step(engine, 317, 60, 0, true);
                Check(engine.TrimCount == 1 && engine.Lowered == 0, "manual command honors cooldown and leaves idle CPU alone");
                Status(false);
                Step(engine, 318, 60, 0, true);
                Check(engine.TrimCount == 2 && Native.WorkingSet(handle) < 32 * MB, "manual trim at 300 seconds below RAM threshold");
                VerifyData();
                Step(engine, 320, 60, 0);
                Step(engine, 347, 60, 0);
                Check(engine.Status(group) == "复测中", "no early rebound verdict at 29 seconds");
                Step(engine, 348, 60, 0);
                Check(engine.Status(group) == "回升冷却" && engine.History.Any(s => s.Contains("快速回升")),
                    "real working set rebound detected at 30 seconds");
                Step(engine, 618, 90, 0, true);
                Step(engine, 2117, 90, 0, true);
                Check(engine.TrimCount == 2 && engine.Status(group) == "回升冷却", "extended cooldown still active at 1799 seconds");
                Step(engine, 2118, 90, 0, true);
                Check(engine.TrimCount == 3 && engine.Lowered == 0, "manual trim allowed at 1800 seconds");
                VerifyData();
            }
            Status(false);
        }
        private static void ReboundBoundary()
        {
            // Keep the exact percentage test independent of Windows paging decisions.
            var follow = new FollowUp();
            var below = new Member { Id = 1, Created = 1, Bytes = 80 * MB - 1 };
            var exact = new Member { Id = 2, Created = 1, Bytes = 80 * MB };
            var snapshot = new Frame { Sample = new Meter().Read(), Groups = new List<Group> {
                new Group { Members = { below, exact } }
            } };
            follow.Track(below, 100 * MB, 0, 0);
            follow.Track(exact, 100 * MB, 0, 0);
            follow.Observe(snapshot, 30, note => { });
            follow.Observe(snapshot, 300, note => { });
            Check(!follow.Cooling(below) && follow.Cooling(exact), "only 80% and above extends cooldown");
            Check(!follow.Cooling(new Member { Id = exact.Id, Created = 2 }), "reused PID does not inherit cooldown");
            follow.Observe(snapshot, 1800, note => { });
            Check(!follow.Cooling(exact), "extended cooldown measured from trim time");
        }
        private static void Cpu()
        {
            using (var engine = new Engine())
            {
                Step(engine, 0, 60, 0);
                Step(engine, 12, 60, 15);
                Step(engine, 12.1, 60, 15);
                Step(engine, 12.2, 60, 15);
                Step(engine, 14, 60, 15);
                Check(engine.Lowered == 0, "short CPU burst and duplicate refreshes ignored");
                Step(engine, 16, 60, 15);
                Check(engine.Lowered == 1 && engine.TrimCount == 0, "third busy sample lowers CPU only");
                Status(true);
                uint count = CpuSetCount();
                if (count > 0) Check(count == Math.Max(2, Environment.ProcessorCount / 4), "preferred CPU set width");
                else Console.WriteLine("SKIP CPU sets unavailable, priority and EcoQoS still verified");
                engine.Focus(child.Id, new List<Group> { group });
                Check(engine.Lowered == 0 && engine.Status(group) == "前台保护", "Focus promptly releases CPU changes");
                Status(false);
            }
            using (var engine = new Engine())
            {
                Step(engine, 0, 60, 5, false, 0, false, 20);
                Step(engine, 6, 60, 5, false, 0, false, 20);
                Step(engine, 12, 60, 5, false, 0, false, 20);
                Check(engine.Lowered == 1 && CpuSetCount() == 0, "moderate CPU load uses soft priority only");
                Status(true);
                Step(engine, 41, 60, 0);
                Check(engine.Lowered == 1, "temporary adjustment retained for 29s");
                Step(engine, 42, 60, 0);
                Check(engine.Lowered == 0, "automatic CPU release at 30s");
                Status(false);
            }
        }
        private static void ManualCpu()
        {
            using (var engine = new Engine(new Preferences { Memory = false }))
            {
                Step(engine, 0, 99, 0.99, true);
                Check(engine.TrimCount == 0 && engine.Lowered == 0, "disabled memory and manual CPU below 1%");
                Step(engine, 1, 99, 1, true, systemCpu: 20);
                Check(engine.Lowered == 1, "manual CPU at exactly 1%");
                Step(engine, 3, 99, 5);
                Step(engine, 5, 99, 5);
                Step(engine, 7, 99, 5);
                foreach (int time in new[] { 20, 45, 70, 95, 120 }) Step(engine, time, 99, 0);
                Check(engine.Lowered == 1 && engine.TrimCount == 0, "automatic CPU rule does not shorten manual 120 seconds");
                Step(engine, 121, 99, 0);
                Check(engine.Lowered == 0 && engine.TrimCount == 0, "manual CPU expires after 120 seconds");
                Status(false);
            }
            using (var engine = new Engine())
            {
                Step(engine, Engine.Now - origin, 60, 15, true);
                Status(true);
                // Focus uses the live stopwatch. Bracket its timestamp for the two boundary samples.
                double before = Engine.Now - origin;
                engine.Focus(child.Id, new List<Group> { group });
                double after = Engine.Now - origin;
                Status(false);
                Step(engine, before + 11.99, 90, 15, true);
                Check(engine.Lowered == 0 && engine.Status(group) == "刚离开前台", "manual CPU honors recent focus for 12 seconds");
                Step(engine, after + 12.01, 90, 15, true);
                Check(engine.Lowered == 1, "recent focus protection expires after 12 seconds");
            }
            Status(false);
        }
        private static void Options()
        {
            using (var engine = new Engine(new Preferences { CpuSets = false }))
            {
                Step(engine, 0, 60, 25, true);
                Check(engine.Lowered == 1 && CpuSetCount() == 0, "CPU sets disabled independently");
                Status(true);
                engine.Configure(new Preferences { Cpu = false, Threshold = 90 });
                Check(engine.Lowered == 0 && !engine.Pending, "changing options restores CPU immediately");
                Status(false);
                Step(engine, 1, 89.99, 25, true);
                Step(engine, 7, 89.99, 25);
                Step(engine, 13, 89.99, 25);
                Check(engine.Lowered == 0 && CpuSetCount() == 0, "disabled CPU blocks manual and automatic changes");
                Step(engine, 15, 89.99, 0);
                Step(engine, 17, 90, 0);
                Step(engine, 19, 90, 0);
                Check(engine.TrimCount == 0, "custom memory threshold ignores 89.99% and two 90% samples");
                Step(engine, 21, 90, 0);
                Check(engine.TrimCount == 1 && engine.Lowered == 0, "third 90% sample trims with CPU disabled");
                VerifyData();
            }
            Status(false);
        }
        private static void ExternalOverrides()
        {
            using (var engine = new Engine())
            {
                Step(engine, 0, 60, 15, true);
                Status(true);
                uint[] ids = new uint[64];
                uint used;
                Check(GetProcessDefaultCpuSets(handle, ids, 64, out used), "read fixture CPU sets");
                if (used > 1)
                {
                    Check(SetProcessDefaultCpuSets(handle, ids, 1), "fixture chooses one preferred CPU");
                    Step(engine, 2, 60, 15, true);
                    Check(CpuSetCount() == 1, "respect external CPU sets during adjustment");
                    Check(SetProcessDefaultCpuSets(handle, null, 0), "fixture chooses default scheduling");
                    Step(engine, 4, 60, 15, true);
                    Check(CpuSetCount() == 0, "do not reapply CPU sets after external change");
                }
                Check(Native.SetPriorityClass(handle, Native.Idle), "fixture chooses idle priority");
                Step(engine, 6, 60, 15, true);
                Check(Native.GetPriorityClass(handle) == Native.Idle && CpuSetCount() == 0, "preserve external priority during adjustment");
                Check(Native.SetPriorityClass(handle, Native.Below), "fixture independently returns to below normal");
                engine.Pause(true);
                Check(Native.GetPriorityClass(handle) == Native.Below && !engine.Pending, "pause does not undo external priority");
                Check(Native.SetPriorityClass(handle, Native.Normal), "restore fixture baseline");
            }
            Status(false);
        }
        private static void Protections()
        {
            using (var engine = new Engine())
            {
                Step(engine, 0, 90, 0, true, -1);
                Check(engine.TrimCount == 0 && engine.Lowered == 0 && engine.Status(group) == "音频状态未知", "unknown audio blocks all");
                Step(engine, 2, 90, 0, true, 1);
                Check(engine.TrimCount == 0 && engine.Lowered == 0 && engine.Status(group) == "音频保护", "active audio blocks all");
                Step(engine, 4, 90, 0, true, 0, true);
                Check(engine.TrimCount == 0 && engine.Lowered == 0 && engine.Status(group) == "读写繁忙", "busy transfer protected");
                Step(engine, 6, 90, -1, true);
                Check(engine.TrimCount == 0 && engine.Lowered == 0, "unknown CPU blocked");
                Step(engine, 8, 90, 15, true);
                Status(true);
                Step(engine, 10, 90, 15, true, 1);
                Check(engine.Lowered == 0, "audio begins, prior lease released");
                Status(false);
                Step(engine, 12, 90, 15, true);
                Status(true);
                engine.ToggleExclude(group);
                Check(engine.Lowered == 0 && !engine.Pending, "exclude restores before the next sample");
                Status(false);
                Step(engine, 14, 90, 0, true);
                Check(engine.Lowered == 0 && engine.TrimCount == 0 && engine.Status(group) == "已排除", "exclude restores and protects");
                Status(false);
                engine.ToggleExclude(group);
                Step(engine, 16, 90, 15, true);
                Status(true);
                engine.Pause(true);
                Check(engine.Lowered == 0 && !engine.Pending, "pause restores before the next sample");
                Status(false);
                Step(engine, 18, 90, 0, true);
                Check(!engine.Enabled && engine.Lowered == 0 && engine.TrimCount == 0 && !engine.Pending, "pause restores and blocks");
                Status(false);
                engine.Pause(false);
                Step(engine, 20, 60, 15, true);
                Status(true);
            }
            Status(false);
        }
        public static int Main()
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "QingXiFixture.exe");
            var start = new ProcessStartInfo(exe, "offscreen") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, WindowStyle = ProcessWindowStyle.Hidden
            };
            using (child = Process.Start(start))
            {
                try
                {
                    RateChecks.Run();
                    PreferenceChecks.Run();
                    ReboundBoundary();
                    Check(child.StandardOutput.ReadLine() == "ready", "fixture startup");
                    identity = Member.Read(Native.Entries().Single(e => e.Id == child.Id));
                    Check(identity != null && String.Equals(identity.Path, exe, StringComparison.OrdinalIgnoreCase), "fixture identity");
                    var windows = new Windows();
                    Check(windows.Valid && windows.Open.Contains(child.Id) && !windows.Min.Contains(child.Id) &&
                        Native.Foreground() > 0 && Native.Foreground() != child.Id, "non-minimized background fixture");
                    var observation = new Observer().Read();
                    group = observation.Groups.SingleOrDefault(g => g.Path == identity.Path && g.Members.Any(p => p.Key == identity.Key));
                    Guard();
                    Console.WriteLine("Audio snapshot available: " + (observation.Audio != null));
                    using (var hook = new ForegroundEvents(pid => { })) Check(hook.Registered, "foreground hook registered");
                    using (handle = identity.Acquire(Native.Change))
                    {
                        Check(handle != null, "only child handle acquired");
                        Status(false);
                        Memory();
                        Cpu();
                        ManualCpu();
                        Options();
                        ExternalOverrides();
                        Protections();
                        VerifyData();
                    }
                    child.StandardInput.WriteLine("quit");
                    Check(child.WaitForExit(5000) && child.ExitCode == 0, "fixture clean exit");
                    return 0;
                }
                catch (Exception e) { Console.WriteLine(e); return 1; }
                finally
                {
                    if (!child.HasExited) { child.StandardInput.Close(); child.WaitForExit(3000); }
                }
            }
        }
    }
}
