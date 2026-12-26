using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace QingXi
{
    // Keep the original process handle until restoration. PID reuse cannot redirect a restore.
    internal sealed class Lease : IDisposable
    {
        internal readonly Member Target;
        internal readonly string GroupKey;
        private readonly Handle handle;
        private bool changedPriority, changedPower;
        private Native.Power prior;
        internal readonly CpuBudget Budget=new CpuBudget();
        internal void Limit(bool needed)
        {
            if(needed && !Restoring) Budget.Apply(handle);
            else Budget.Restore(handle);
        }
        internal bool Restoring;
        internal bool HasChange { get { return changedPower || changedPriority || Budget.Active; } }
        internal bool IsAlive
        {
            get
            {
                long start, exit, k, u;
                return Native.GetProcessTimes(handle, out start, out exit, out k, out u) && exit == 0 && start == Target.Created;
            }
        }
        internal Lease(Member member, string key, Handle h) { Target = member; GroupKey = key; handle = h; }
        internal void Lower()
        {
            uint priority = Native.GetPriorityClass(handle);
            if (priority != Native.Normal && priority != Native.Below && priority != Native.Idle) return;
            if (priority == Native.Normal) changedPriority = Native.SetPriorityClass(handle, Native.Below);
            // Only opt in when execution speed is currently managed by the OS.
            if (Native.ReadPower(handle, out prior) && (prior.Control & 1) == 0)
            {
                Native.Power low = prior;
                low.Control |= 1;
                low.State |= 1;
                changedPower = Native.WritePower(handle, low);
            }
        }
        internal bool Restore()
        {
            Restoring = true;
            if (!IsAlive) return true;
            Budget.Restore(handle);
            if (changedPriority)
            {
                uint current = Native.GetPriorityClass(handle);
                if (current != 0 && (current != Native.Below || Native.SetPriorityClass(handle, Native.Normal)))
                    changedPriority = false;
            }
            Native.Power currentPower;
            if (changedPower && Native.ReadPower(handle, out currentPower))
            {
                // Preserve any unrelated flags modified while the app was minimized.
                if ((currentPower.Control & currentPower.State & 1) == 0) changedPower = false;
                else
                {
                    currentPower.Control = (currentPower.Control & ~1u) | (prior.Control & 1u);
                    currentPower.State = (currentPower.State & ~1u) | (prior.Control & 1u & prior.State);
                    if (Native.WritePower(handle, currentPower)) changedPower = false;
                }
            }
            return !HasChange;
        }
        public void Dispose() { handle.Dispose(); }
    }

}
