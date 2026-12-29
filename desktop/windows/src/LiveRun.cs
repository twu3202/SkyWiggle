using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;

namespace Wiggle {
// Poll pixels, never repeat an input.
internal static class Feedback {
    public static int Observe(Shot before,ActionPoint action,Func<Shot> capture,CancellationToken token){
        var elapsed=Stopwatch.StartNew();
        for(int i=0;;i++){
            token.ThrowIfCancellationRequested();
            var after=capture();
            token.ThrowIfCancellationRequested();
            Halt.Unless(before.SameSource(after),"回读时窗口已变，已停止。");
            int diff=action.Direction==0?before.Changed(after):before.ScrollDelta(after,action.At);
            if(diff>12||i==3||elapsed.ElapsedMilliseconds>=80)return diff;
            if(token.WaitHandle.WaitOne(8<<i))token.ThrowIfCancellationRequested();
        }
    }
}
// An explicit confirmation only applies to the preview the user saw.
internal sealed class Preview {
    readonly Shot frame;
    readonly string command;
    readonly Point point;
    readonly int direction;
    readonly bool mouse;
    readonly string method;
    int consumed;
    ActionPoint permit;
    Shot observation;
    public ActionPoint Reuse(Shot current,Command cmd,bool physical){
        Halt.Unless(Interlocked.CompareExchange(ref consumed,1,0)==0,"The preview has already been used.");
        Halt.Unless(cmd.Text==command && cmd.Direction==direction && physical==mouse &&
            age.ElapsedMilliseconds<30000 && current.Acquisition>frame.Acquisition && frame.Identical(current),
            "预览过期或画面已变，请重新预览。");
        observation=current;
        permit=new ActionPoint{At=point,Direction=direction,Method=method};
        return permit;
    }
    readonly Stopwatch age=Stopwatch.StartNew();
    public Preview(Shot f,Command c,ActionPoint a,bool physical){
        frame=f;method=a.Method;command=c.Text;point=a.At;direction=a.Direction;mouse=physical;
    }
    // Checking the preview for display and consuming the bound approval are
    // distinct. Only the exact proposal returned by Reuse can reach dispatch.
    public static void Consume(Preview seen,Shot frame,Command c,ActionPoint a,bool physical){
        Validate(seen,frame,c,a,physical);
        if(seen==null)return; // an unconfirmed scroll has its own flow guard
        Halt.Unless(ReferenceEquals(frame,seen.observation)&&ReferenceEquals(a,seen.permit)&&
                    Interlocked.CompareExchange(ref seen.consumed,2,1)==1,
                    "This approval is stale or already used.");
    }
    public static void Validate(Preview seen,Shot frame,Command c,ActionPoint a,bool physical){
        Halt.Unless(c.Direction==a.Direction,"动作与预览不匹配。");
        if(seen==null && a.Direction!=0)return;
        Halt.Unless(seen!=null && seen.age.ElapsedMilliseconds<30000 && c.Text==seen.command &&
            physical==seen.mouse && seen.direction==a.Direction && seen.point==a.At &&
            seen.frame.Identical(frame),"预览过期、画面或落点已变化，请重新预览。");
    }
}
// One owner, one selected window and at most four explicit actions per turn.
internal sealed class Turn {
    public readonly Target T;
    readonly IntPtr owner;
    readonly CancellationToken token;
    readonly bool physical;
    readonly int route;
    uint input;
    int sent;
    volatile bool inFlight;
    public int Sent {get{return Volatile.Read(ref sent);}}
    public bool InFlight {get{return inFlight;}}
    public string Receipt(){
        return (Sent==0?"尚无完整派发。":"已派发 "+Sent+" 步。")+(InFlight?"末步可能已部分执行，请先核对。":"");
    }
    bool started;
    IntPtr allowed;
    Rectangle bounds;
    public Turn(Target target,IntPtr panel,CancellationToken cancel,bool useMouse,int scrollRoute=0){
        T=target;owner=panel;token=cancel;physical=useMouse;route=scrollRoute;
        allowed=Win.GetForegroundWindow();
        Halt.Unless(allowed==panel||allowed==T.Handle,"请先激活控制面板或已选窗口。");
        T.Check(); input=Win.InputTime();
    }
    public void Check(){
        token.ThrowIfCancellationRequested();
        Halt.Unless(!Win.Held() && Win.InputTime()==input,"检测到手动输入，已接管。");
        var now=Win.GetForegroundWindow();
        Halt.Unless(now==allowed,"焦点已改变，已交还控制。");
        if(started)Halt.Unless(T.Bounds()==bounds,"窗口移动或大小改变，已停止。");
        else T.Check();
    }
    public async Task Activate(){
        Check();
        if(allowed!=T.Handle){
            Halt.Unless(Win.SetForegroundWindow(T.Handle),"无法激活目标。请先点目标窗口，或退出管理员模式。");
            allowed=T.Handle;
            for(int i=0;i<15 && Win.GetForegroundWindow()!=T.Handle;i++){
                token.ThrowIfCancellationRequested();
                Halt.Unless(Win.GetForegroundWindow()==owner,"目标焦点已改变。");
                await Task.Delay(8,token);
            }
            Check();
            await Task.Delay(24,token);
        }
        bounds=T.Bounds(); started=true; Check();
    }
    public Rectangle Bounds {get{Check();Halt.Unless(started,"未就绪。");return bounds;}}
    public void VideoCheck(){Check();Win.CheckClear(T,Bounds);}
    public Shot Capture() {
        Check();
        Halt.Unless(started,"未就绪。");
        foreach(int x in new[]{1,2,3})foreach(int y in new[]{1,2,3})
            Win.CheckPoint(T,new Point(bounds.Left+bounds.Width*x/4,bounds.Top+bounds.Height*y/4));
        Win.CheckClear(T,bounds);
        var img=Shot.Capture(T,bounds);
        Win.CheckClear(T,bounds);
        Check();
        return img;
    }
    public void Execute(Shot img, ActionPoint a,Command command,Preview seen,Action commit){
        Check();
        Halt.Unless(!InFlight && (!physical || Sent==0),"系统鼠标一次仅允许一步。");
        Halt.Unless(commit!=null,"A live flow is required.");
        Preview.Consume(seen,img,command,a,physical);
        Halt.Unless(started && img.Window==T.Handle && img.Owner==T.PID && img.Source==bounds,"目标窗口不匹配。");
        var p=img.ToDesktop(a.At);
        Halt.Unless(p.X>bounds.Left+3 && p.X<bounds.Right-4 && p.Y>bounds.Top+3 && p.Y<bounds.Bottom-4,"目标位于边缘，已停止。");
        Win.CheckPoint(T,p);
        if(a.Direction==0){
            // Never dispatch a stale pointer after a slower read, OCR or model call.
            var current=Capture();
            Halt.Unless(img.SameArea(current,a.At),"点击位置已变化，请重试。");
        }
        Win.Dispatch(T,p,a.Direction,physical,delegate{
            Check();Win.CheckClear(T,bounds);Win.CheckPoint(T,p);
            commit();
            inFlight=true;
            if(token.IsCancellationRequested){inFlight=false;token.ThrowIfCancellationRequested();}
        },route);
        Interlocked.Increment(ref sent);inFlight=false;
        // A physical batch can update the input clock. Only allow a readback
        // after this point. The turn can never send another physical event.
        if(physical)input=Win.InputTime();
    }
}
}
