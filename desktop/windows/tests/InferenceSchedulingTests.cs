// Compile with src/InferenceScheduling.cs. Run as a separate console program.
// All policy changes apply only to the test process and end with it.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Wiggle {
internal static class InferenceSchedulingTests {
    [StructLayout(LayoutKind.Sequential)]
    struct State { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll")]
    static extern bool GetProcessInformation(IntPtr handle, int kind, ref State policy, int size);
    [DllImport("kernel32.dll")]
    static extern bool SetProcessInformation(IntPtr handle, int kind, ref State policy, int size);

    static State Read(IntPtr self) {
        var s = new State { Version = 1 };
        if (!GetProcessInformation(self, 4, ref s, Marshal.SizeOf(typeof(State))))
            throw new InvalidOperationException("Cannot read the process policy.");
        return s;
    }
    static void Main() {
        using (var p = Process.GetCurrentProcess()) {
            IntPtr self = p.Handle;
            var priority = p.PriorityClass;
            var affinity = p.ProcessorAffinity;
            var original = Read(self);
            if ((original.ControlMask & 1) != 0)
                throw new InvalidOperationException("Run in a fresh process with default QoS.");
            for (int i = 0; i < 2; ++i) {
                if (!InferenceScheduling.PreferLowLatency()) throw new Exception("Request failed.");
                var after = Read(self);
                if (after.ControlMask != (original.ControlMask | 1) ||
                    after.StateMask != (original.StateMask & ~1u))
                    throw new Exception("Unexpected policy.");
            }
            p.Refresh();
            if (p.ProcessorAffinity != affinity || p.PriorityClass != priority)
                throw new Exception("Unexpected changes to CPU affinity or priority.");
            var eco = Read(self);
            eco.StateMask |= 1;
            if (!SetProcessInformation(self, 4, ref eco, Marshal.SizeOf(typeof(State))))
                throw new Exception("Cannot establish explicit EcoQoS for this test process.");
            if (InferenceScheduling.PreferLowLatency()) throw new Exception("Overrode EcoQoS.");
            var final = Read(self);
            if (final.StateMask != eco.StateMask || final.ControlMask != eco.ControlMask)
                throw new Exception("Explicit policy changed.");
            Console.WriteLine("PASS high QoS, repeat call, inherited EcoQoS, priority and affinity");
        }
    }
}
}
