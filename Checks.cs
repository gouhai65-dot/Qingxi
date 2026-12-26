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
                Check(engine.History.Any(s => s.Contains("工作集") && s.Contains("→")), "working set remeasured");
                VerifyData();
                Step(engine, 317, 86, 0);
                Check(engine.TrimCount == 1, "automatic cooldown at 299 seconds");
                Step(engine, 317, 60, 0, true);
                Check(engine.TrimCount == 1 && engine.Lowered == 1, "manual command honors memory cooldown");
                Status(true);
                Step(engine, 318, 60, 0, true);
                Check(engine.TrimCount == 2 && Native.WorkingSet(handle) < 32 * MB, "manual trim at 300 seconds below RAM threshold");
                VerifyData();
            }
            Status(false);
        }
        private static void Cpu()
        {
            using (var engine = new Engine())
            {
                Step(engine, 0, 60, 0);
                Step(engine, 12, 60, 15);
                Step(engine, 14, 60, 15);
                Check(engine.Lowered == 0, "short CPU burst ignored");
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
                Step(engine, 14, 90, 0, true);
                Check(engine.Lowered == 0 && engine.TrimCount == 0 && engine.Status(group) == "已排除", "exclude restores and protects");
                Status(false);
                engine.ToggleExclude(group);
                Step(engine, 16, 90, 15, true);
                Status(true);
                engine.Pause(true);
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
