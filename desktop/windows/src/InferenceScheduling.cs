using System;
using System.Runtime.InteropServices;

namespace Wiggle {
// Request high QoS for this desktop process. The scheduler still chooses
// cores. Keep any explicit execution-speed policy supplied by the host.
internal static class InferenceScheduling {
    const int ProcessPowerThrottling = 4;
    const uint ExecutionSpeed = 1;
    [StructLayout(LayoutKind.Sequential)]
    struct Policy {
        public uint Version, ControlMask, StateMask;
    }

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]
    static extern bool GetProcessInformation(IntPtr process, int kind, ref Policy policy, int size);
    [DllImport("kernel32.dll")]
    static extern bool SetProcessInformation(IntPtr process, int kind, ref Policy policy, int size);

    internal static bool PreferLowLatency() {
        try {
            IntPtr process = GetCurrentProcess();
            int size = Marshal.SizeOf(typeof(Policy));
            var policy = new Policy { Version = 1 };
            if (!GetProcessInformation(process, ProcessPowerThrottling, ref policy, size))
                return false;
            if ((policy.ControlMask & ExecutionSpeed) != 0)
                return (policy.StateMask & ExecutionSpeed) == 0;
            policy.ControlMask |= ExecutionSpeed;
            policy.StateMask &= ~ExecutionSpeed;
            return SetProcessInformation(process, ProcessPowerThrottling, ref policy, size);
        } catch (EntryPointNotFoundException) {
            // Older Windows builds retain the default scheduler.
            return false;
        }
    }
}
}
