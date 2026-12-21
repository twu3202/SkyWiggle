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
    internal long Version;
}
// One owner per active turn. Only the caller of Decide can request dispatch.
// Push and Hint coalesce updates. There is one model, one worker and no frame queue.
internal sealed class Flow : IDisposable {
    readonly object sync=new object();
    readonly CancellationToken token;
    readonly Thread worker;
    readonly Shot previous;
    readonly Model.Region[] boxes;
    readonly List<long[]> spans=new List<long[]>();
    public int Frames,Identical,Runs,Discarded,Hits,Rechecks;
    public Action<string,double[],ActionPoint> Trace {get;set;}
    Shot latest;
    long time,version,revision;
    double ratio,confidence;
    int stable,count;
    bool closed,dirty,final;
    Command request;
    Draft draft;
    Exception fatal,failed;
    public static long Now {get{return Stopwatch.GetTimestamp();}}
    static double Ms(long t){return t*1000.0/Stopwatch.Frequency;}
    public Flow(CancellationToken cancel,Shot prior=null,Model.Region[] regions=null){
        token=cancel;previous=prior;boxes=regions;
        worker=new Thread(Work){IsBackground=true,Name="SkyWiggle vision"};
        worker.Start();
    }
    void Check(){
        token.ThrowIfCancellationRequested();
        if(fatal!=null)throw fatal;
        if(closed)throw new ObjectDisposedException("Flow");
    }
    public void Fail(Exception e){lock(sync){if(fatal==null)fatal=e;Monitor.PulseAll(sync);}}
    void Schedule(){
        dirty=latest!=null && request!=null;
        draft=null;failed=null;revision++;Monitor.PulseAll(sync);
    }
    public void Push(Shot image,long timestamp){
        lock(sync){
            if(closed||token.IsCancellationRequested||fatal!=null||timestamp<=time)return;
            Frames++;
            if(latest!=null){
                if(!latest.SameSource(image)){Fail(new Halt("画面来源已改变。"));return;}
                if(ReferenceEquals(latest,image)||latest.Identical(image)){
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
    void Set(Command cmd,bool isFinal,double conf,bool withdrawn=false){
        bool same=cmd!=null && Key(cmd)==Key(request);
        request=cmd;final=isFinal;confidence=conf;count=cmd==null?0:same?count+1:1;
        if(!same)Schedule();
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
    void Work(){
        try{
            using(var model=new Model())for(;;){
                long rev,v;Shot image;Command cmd;bool speculative;
                lock(sync){
                    while(!dirty&&!closed&&fatal==null&&!token.IsCancellationRequested)Monitor.Wait(sync,25);
                    if(closed||fatal!=null||token.IsCancellationRequested)return;
                    dirty=false;rev=revision;v=version;image=latest;cmd=request;speculative=!final;Runs++;
                }
                long start=Now;
                ActionPoint plan=null;Exception error=null;
                try{plan=model.Infer(image,cmd,previous,boxes,true).GetAwaiter().GetResult();}
                catch(Exception e){error=e;}
                long end=Now;
                lock(sync){
                    if(closed)return;
                    spans.Add(new[]{start,end});
                    if(rev!=revision){Discarded++;continue;}
                    failed=error;
                    if(error==null)draft=new Draft{Image=image,Version=v,Plan=plan,Start=start,End=end,Speculated=speculative};
                    int k=Sample();
                    if(draft!=null)draft.Gate=k;
                    Monitor.PulseAll(sync);
                }
            }
        }catch(Exception e){Fail(e);}
    }
    public int Overlap(long begin,long end){
        lock(sync){return spans.FindAll(s=>s[0]<end&&s[1]>begin).Count;}
    }
    void Wait(long start,int limit){
        Check();Halt.Unless(Ms(Now-start)<limit,"等待有效画面或推理超时。");
        Monitor.Wait(sync,12);Check();
    }
    public Shot Latest(){
        lock(sync){long start=Now;Check();while(latest==null)Wait(start,2500);return latest;}
    }
    public Draft Decide(Command cmd){
        lock(sync){
            Check();long start=Now;
            Set(cmd,true,1);
            long wanted=version;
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
    public void Validate(Draft d){
        lock(sync){
            Check();
            Halt.Unless(final&&ReferenceEquals(d,draft)&&d.Version==version,"画面或意图已改变，请重新预览。");
        }
    }
    // Last validation under the publisher lock at the dispatch callback.
    // The next worker job is speculative and cannot dispatch a second action.
    public void Commit(Draft d,Shot bound,Command next){
        lock(sync){
            Check();
            if(d!=null)Validate(d);
            Halt.Unless(ReferenceEquals(bound,latest)&&Ms(Now-time)<450,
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
        worker.Join(500);
    }
}
}
