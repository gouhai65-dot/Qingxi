using System;

namespace QingXi
{
    // Keep the original process handle until restoration. PID reuse cannot redirect a restore.
    internal sealed class Lease : IDisposable
    {
        internal readonly Member Target;
        internal readonly string GroupKey;
        private readonly Handle handle;
        private bool changedPriority, changedPower, superseded;
        private uint expectedPriority;
        private Native.Power prior;
        internal readonly CpuBudget Budget=new CpuBudget();
        internal void Limit(bool needed)
        {
            // Yield to a manual change for the rest of this lease, even if
            // the application later reverts to the priority we assigned.
            if (!Restoring && expectedPriority != 0)
            {
                uint current = Native.GetPriorityClass(handle);
                if (current != 0 && current != expectedPriority)
                {
                    changedPriority = false;
                    superseded = true;
                }
                Native.Power power;
                if (changedPower && Native.ReadPower(handle, out power) &&
                    (power.Control & power.State & 1) == 0)
                {
                    changedPower = false;
                    superseded = true;
                }
                if (needed && !superseded && current != 0)
                {
                    Budget.Apply(handle);
                    return;
                }
            }
            Budget.Restore(handle);
        }
        internal bool Restoring;
        internal bool HasChange { get { return changedPower || changedPriority || Budget.Active; } }
        private bool TryIsAlive(out bool alive)
        {
            alive = false;
            long start, exit, k, u;
            if (handle.IsClosed || handle.IsInvalid ||
                !Native.GetProcessTimes(handle, out start, out exit, out k, out u) || start != Target.Created)
                return false;
            alive = exit == 0;
            return true;
        }
        internal bool IsAlive { get { bool alive; return TryIsAlive(out alive) && alive; } }
        internal Lease(Member member, string key, Handle h) { Target = member; GroupKey = key; handle = h; }
        internal void Lower()
        {
            if (Restoring || expectedPriority != 0 || !IsAlive) return;
            uint priority = Native.GetPriorityClass(handle);
            if (priority != Native.Normal && priority != Native.Below && priority != Native.Idle) return;
            expectedPriority = priority;
            if (priority == Native.Normal) changedPriority = Native.SetPriorityClass(handle, Native.Below);
            if (changedPriority) expectedPriority = Native.Below;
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
            if (!HasChange) return true;
            // A failed query is not evidence of exit. Keep ownership for retry.
            bool alive;
            if (!TryIsAlive(out alive)) return false;
            Budget.Restore(handle);
            if (!alive)
            {
                changedPriority = changedPower = false;
                return !HasChange;
            }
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
        public void Dispose()
        {
            if (handle.IsClosed) return;
            try { if (HasChange) Restore(); }
            finally { handle.Dispose(); }
        }
    }

}
