// Adapted from EnergyStar/EnergyStar/Interop/HookManager.cs by Bingxing Wang (2022).
// Commit 18872289ac4de7d22208f1fc5b156abaa904dff8. See bundled EnergyStar-LICENSE.txt.
using System;
using System.Runtime.InteropServices;

namespace QingXi
{
    internal sealed class ForegroundEvents : IDisposable
    {
        private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int objectId, int child, uint thread, uint timestamp);
        [DllImport("user32.dll", SetLastError=true)]
        private static extern IntPtr SetWinEventHook(int first,int last,IntPtr module,WinEventProc callback,int processId,int threadId,int flags);
        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);
        private readonly WinEventProc pinned;
        private IntPtr hook;
        internal ForegroundEvents(Action<int> focus)
        {
            // Run out of process on the dispatcher thread. Observe our own window too.
            pinned=delegate(IntPtr h,uint e,IntPtr w,int obj,int child,uint tid,uint ms) {
                int pid;
                if (w!=IntPtr.Zero && Native.GetWindowThreadProcessId(w,out pid)!=0) focus(pid);
            };
            hook=SetWinEventHook(3,3,IntPtr.Zero,pinned,0,0,0);
        }
        internal bool Registered { get { return hook!=IntPtr.Zero; } }
        public void Dispose()
        {
            if(hook!=IntPtr.Zero) UnhookWinEvent(hook);
            hook=IntPtr.Zero;
            GC.KeepAlive(pinned);
        }
    }
}
