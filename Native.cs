using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace QingXi
{
    internal sealed class Handle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public Handle() : base(true) { }
        protected override bool ReleaseHandle() { return Native.CloseHandle(handle); }
    }

    internal static class Native
    {
        internal const uint Query = 0x1000, Change = 0x200, Quota = 0x100;
        internal const uint Normal = 32, Below = 0x4000, Idle = 64;
        private static readonly int Me = Process.GetCurrentProcess().Id;
        private static readonly int Session = Process.GetCurrentProcess().SessionId;
        private static readonly SecurityIdentifier User = GetUser();
        private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
        private static readonly HashSet<string> Excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "System", "Registry", "csrss", "wininit", "services", "lsass", "lsm", "svchost", "smss",
            "dwm", "conhost", "sihost", "ctfmon", "winlogon", "taskhostw", "explorer", "taskmgr",
            "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "RuntimeBroker",
            "ApplicationFrameHost", "TextInputHost", "ShellHost", "msedgewebview2", "Widgets",
            "SecurityHealthSystray", "SecHealthUI", "MsMpEng", "audiodg", "fontdrvhost", "WUDFHost",
            "dllhost", "rundll32", "CredentialUIBroker", "LockApp", "SystemSettings", "SearchApp",
            "WindowsTerminal","OpenConsole","PhoneExperienceHost","PowerToys","PowerToys.Run",
            "LogiOptionsPlus","lghub","Razer Synapse","WeaselServer","SogouCloud","CHSIME",
            "ScreenClippingHost","SnippingTool","OneDrive","OneDriveSetup","obs64","obs32",
            "XboxGameBar","GameBar","GameBarFTServer","GameBarPresenceWriter",
            "Zoom","TencentMeeting","wemeetapp","Teams","ms-teams","QingXi","轻息","轻息2"
        };
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct Entry
        {
            internal uint Size, Usage;
            internal int Id;
            internal UIntPtr Heap;
            internal uint Module, Threads;
            internal int Parent, Priority;
            internal uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Name;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Counters
        {
            internal uint Size, PageFaults;
            internal UIntPtr Peak, Working, A, B, C, D, E, F;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Power
        {
            internal uint Version, Control, State;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Transfers { internal ulong Reads,Writes,Other,ReadBytes,WriteBytes,OtherBytes; }
        [DllImport("kernel32.dll")] internal static extern bool GetProcessIoCounters(Handle h,out Transfers counters);
        internal delegate bool WindowProc(IntPtr hwnd, IntPtr data);
        [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] internal static extern Handle OpenProcess(uint rights, bool inherit, int id);
        [DllImport("kernel32.dll")] private static extern Handle CreateToolhelp32Snapshot(uint flags, int id);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern bool Process32FirstW(Handle h, ref Entry entry);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern bool Process32NextW(Handle h, ref Entry entry);
        [DllImport("kernel32.dll")] private static extern bool ProcessIdToSessionId(int id, out int session);
        [DllImport("kernel32.dll")] internal static extern bool GetProcessTimes(Handle h, out long created, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern bool QueryFullProcessImageNameW(Handle h, int flags, StringBuilder path, ref int size);
        [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(Handle h, uint rights, out Handle token);
        [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(Handle token, int info, IntPtr buffer, int size, out int needed);
        [DllImport("kernel32.dll")] private static extern bool IsProcessCritical(Handle h, out bool critical);
        [DllImport("kernel32.dll")] private static extern bool K32GetProcessMemoryInfo(Handle h, ref Counters data, uint size);
        [DllImport("kernel32.dll")] internal static extern bool K32EmptyWorkingSet(Handle h);
        [DllImport("kernel32.dll")] internal static extern uint GetPriorityClass(Handle h);
        [DllImport("kernel32.dll")] internal static extern bool SetPriorityClass(Handle h, uint priority);
        [DllImport("kernel32.dll")] private static extern bool GetProcessInformation(Handle h, int type, ref Power power, int size);
        [DllImport("kernel32.dll")] private static extern bool SetProcessInformation(Handle h, int type, ref Power power, int size);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(WindowProc callback, IntPtr data);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr w);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr w);
        [DllImport("user32.dll")] internal static extern int GetWindowTextLengthW(IntPtr w);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr w, out int id);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern int GetWindowLongW(IntPtr h, int index);
        internal static int Foreground()
        {
            int id;
            return GetWindowThreadProcessId(GetForegroundWindow(), out id) != 0 ? id : 0;
        }
        internal static List<Entry> Entries()
        {
            List<Entry> result = new List<Entry>();
            using (Handle snap = CreateToolhelp32Snapshot(2, 0))
            {
                Entry e = new Entry { Size = (uint)Marshal.SizeOf(typeof(Entry)) };
                if (!snap.IsInvalid && Process32FirstW(snap, ref e))
                    do { result.Add(e); } while (Process32NextW(snap, ref e));
            }
            return result;
        }
        private static SecurityIdentifier GetUser()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) return identity.User;
        }
        private static bool SameUser(Handle h)
        {
            Handle token;
            if (!OpenProcessToken(h, 8, out token)) return false;
            using (token)
            {
                IntPtr buffer = Marshal.AllocHGlobal(128);
                try
                {
                    int needed;
                    return GetTokenInformation(token, 1, buffer, 128, out needed)
                        && User.Equals(new SecurityIdentifier(Marshal.ReadIntPtr(buffer)));
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
        }
        internal static string ImagePath(Handle h)
        {
            int len = 1024;
            StringBuilder path = new StringBuilder(len);
            return !h.IsInvalid && QueryFullProcessImageNameW(h, 0, path, ref len) ? path.ToString() : "";
        }
        internal static bool Eligible(Handle h, int id, string path)
        {
            int session;
            bool critical;
            return id > 4 && id != Me && !h.IsInvalid && path.Length > 3 && path[1] == ':'
                && !path.StartsWith(Windows, StringComparison.OrdinalIgnoreCase)
                && !Excluded.Contains(Path.GetFileNameWithoutExtension(path))
                && ProcessIdToSessionId(id, out session) && session == Session
                && IsProcessCritical(h, out critical) && !critical && SameUser(h);
        }
        internal static long WorkingSet(Handle h)
        {
            Counters c = new Counters { Size = (uint)Marshal.SizeOf(typeof(Counters)) };
            return K32GetProcessMemoryInfo(h, ref c, c.Size) ? (long)c.Working.ToUInt64() : -1;
        }
        internal static bool ReadPower(Handle h, out Power power)
        {
            power = new Power { Version = 1 };
            return GetProcessInformation(h, 4, ref power, 12);
        }
        internal static bool WritePower(Handle h, Power power)
        {
            return SetProcessInformation(h, 4, ref power, 12);
        }
    }
}
