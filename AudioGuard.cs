using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace QingXi
{
    // Core Audio, metadata only. No stream activation, capture or volume access.
    // Refresh on a background MTA thread. null means "unknown", never "idle".
    internal static class AudioGuard
    {
        private const int AllFlows = 2, Active = 1, ClassContextAll = 23;

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class Enumerator { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        private interface IMMDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
        private interface IMMDeviceCollection
        {
            void GetCount(out uint count);
            void Item(uint index, out IMMDevice device);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        private interface IMMDevice
        {
            void Activate(ref Guid iid, int context, IntPtr parameters, out IAudioSessionManager2 manager);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
        private interface IAudioSessionManager2
        {
            // First two slots belong to IAudioSessionManager.
            void GetAudioSessionControl(IntPtr id, uint flags, out IntPtr control);
            void GetSimpleAudioVolume(IntPtr id, uint flags, out IntPtr volume);
            void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
        private interface IAudioSessionEnumerator
        {
            void GetCount(out int count);
            void GetSession(int index, out IAudioSessionControl control);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
        private interface IAudioSessionControl
        {
            void GetState(out int state);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),
            Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
        private interface IAudioSessionControl2
        {
            // Preserve the native vtable positions, including all 9 inherited methods.
            void GetState(out int state);
            void GetDisplayName(out IntPtr value);
            void SetDisplayName(IntPtr value, IntPtr context);
            void GetIconPath(out IntPtr value);
            void SetIconPath(IntPtr value, IntPtr context);
            void GetGroupingParam(out Guid group);
            void SetGroupingParam(ref Guid group, IntPtr context);
            void RegisterAudioSessionNotification(IntPtr sink);
            void UnregisterAudioSessionNotification(IntPtr sink);
            void GetSessionIdentifier(out IntPtr id);
            void GetSessionInstanceIdentifier(out IntPtr id);
            [PreserveSig] int GetProcessId(out uint pid);
            [PreserveSig] int IsSystemSoundsSession();
        }

        private static void Release(object obj)
        {
            if (obj != null) Marshal.ReleaseComObject(obj);
        }

        internal static HashSet<int> ActivePids()
        {
            try
            {
                var ids = new HashSet<int>();
                IMMDeviceEnumerator source = null;
                IMMDeviceCollection devices = null;
                try
                {
                    source = (IMMDeviceEnumerator)new Enumerator();
                    source.EnumAudioEndpoints(AllFlows, Active, out devices);
                    uint count;
                    devices.GetCount(out count);
                    for (uint i = 0; i < count; i++)
                    {
                        IMMDevice device = null;
                        try
                        {
                            devices.Item(i, out device);
                            if (!ReadEndpoint(device, ids)) return null;
                        }
                        finally { Release(device); }
                    }
                    return ids;
                }
                finally { Release(devices); Release(source); }
            }
            // COM activation, interface queries and HRESULT failures all mean
            // that the snapshot is incomplete. Do not return a partial set.
            catch (Exception) { return null; }
        }

        private static bool ReadEndpoint(IMMDevice device, HashSet<int> ids)
        {
            IAudioSessionManager2 manager = null;
            IAudioSessionEnumerator sessions = null;
            try
            {
                Guid iid = typeof(IAudioSessionManager2).GUID;
                device.Activate(ref iid, ClassContextAll, IntPtr.Zero, out manager);
                manager.GetSessionEnumerator(out sessions);
                int count;
                sessions.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl control = null;
                    try
                    {
                        sessions.GetSession(i, out control);
                        int state;
                        control.GetState(out state);
                        if (state != Active) continue;
                        // Both interfaces share one RCW. Release it once, below.
                        IAudioSessionControl2 details = (IAudioSessionControl2)control;
                        uint pid;
                        int hr = details.GetProcessId(out pid);
                        if (hr < 0) return false;
                        // Multi-process sessions identify only the creator. Unless
                        // it is the system sounds session, protect conservatively.
                        if (hr != 0 || pid == 0)
                        {
                            if (details.IsSystemSoundsSession() == 0) continue;
                            return false;
                        }
                        ids.Add(unchecked((int)pid));
                    }
                    finally { Release(control); }
                }
                return true;
            }
            finally { Release(sessions); Release(manager); }
        }
    }
}
