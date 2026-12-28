using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace QingXi
{
    internal sealed class Sample
    {
        internal long TotalBytes = -1, AvailableBytes = -1;
        internal double CpuPercent = -1, MemoryPercent = -1;
        internal ulong SystemTime;
    }

    internal sealed class Meter
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus
        {
            internal uint Length, Load;
            internal ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile;
            internal ulong TotalVirtual, AvailVirtual, AvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

        private static readonly uint StatusSize = (uint)Marshal.SizeOf(typeof(MemoryStatus));
        internal static readonly long Interval = (long)Math.Ceiling(Stopwatch.Frequency * 0.35);
        internal static readonly long MaxInterval = Stopwatch.Frequency * 30L;
        private ulong previousIdle, previousKernel, previousUser;
        private long previousStamp;
        private bool haveBaseline;
        private double lastCpu = -1;

        internal Sample Read()
        {
            Sample sample = new Sample();
            MemoryStatus memory = new MemoryStatus { Length = StatusSize };
            if (GlobalMemoryStatusEx(ref memory) && memory.TotalPhys > 0 &&
                memory.TotalPhys <= long.MaxValue && memory.AvailPhys <= memory.TotalPhys)
            {
                sample.TotalBytes = (long)memory.TotalPhys;
                sample.AvailableBytes = (long)memory.AvailPhys;
                sample.MemoryPercent = 100.0 * (memory.TotalPhys - memory.AvailPhys) / memory.TotalPhys;
            }

            ulong idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user) ||
                kernel > ulong.MaxValue - user || kernel + user == 0)
            {
                haveBaseline = false;
                lastCpu = -1;
                return sample;
            }

            // Return the latest raw time even when we retain the CPU baseline.
            sample.SystemTime = kernel + user;
            long now = Stopwatch.GetTimestamp();
            if (!haveBaseline || now < previousStamp || now - previousStamp > MaxInterval || idle < previousIdle ||
                kernel < previousKernel || user < previousUser)
            {
                lastCpu = -1;
            }
            else if (now - previousStamp < Interval)
            {
                sample.CpuPercent = lastCpu;
                return sample;
            }
            else
            {
                // Kernel time already includes idle time.
                ulong elapsed = sample.SystemTime - (previousKernel + previousUser);
                ulong idleDelta = idle - previousIdle;
                lastCpu = elapsed > 0 && idleDelta <= elapsed
                    ? 100.0 * (elapsed - idleDelta) / elapsed : -1;
            }

            haveBaseline = true;
            previousStamp = now;
            previousIdle = idle;
            previousKernel = kernel;
            previousUser = user;
            sample.CpuPercent = lastCpu;
            return sample;
        }
    }
}
