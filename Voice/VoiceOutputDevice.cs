using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Voice
{
    internal struct VoiceOutputOption
    {
        internal string Id;
        internal string Name;
    }

    // Unity has no per-AudioSource output-device API. The only supported route
    // for a user-selected listening device is the Windows default render
    // endpoint; changing it also moves the game's own audio, so the UI labels
    // that consequence explicitly.
    internal static class VoiceOutputDevice
    {
        private enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
        private enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

        private const int DeviceStateActive = 1;
        private const int StgmRead = 0;
        private const ushort VtLpwstr = 31;

        [StructLayout(LayoutKind.Sequential)]
        private struct PropertyKey
        {
            internal Guid FormatId;
            internal int PropertyId;
        }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropVariant
        {
            [FieldOffset(0)] internal ushort VariantType;
            [FieldOffset(8)] internal IntPtr PointerValue;
            [FieldOffset(8)] internal int IntValue;
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MmDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IMMDeviceCollection devices);
            [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice device);
        }

        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceCollection
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int Item(int index, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int classContext, IntPtr activationParams,
                [MarshalAs(UnmanagedType.IUnknown)] out object instance);
            [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
            [PreserveSig] int GetId(out IntPtr id);
            [PreserveSig] int GetState(out int state);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetAt(int index, out PropertyKey key);
            [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
            [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
            [PreserveSig] int Commit();
        }

        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName, out IntPtr format);
            [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
                [MarshalAs(UnmanagedType.Bool)] bool isDefault, out IntPtr format);
            [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName);
            [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
                IntPtr endpointFormat, IntPtr mixFormat);
            [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
                [MarshalAs(UnmanagedType.Bool)] bool isDefault, IntPtr defaultPeriod, IntPtr minimumPeriod);
            [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceName, IntPtr period);
            [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceName, out int mode);
            [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceName, int mode);
            [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
                [MarshalAs(UnmanagedType.Bool)] bool fxStore, IntPtr key, IntPtr value);
            [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
                [MarshalAs(UnmanagedType.Bool)] bool fxStore, IntPtr key, IntPtr value);
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
                [MarshalAs(UnmanagedType.U4)] ERole role);
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceName,
                [MarshalAs(UnmanagedType.Bool)] bool visible);
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class PolicyConfigClient { }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant value);

        private static readonly PropertyKey FriendlyNameKey = new PropertyKey
        {
            FormatId = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
            PropertyId = 14
        };
        // Windows keeps one default device per role. What each one was before we
        // changed it, and what we changed it to.
        private static readonly ERole[] roles = { ERole.eConsole, ERole.eMultimedia, ERole.eCommunications };
        private static string[] originalDefaults;
        private static string selectedDevice;

        private static string[] CurrentDefaults()
        {
            var result = new string[roles.Length];
            IMMDeviceEnumerator enumerator = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MmDeviceEnumeratorComObject();
                for (var i = 0; i < roles.Length; i++)
                {
                    IMMDevice device = null;
                    try { if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, roles[i], out device) >= 0) result[i] = DeviceId(device); }
                    finally { Release(device); }
                }
            }
            catch { }
            finally { Release(enumerator); }
            return result;
        }

        internal static bool TryRestoreOriginalDefault(out string error)
        {
            error = "";
            if (originalDefaults == null) return true;
            // A role the user moved in Windows meanwhile is theirs; leave it.
            var current = CurrentDefaults(); var restore = new string[roles.Length];
            for (var i = 0; i < roles.Length; i++) if (current[i] == selectedDevice) restore[i] = originalDefaults[i];
            if (!TryApply(restore, current, out error)) return false;
            originalDefaults = null; selectedDevice = null;
            return true;
        }

        internal static List<VoiceOutputOption> Enumerate(out string error)
        {
            var result = new List<VoiceOutputOption>();
            error = "";
            IMMDeviceEnumerator enumerator = null;
            IMMDeviceCollection collection = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)new MmDeviceEnumeratorComObject();
                var hr = enumerator.EnumAudioEndpoints(EDataFlow.eRender, DeviceStateActive, out collection);
                if (hr < 0) throw new COMException("Audio endpoint enumeration failed.", hr);
                int count;
                hr = collection.GetCount(out count);
                if (hr < 0) throw new COMException("Audio endpoint count failed.", hr);
                for (var index = 0; index < count; index++)
                {
                    IMMDevice device = null;
                    try
                    {
                        if (collection.Item(index, out device) < 0 || device == null) continue;
                        var id = DeviceId(device);
                        if (string.IsNullOrEmpty(id)) continue;
                        result.Add(new VoiceOutputOption { Id = id, Name = FriendlyName(device) ?? ("Audio device " + (index + 1)) });
                    }
                    finally { Release(device); }
                }
            }
            catch (Exception exception) { error = exception.Message; }
            finally
            {
                Release(collection);
                Release(enumerator);
            }
            return result;
        }

        internal static bool TrySetDefault(string deviceId, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(deviceId) || deviceId == "@default") return true;
            var current = CurrentDefaults();
            if (!TryApply(new[] { deviceId, deviceId, deviceId }, current, out error)) return false;
            if (originalDefaults == null) originalDefaults = current;
            selectedDevice = deviceId;
            return true;
        }

        // One device per role (null leaves that role alone), all or nothing.
        private static bool TryApply(string[] devices, string[] current, out string error)
        {
            error = "";
            IPolicyConfig policy = null;
            var applied = 0; var changed = false;
            try
            {
                policy = (IPolicyConfig)new PolicyConfigClient();
                for (; applied < roles.Length; applied++)
                {
                    if (string.IsNullOrEmpty(devices[applied]) || devices[applied] == current[applied]) continue;
                    var result = policy.SetDefaultEndpoint(devices[applied], roles[applied]);
                    if (result < 0) throw new COMException("Could not set the Windows output device.", result);
                    changed = true;
                }
            }
            catch (Exception exception)
            {
                error = exception.Message;
                try { while (policy != null && --applied >= 0) if (!string.IsNullOrEmpty(devices[applied]) && !string.IsNullOrEmpty(current[applied])) policy.SetDefaultEndpoint(current[applied], roles[applied]); }
                catch { }
                return false;
            }
            finally { Release(policy); }
            if (!changed) return true;
            // Unity's audio backend may keep its old endpoint until reset.
            try { AudioSettings.Reset(AudioSettings.GetConfiguration()); }
            catch (Exception resetError) { error = "Device changed; restart the game if audio still uses the old output. " + resetError.Message; }
            return true;
        }

        private static string DeviceId(IMMDevice device)
        {
            if (device == null) return null;
            IntPtr pointer;
            if (device.GetId(out pointer) < 0 || pointer == IntPtr.Zero) return null;
            try { return Marshal.PtrToStringUni(pointer); }
            finally { Marshal.FreeCoTaskMem(pointer); }
        }

        private static string FriendlyName(IMMDevice device)
        {
            IPropertyStore store = null;
            try
            {
                if (device.OpenPropertyStore(StgmRead, out store) < 0 || store == null) return null;
                var key = FriendlyNameKey;
                PropVariant value;
                if (store.GetValue(ref key, out value) < 0) return null;
                try
                {
                    if (value.VariantType != VtLpwstr || value.PointerValue == IntPtr.Zero) return null;
                    return Marshal.PtrToStringUni(value.PointerValue);
                }
                finally { PropVariantClear(ref value); }
            }
            catch { return null; }
            finally { Release(store); }
        }

        private static void Release(object instance)
        {
            if (instance == null) return;
            try { if (Marshal.IsComObject(instance)) Marshal.ReleaseComObject(instance); }
            catch { }
        }
    }
}

