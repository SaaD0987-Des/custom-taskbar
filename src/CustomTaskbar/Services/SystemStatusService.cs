using System;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace CustomTaskbar
{
    /// <summary>
    /// Real system status for the tray segment. Every value comes from
    /// Windows itself; when Windows cannot report a value the method
    /// returns null (or false for the bool-only contracts) so the UI can
    /// hide that segment instead of showing invented data.
    /// </summary>
    public static class SystemStatusService
    {
        // ---- battery (GetSystemPowerStatus) ----

        public static int? BatteryPercent()
        {
            try
            {
                NativeMethods.SYSTEM_POWER_STATUS status;
                if (!NativeMethods.GetSystemPowerStatus(out status)) return null;
                if (status.BatteryFlag == 128) return null;        // no battery (desktop)
                if (status.BatteryFlag == 255) return null;        // unknown
                if (status.BatteryLifePercent == 255) return null; // unknown
                int pct = status.BatteryLifePercent;
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                return pct;
            }
            catch (Exception ex)
            {
                Logger.Error("SystemStatusService.BatteryPercent failed", ex);
                return null;
            }
        }

        public static bool IsCharging()
        {
            try
            {
                NativeMethods.SYSTEM_POWER_STATUS status;
                if (!NativeMethods.GetSystemPowerStatus(out status)) return false;
                if (status.BatteryFlag == 128 || status.BatteryFlag == 255) return false;
                return (status.BatteryFlag & 8) != 0; // charging bit
            }
            catch (Exception ex)
            {
                Logger.Error("SystemStatusService.IsCharging failed", ex);
                return false;
            }
        }

        // ---- volume / mute (Core Audio COM) ----

        public static int? VolumePercent()
        {
            float scalar;
            bool muted;
            if (!TryGetEndpointVolume(out scalar, out muted)) return null;
            int pct = (int)Math.Round(scalar * 100.0);
            if (pct < 0) pct = 0;
            if (pct > 100) pct = 100;
            return pct;
        }

        /// <summary>
        /// False both when unmuted and when Core Audio is unavailable;
        /// use VolumePercent() == null to know the segment should hide.
        /// </summary>
        public static bool IsMuted()
        {
            float scalar;
            bool muted;
            return TryGetEndpointVolume(out scalar, out muted) && muted;
        }

        private static bool TryGetEndpointVolume(out float scalar, out bool muted)
        {
            scalar = 0f;
            muted = false;
            object enumeratorObj = null;
            IMMDevice device = null;
            object volumeObj = null;
            try
            {
                var clsid = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"); // MMDeviceEnumerator
                var type = Type.GetTypeFromCLSID(clsid);
                if (type == null) return false;
                enumeratorObj = Activator.CreateInstance(type);
                var enumerator = (IMMDeviceEnumerator)enumeratorObj;

                // eRender (0), eMultimedia (1): the default playback device.
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) != 0
                    || device == null)
                    return false;

                var iid = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A"); // IAudioEndpointVolume
                if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero,
                        out volumeObj) != 0 || volumeObj == null)
                    return false;

                var volume = (IAudioEndpointVolume)volumeObj;
                if (volume.GetMasterVolumeLevelScalar(out scalar) != 0) return false;
                if (volume.GetMute(out muted) != 0) muted = false;
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("SystemStatusService volume read failed", ex);
                return false;
            }
            finally
            {
                if (volumeObj != null && Marshal.IsComObject(volumeObj))
                    Marshal.ReleaseComObject(volumeObj);
                if (device != null && Marshal.IsComObject(device))
                    Marshal.ReleaseComObject(device);
                if (enumeratorObj != null && Marshal.IsComObject(enumeratorObj))
                    Marshal.ReleaseComObject(enumeratorObj);
            }
        }

        [ComImport, Guid("A95664D2-9614-4F35-A07D-746DE166E643"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
            [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
            [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
            [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams,
                [MarshalAs(UnmanagedType.Interface)] out object interfacePointer);
            [PreserveSig] int OpenPropertyStore(uint access, out IntPtr properties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out uint state);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
            [PreserveSig] int GetChannelCount(out uint channelCount);
            [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
            [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
            [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
            [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
            [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
            [PreserveSig] int GetVolumeStepInfo(out uint step, out uint stepCount);
            [PreserveSig] int VolumeStepUp(ref Guid eventContext);
            [PreserveSig] int VolumeStepDown(ref Guid eventContext);
            [PreserveSig] int QueryHardwareSupport(out uint hardwareSupportMask);
            [PreserveSig] int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
        }

        // ---- Wi-Fi ----

        /// <summary>
        /// True when a wireless adapter is up, false when wireless hardware
        /// exists but none is connected, null when the machine has no
        /// wireless adapter at all (hide the segment). "Up" means the
        /// adapter reports OperationalStatus.Up, i.e. associated with a
        /// network; it does not prove internet reachability (no captive
        /// portal / ping check is performed).
        /// </summary>
        public static bool? WifiConnected()
        {
            try
            {
                bool sawWireless = false;
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.NetworkInterfaceType != NetworkInterfaceType.Wireless80211)
                        continue;
                    sawWireless = true;
                    if (nic.OperationalStatus == OperationalStatus.Up)
                        return true;
                }
                return sawWireless ? (bool?)false : null;
            }
            catch (Exception ex)
            {
                Logger.Error("SystemStatusService.WifiConnected failed", ex);
                return null;
            }
        }
    }
}
