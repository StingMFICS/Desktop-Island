using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PeripheralBattery
{
    // Look only at the playback session state. No audio buffers or microphone access.
    internal static class HeadsetPlayback
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class DeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevices
        {
            void EnumAudioEndpoints();
            void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevice
        {
            void Activate(ref Guid iid, uint clsCtx, IntPtr args, [MarshalAs(UnmanagedType.IUnknown)] out object value);
            void OpenPropertyStore();
            void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISessionManager
        {
            void GetAudioSessionControl();
            void GetSimpleAudioVolume();
            void GetSessionEnumerator(out ISessions sessions);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISessions
        {
            void GetCount(out int count);
            void GetSession(int index, out IControl session);
        }

        [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IControl { void GetState(out int state); }

        internal static bool Active()
        {
            IDevices devices = null;
            IDevice device = null;
            object manager = null;
            ISessions sessions = null;
            try
            {
                devices = (IDevices)new DeviceEnumerator();
                devices.GetDefaultAudioEndpoint(0, 1, out device);
                string id;
                device.GetId(out id);
                int start = id.LastIndexOf('{');
                if (start < 0) return false;
                string path = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\" + id.Substring(start) + @"\Properties";
                string model = Registry.GetValue(path, "{b3f8fa53-0004-438e-9003-51a46e139bfc},6", null) as string;
                if (!String.Equals(model, "MCHOSE V9 Turbo+", StringComparison.OrdinalIgnoreCase)) return false;
                Guid iid = typeof(ISessionManager).GUID;
                device.Activate(ref iid, 23, IntPtr.Zero, out manager);
                ((ISessionManager)manager).GetSessionEnumerator(out sessions);
                int count;
                sessions.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    IControl session;
                    sessions.GetSession(i, out session);
                    try
                    {
                        int state;
                        session.GetState(out state);
                        if (state == 1) return true;
                    }
                    finally { if (session != null) Marshal.ReleaseComObject(session); }
                }
            }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            catch (System.IO.IOException) { }
            finally
            {
                if (sessions != null) Marshal.ReleaseComObject(sessions);
                if (manager != null) Marshal.ReleaseComObject(manager);
                if (device != null) Marshal.ReleaseComObject(device);
                if (devices != null) Marshal.ReleaseComObject(devices);
            }
            return false;
        }
    }
}
