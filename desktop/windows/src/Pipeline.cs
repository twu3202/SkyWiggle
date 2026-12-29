using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Threading;

namespace Wiggle {
internal sealed class Draft {
    public Shot Image;
    public ActionPoint Plan;
    public long Start,End;
    public bool Speculated;
    public int Gate;
    internal long Version,Sampled;
}
// One idle engine for a still-displayed image. No flow, preview, command,
// execution rights or live capture task crosses a turn boundary. The next
// request must supply new pixels, including when the old frame looks identical.
internal sealed class VisionCache : IDisposable {
    readonly object sync=new object();
    Timer deadline;
    Model parked;
    long epoch,since;
    readonly int duration;
    internal VisionCache(int milliseconds=30000){duration=milliseconds;}
    internal Model Take(Shot prior,out long owner){
        Model old;
        lock(sync){
            owner=++epoch;
            if(deadline!=null){deadline.Dispose();deadline=null;}
            old=parked;parked=null;
            if(old!=null && prior!=null && old.HasSnapshot(prior)
               && (Flow.Now-since)*1000.0/Stopwatch.Frequency<duration)return old;
        }
        if(old!=null)old.Dispose();
        return null;
    }
    internal bool Save(long owner,Model engine,Shot displayed){
        if(displayed==null||!engine.HasSnapshot(displayed))return false;
        lock(sync){
            if(owner!=epoch||parked!=null)return false;
            since=Flow.Now;
            deadline=new Timer(_=>Expire(owner),null,duration,Timeout.Infinite);
            parked=engine;
            return true;
        }
    }
    void Expire(long? expected){
        Model old;
        lock(sync){
            if(expected.HasValue&&expected.Value!=epoch)return;
            ++epoch;
            if(deadline!=null){deadline.Dispose();deadline=null;}
            old=parked;parked=null;
        }
        if(old!=null)old.Dispose();
    }
    internal void Clear(){Expire(null);}
    public void Dispose(){Clear();}
}
// One owner per active turn. Only the caller of Decide can request dispatch.
// Push and Hint coalesce updates. There is one model, one worker and no frame queue.
internal sealed class Flow : IDisposable {
    readonly object sync=new object();
    readonly CancellationToken token;
    readonly Thread worker;
    // Live turns are exclusive until the previous worker has really exited.
    // Pixel-only replays can use immutable fixtures acquired before the clock.
    static int liveWorker;
    readonly bool live;
    readonly VisionCache cache;
    readonly long lease;
    Model initial;
    Shot retain;
    internal readonly bool Reused;
    readonly Shot previous;
    readonly Model.Region[] boxes;
    readonly List<long[]> spans=new List<long[]>();
    public int Frames,Identical,Runs,Discarded,Hits,Rechecks;
    public Action<string,double[],ActionPoint> Trace {get;set;}
    Shot latest;
    long time,version,revision,acquisition;
    double ratio,confidence;
    int stable,count;
    bool closed,dirty,final;
    Command request;
    Draft draft;
    Exception fatal,failed;
    public static long Now {get{return Stopwatch.GetTimestamp();}}
    static double Ms(long t){return t*1000.0/Stopwatch.Frequency;}
    public Flow(CancellationToken cancel,Shot prior=null,Model.Region[] regions=null,VisionCache reuse=null,bool live=false){
        this.live=live;
        if(live){
            Halt.Unless(Interlocked.CompareExchange(ref liveWorker,1,0)==0,
                        "The previous vision worker is still stopping.");
            time=Now;
            acquisition=Shot.Watermark;
        }
        try{
            cache=reuse;
            if(cache!=null){
                initial=cache.Take(prior,out lease);
                Reused=initial!=null;
            }
            token=cancel;previous=prior;boxes=regions;
            worker=new Thread(Work){IsBackground=true,Name="SkyWiggle vision"};
            worker.Start();
        }catch{
            if(live)Interlocked.Exchange(ref liveWorker,0);
            if(initial!=null)initial.Dispose();
            throw;
        }
    }
    internal void Preserve(Shot displayed){
        lock(sync){
            if(!closed&&fatal==null&&!token.IsCancellationRequested&&ReferenceEquals(displayed,latest))
                retain=displayed;
        }
    }
    void Check(){
        token.ThrowIfCancellationRequested();
        if(fatal!=null)throw fatal;
        if(closed)throw new ObjectDisposedException("Flow");
    }
    public void Fail(Exception e){lock(sync){if(fatal==null)fatal=e;Monitor.PulseAll(sync);}}
    void Schedule(bool notify=true){
        dirty=latest!=null && request!=null;
        draft=null;failed=null;revision++;if(notify)Monitor.PulseAll(sync);
    }
    public void Push(Shot image,long timestamp){
        lock(sync){
            if(closed||token.IsCancellationRequested||fatal!=null)return;
            if(previous!=null&&image.Acquisition<=previous.Acquisition)return;
            timestamp=Math.Min(timestamp,image.Acquired);
            if(timestamp<=0||timestamp<time||image.Acquisition<=acquisition)return;
            acquisition=image.Acquisition;
            Frames++;
            if(latest!=null){
                if(!latest.SameSource(image)){Fail(new Halt("画面来源已改变。"));return;}
                if(latest.Identical(image)){
                    time=timestamp;Identical++;stable++;Monitor.PulseAll(sync);return;
                }
                ratio=Math.Min(1,latest.Changed(image)/81000.0);
            }
            latest=image;time=timestamp;version++;stable=1;Schedule();
        }
    }
    static string Key(Command c){return c==null?"":c.Goal??c.Text;}
    int Sample(bool withdrawn=false){
        var plan=draft==null?null:draft.Plan;
        double[] x={confidence,final?1:0,request==null?0:1,withdrawn?1:0,count,
                    0,plan==null?0:1,stable,time==0?0:Math.Max(0,Ms(Now-time)),ratio};
        var log=Trace;
        if(log!=null)log(Key(request),x,plan);
        var p=GateWeights.Scores(x);
        int k=p[1]>p[0]?1:0;
        return p[2]>p[k]?2:k;
    }
    void Set(Command cmd,bool isFinal,double conf,bool withdrawn=false,bool notify=true){
        bool same=cmd!=null && Key(cmd)==Key(request);
        request=cmd;final=isFinal;confidence=conf;count=cmd==null?0:same?count+1:1;
        if(!same)Schedule(notify);
        if(draft==null && Trace==null)return;
        int k=Sample(withdrawn);
        if(draft!=null)draft.Gate=k;
    }
    public void Hint(string text,float conf){
        Command cmd=null;
        if(text!=null)try{
            var a=Command.Read(text);
            if(a.Length==1 && a[0].Goal!=null)cmd=a[0];
        }catch(Halt){}
        lock(sync){
            if(closed||token.IsCancellationRequested||fatal!=null||final)return;
            Set(cmd,false,float.IsNaN(conf)?0:Math.Max(0,Math.Min(1,conf)),text==null||Command.Negative(text));
        }
    }
    public void Next(Command cmd){
        lock(sync){
            Check();
            // A following step owns a new revision even for "down, down".
            request=null;Set(cmd,false,cmd==null?0:1);
        }
    }
    // Only one owner may call the engine. A parked worker can lend it
    // to a confirmed request for its current immutable frame. Push and
    // cancellation stay responsive while inference runs outside sync.
    Model idle;
    bool borrowed;
    int waitingForDraft;
    bool Predict(Model model,Shot image,Command cmd,long rev,long v,long sampled,bool speculative){
        long start=Now;
        ActionPoint plan=null;Exception error=null;
        try{plan=model.Infer(image,cmd,previous,boxes,true).GetAwaiter().GetResult();}
        catch(Exception e){error=e;}
        long end=Now;
        lock(sync){
            if(closed||token.IsCancellationRequested||fatal!=null)return false;
            spans.Add(new[]{start,end});
            if(rev!=revision||v!=version){Discarded++;return false;}
            failed=error;
            if(error==null)draft=new Draft{Image=image,Version=v,Sampled=sampled,Plan=plan,Start=start,End=end,Speculated=speculative};
            int k=Sample();
            if(draft!=null)draft.Gate=k;
            // An inline caller already owns the result. Only signal other
            // decision waiters here, not the parked worker on every hit.
            if(!borrowed||waitingForDraft!=0)Monitor.PulseAll(sync);
            return error==null;
        }
    }
    void Work(){
        Model model=initial;initial=null;
        try{
            if(model==null)model=new Model();
            for(;;){
                long rev,v,sampled;Shot image;Command cmd;bool speculative;
                lock(sync){
                    idle=model;
                    while(borrowed||(!dirty&&!closed&&fatal==null&&!token.IsCancellationRequested))
                        Monitor.Wait(sync,25);
                    idle=null;
                    if(closed||fatal!=null||token.IsCancellationRequested)return;
                    dirty=false;rev=revision;v=version;sampled=time;image=latest;cmd=request;speculative=!final;Runs++;
                }
                if(!Predict(model,image,cmd,rev,v,sampled,speculative))continue;
                for(;;){
                    lock(sync){
                        if(closed||dirty||fatal!=null||token.IsCancellationRequested
                           ||rev!=revision||v!=version)break;
                    }
                    if(!model.PrepareOne(image))break;
                }
            }
        }catch(Exception e){Fail(e);}
        finally{
            Shot keep;
            lock(sync){
                keep=fatal==null&&ReferenceEquals(retain,latest)?retain:null;
                idle=null;
            }
            try{
                if(model!=null && (cache==null||!cache.Save(lease,model,keep)))model.Dispose();
            }finally{
                if(live)Interlocked.Exchange(ref liveWorker,0);
            }
        }
    }
    public int Overlap(long begin,long end){
        lock(sync){return spans.FindAll(s=>s[0]<end&&s[1]>begin).Count;}
    }
    void Wait(long start,int limit){
        Check();Halt.Unless(Ms(Now-start)<limit,"等待有效画面或推理超时。");
        waitingForDraft++;
        try{Monitor.Wait(sync,12);}
        finally{waitingForDraft--;}
        Check();
    }
    public Shot Latest(){
        lock(sync){long start=Now;Check();while(latest==null)Wait(start,2500);return latest;}
    }
    public Draft Decide(Command cmd){
        long start=Now,wanted,rev,sampled;
        Shot image;Model direct=null;
        lock(sync){
            Check();
            image=latest;
            bool canBorrow=!borrowed && idle!=null && cmd!=null && cmd.Goal!=null
                && image!=null && idle.HasSnapshot(image);
            Set(cmd,true,1,false,!canBorrow);
            wanted=version;rev=revision;sampled=time;
            if(dirty && canBorrow){
                borrowed=true;dirty=false;direct=idle;Runs++;
            }
        }
        if(direct!=null){
            try{Predict(direct,image,cmd,rev,wanted,sampled,false);}
            finally{
                lock(sync){
                    borrowed=false;
                    if(dirty||closed||fatal!=null||token.IsCancellationRequested||waitingForDraft!=0)
                        Monitor.PulseAll(sync);
                }
            }
        }
        lock(sync){
            for(;;){
                Check();
                Halt.Unless(final&&Key(request)==Key(cmd),"候选已撤回。");
                if(failed!=null)throw failed;
                if(draft==null){Wait(start,4500);continue;}
                // Only READY may exit through the predicted fast path. Otherwise run
                // once on the confirmed input, under the same hard safety checks.
                if(draft.Speculated&&draft.Gate!=2){Rechecks++;Schedule();continue;}
                if(draft.Speculated && draft.End<=start && wanted==draft.Version)Hits++;
                return draft;
            }
        }
    }
    // Bind a human-confirmed point to this flow and this fresh capture.
    // Subsequent publications can invalidate it but never recompute it.
    public Draft Bind(Preview preview,Command command,bool physical){
        Shot image=Latest();
        lock(sync){
            Check();
            Halt.Unless(preview!=null&&ReferenceEquals(image,latest)&&!final&&request==null,
                        "The preview changed. Check the point again.");
            var plan=preview.Reuse(image,command,physical);
            revision++;final=true;dirty=false;failed=null;
            draft=new Draft{Image=image,Version=version,Sampled=time,Plan=plan};
            return draft;
        }
    }
    public void Validate(Draft d){
        lock(sync){
            Check();
            Halt.Unless(final&&d!=null&&ReferenceEquals(d,draft)&&d.Version==version,"画面或意图已改变，请重新预览。");
        }
    }
    // Last validation under the publisher lock at the dispatch callback.
    // The next worker job is speculative and cannot dispatch a second action.
    public void Commit(Draft d,Shot bound,Command next){
        lock(sync){
            Check();
            Validate(d);
            Halt.Unless(ReferenceEquals(bound,d.Image)&&ReferenceEquals(bound,latest)
                        &&d.Sampled>0&&d.Sampled<=time&&Ms(Now-d.Sampled)<450,
                        "提交前画面已变化或过期，已取消。");
            Next(next);
        }
    }
    public int After(Shot before,ActionPoint a,long sentTicks,int timeoutMs){
        lock(sync){
            long seen=-1;
            for(;;){
                Check();
                if(Ms(Now-sentTicks)>=timeoutMs)return 0;
                if(time>sentTicks && version!=seen && latest!=null){
                    seen=version;
                    int d=a.Direction==0?before.Changed(latest):before.ScrollDelta(latest,a.At);
                    if(d>12)return d;
                }
                Monitor.Wait(sync,Math.Max(1,Math.Min(10,timeoutMs-(int)Ms(Now-sentTicks))));
            }
        }
    }
    public void Dispose(){
        lock(sync){closed=true;Monitor.PulseAll(sync);}
        if(!worker.Join(500)){
            // Never hand a timed-out lease to a later command. The live
            // worker lock remains held until the worker's finally completes.
            lock(sync){retain=null;}
            if(cache!=null)cache.Clear();
        }
    }
}
}
