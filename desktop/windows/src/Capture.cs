using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace Wiggle {
// Owned by one MTA worker. The caller keeps the normal input and occlusion
// checks, and disposes on this same worker before switching capture sources.
internal sealed class WindowVideo : IDisposable {
    const string Library="SkyCapture.dll";
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    static extern int sky_open(IntPtr hwnd,uint pid,uint tid,int x,int y,int width,int height,out IntPtr state);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    static extern int sky_read(IntPtr state,int timeoutMs,IntPtr dst,int stride,int capacity,out long timestamp);
    [DllImport(Library,CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    static extern void sky_close(IntPtr state);

    readonly Thread worker=Thread.CurrentThread;
    readonly Target target;
    readonly Rectangle rect;
    readonly Bitmap bitmap;
    IntPtr state;

    // WGC SystemRelativeTime (QPC clock, 100 ns units), last successful read.
    public long FrameTime100ns {get; private set;}

    static void RequireSuccess(int result){
        if(result!=0)throw new InvalidOperationException("WGC 采集失败 (0x"+result.ToString("X8")+").");
    }
    void CheckOwner(){
        if(Thread.CurrentThread!=worker)throw new InvalidOperationException("采集线程已改变。");
    }
    void CheckTarget(){
        Halt.Unless(target.Bounds()==rect,"采集窗口已移动或大小已改变。");
    }
    public WindowVideo(Target t,Rectangle bounds){
        target=t;rect=bounds;
        CheckTarget();
        bitmap=new Bitmap(rect.Width,rect.Height,PixelFormat.Format32bppArgb);
        try {
            RequireSuccess(sky_open(t.Handle,t.PID,t.Thread,rect.X,rect.Y,rect.Width,rect.Height,out state));
            CheckTarget();
        } catch {
            Dispose();
            throw;
        }
    }
    public Shot Read(int timeoutMs){
        CheckOwner();
        if(state==IntPtr.Zero)throw new ObjectDisposedException("WindowVideo");
        if(timeoutMs<0)throw new ArgumentOutOfRangeException("timeoutMs");
        CheckTarget();
        long timestamp;
        int status;
        var bits=bitmap.LockBits(new Rectangle(Point.Empty,rect.Size),ImageLockMode.WriteOnly,bitmap.PixelFormat);
        try {
            Halt.Unless(bits.Stride==checked(rect.Width*4) && bits.Width==rect.Width && bits.Height==rect.Height,
                        "不支持的采集缓冲区。");
            status=sky_read(state,timeoutMs,bits.Scan0,bits.Stride,checked(bits.Stride*rect.Height),out timestamp);
        } finally {bitmap.UnlockBits(bits);}
        if(status==1)return null; // S_FALSE: no new WGC frame within the wait budget
        RequireSuccess(status);
        var shot=new Shot(bitmap,rect,target.Handle,target.PID);
        Halt.Unless(shot.HasDetail(),"窗口画面为空白或不可读取。");
        CheckTarget();
        FrameTime100ns=timestamp;
        return shot;
    }
    public void Dispose(){
        CheckOwner();
        var previous=state;
        state=IntPtr.Zero;
        try {if(previous!=IntPtr.Zero)sky_close(previous);}
        finally {bitmap.Dispose();}
    }
}
}
