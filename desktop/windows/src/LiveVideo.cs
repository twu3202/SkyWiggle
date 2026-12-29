using System;
using System.Diagnostics;
using System.Threading;

namespace Wiggle {
// Lifetime is one user-initiated turn. Never enumerate or capture any other window.
internal sealed class LiveVideo : IDisposable {
    static int active;
    readonly Turn turn;
    readonly Flow flow;
    readonly CancellationToken token;
    readonly Thread pump;
    volatile bool stop;
    volatile string backend="starting";
    public int Refreshes=0;
    public string Backend{get{return backend;}}
    public LiveVideo(Turn target,Flow output,CancellationToken cancellation){
        turn=target;flow=output;token=cancellation;
        pump=new Thread(Run){IsBackground=true,Name="SkyWiggle video"};
        Halt.Unless(Interlocked.CompareExchange(ref active,1,0)==0,
                    "上一轮采集还在关闭。持续出现时请退出并重新打开。");
        try{pump.Start();}catch{Interlocked.Exchange(ref active,0);throw;}
    }
    bool Running{get{return !stop&&!token.IsCancellationRequested;}}
    void Run(){
        try{
            turn.VideoCheck();
#if OPTIONAL_WGC
            try{
                using(var video=new WindowVideo(turn.T,turn.Bounds)){
                    long last=Flow.Now,previous=0;
                    backend="WGC";
                    while(Running){
                        turn.VideoCheck();
                        Shot frame=video.Read(25);
                        turn.VideoCheck();
                        if(frame!=null){
                            long stamp=(long)(video.FrameTime100ns*(Stopwatch.Frequency/10000000.0));
                            last=Flow.Now;
                            Halt.Unless(stamp>0&&Math.Abs(last-stamp)<Stopwatch.Frequency,"视频时钟无效。");
                            if(stamp<previous)continue;
                            previous=stamp;
                            // WGC can report a predicted composition time. Never date
                            // a frame later than its actual delivery to the worker.
                            flow.Push(frame,Math.Min(stamp,last));
                        }else if((Flow.Now-last)>Stopwatch.Frequency/4){
                            // A static window can stop producing compositor updates.
                            if(flow.Frames==0)break;
                            var now=Flow.Now;
                            flow.Push(turn.Capture(),now);
                            last=Flow.Now;Refreshes++;
                        }
                    }
                }
            }catch(DllNotFoundException){}
            catch(EntryPointNotFoundException){}
            catch(InvalidOperationException){
                if(backend=="WGC")throw new Halt("视频源中断，已停止。");
            }
            if(!Running)return;
#endif
            backend="GDI";
            while(Running){
                var stamp=Flow.Now;
                flow.Push(turn.Capture(),stamp);
                if(token.WaitHandle.WaitOne(25))return;
            }
        }catch(Exception e){if(Running)flow.Fail(e);}
        finally{Interlocked.Exchange(ref active,0);}
    }
    public void StopForPhysical(){
        stop=true;Halt.Unless(pump.Join(500),"采集尚未停止，已取消鼠标操作。");
    }
    public void Dispose(){
        stop=true;
        // Run releases the active-capture lock. Never release it on timeout.
        if(!pump.Join(500))flow.Fail(new Halt("The previous capture is still stopping."));
    }
}
}
