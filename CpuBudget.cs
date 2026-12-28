using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace QingXi
{
    // A soft process-default scheduling preference. Leave thread-specific CPU
    // assignments and hard affinity untouched. The caller owns the process handle.
    internal sealed class CpuBudget
    {
        [DllImport("kernel32.dll")]
        private static extern ushort GetActiveProcessorGroupCount();
        [DllImport("kernel32.dll")]
        private static extern bool GetProcessAffinityMask(Handle h, out UIntPtr process, out UIntPtr system);
        [DllImport("kernel32.dll")]
        private static extern bool GetSystemCpuSetInformation([Out] byte[] data, uint size, out uint used, Handle h, uint flags);
        [DllImport("kernel32.dll")]
        private static extern bool GetProcessDefaultCpuSets(Handle h, [Out] uint[] ids, uint count, out uint used);
        [DllImport("kernel32.dll")]
        private static extern bool SetProcessDefaultCpuSets(Handle h, [In] uint[] ids, uint count);

        private Handle owner;
        private uint[] assigned;
        private bool superseded;
        internal bool Active { get { return assigned != null; } }
        internal int Width { get { return Active ? assigned.Length : 0; } }

        private struct Core
        {
            internal uint Id;
            internal byte Efficiency, Logical, Physical;
        }

        private static uint[] SelectCpus(Handle h)
        {
            if (GetActiveProcessorGroupCount() != 1) return null;
            UIntPtr process, system;
            if (!GetProcessAffinityMask(h, out process, out system) || process == UIntPtr.Zero || process != system)
                return null;
            uint size;
            GetSystemCpuSetInformation(null, 0, out size, h, 0);
            if (size < 32 || size > 65536) return null;
            byte[] data = new byte[size];
            uint used;
            if (!GetSystemCpuSetInformation(data, size, out used, h, 0) || used > size) return null;
            var available = new List<Core>();
            ulong seen = 0;
            int total = 0;
            // SYSTEM_CPU_SET_INFORMATION contains variable-size records. Only
            // consume the documented fields of CpuSetInformation (type 0).
            for (int p = 0; p < used; )
            {
                if (used - p < 8) return null;
                int span = BitConverter.ToInt32(data, p);
                if (span < 8 || span > used - p) return null;
                if (BitConverter.ToInt32(data, p + 4) == 0)
                {
                    if (span < 32 || BitConverter.ToUInt16(data, p + 12) != 0) return null;
                    byte index = data[p + 14];
                    if (index >= 64 || (seen & (1UL << index)) != 0) return null;
                    seen |= 1UL << index;
                    total++;
                    // Ignore parked, allocated, and real-time CPUs.
                    if ((data[p + 19] & 15) == 0)
                        available.Add(new Core {
                            Id = BitConverter.ToUInt32(data, p + 8),
                            Logical = index, Physical = data[p + 15], Efficiency = data[p + 18]
                        });
                }
                p += span;
            }
            if (seen != system.ToUInt64() || total < 8) return null;
            int count = Math.Max(2, total / 4);
            if (available.Count < count * 2) return null;
            // A lower EfficiencyClass is more power efficient. Within a class
            // spread over different cores before using additional SMT siblings.
            var ids = available.GroupBy(c => c.Physical)
                .SelectMany(g => g.OrderByDescending(c => c.Logical).Select((c, n) => new { C = c, Sibling = n }))
                .OrderBy(a => a.C.Efficiency).ThenBy(a => a.Sibling).ThenByDescending(a => a.C.Logical)
                .Take(count).Select(a => a.C.Id).OrderBy(id => id).ToArray();
            return ids.Distinct().Count() == count ? ids : null;
        }

        private bool Matches(Handle h, out bool matches)
        {
            matches = false;
            uint[] ids = new uint[64];
            uint used;
            if (!GetProcessDefaultCpuSets(h, ids, 64, out used) || used > 64) return false;
            matches = used == assigned.Length && ids.Take((int)used).OrderBy(id => id).SequenceEqual(assigned);
            return true;
        }

        internal bool Apply(Handle h)
        {
            if (h == null || h.IsInvalid || h.IsClosed || superseded) return false;
            try
            {
                if (Active)
                {
                    bool matches;
                    if (owner != h || !Matches(h, out matches)) return false;
                    if (matches)
                    {
                        UIntPtr process, system;
                        if (!GetProcessAffinityMask(h, out process, out system)) return false;
                        if (process != UIntPtr.Zero && process == system) return true;
                        // Someone set a hard affinity while the preference was
                        // active. Relinquish only the soft setting we own.
                        if (!Restore(h)) return false;
                        superseded = true;
                        return false;
                    }
                    superseded = true;
                    assigned = null;
                    owner = null;
                    return false;
                }
                uint[] ids = SelectCpus(h);
                uint used;
                if (ids == null || !GetProcessDefaultCpuSets(h, null, 0, out used) || used != 0) return false;
                if (!SetProcessDefaultCpuSets(h, ids, (uint)ids.Length)) return false;
                owner = h;
                assigned = ids;
                return true;
            }
            catch (EntryPointNotFoundException) { return false; }
        }

        internal bool Restore(Handle h)
        {
            if (!Active) return true;
            if (h != owner || h.IsInvalid || h.IsClosed) return false;
            long start, end, kernel, user;
            if (!Native.GetProcessTimes(h, out start, out end, out kernel, out user)) return false;
            if (end == 0)
            {
                bool matches;
                if (!Matches(h, out matches)) return false;
                if (matches && !SetProcessDefaultCpuSets(h, null, 0)) return false;
                if (!matches) superseded = true;
            }
            assigned = null;
            owner = null;
            return true;
        }
    }
}
