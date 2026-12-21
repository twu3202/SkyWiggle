using System.Threading;

namespace Wiggle {
// The desktop package supports local CPU dictation only. Shared speech code
// must never start a worker or accept an unverified request for an action.
internal static class Gpu {
    public static bool Online { get { return false; } }
    public static void Wait(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        throw new Halt("Only draft dictation is available. No input was sent.");
    }
    public static GpuTicket Submit(byte[] pcm,int beginMs,int endMs,int generation){return null;}
    public static void Close(){}
}

internal sealed class GpuTicket {
    private GpuTicket(){}
    public bool Fault { get { return true; } }
    public bool Done { get { return false; } }
    public bool Abandoned { get; set; }
    public long Sent { get; private set; }
    public long Received { get; private set; }
    public string Text { get; private set; }
    public int Begin { get; private set; }
    public int Generation { get; private set; }
}
}
