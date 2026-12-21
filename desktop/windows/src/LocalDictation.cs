using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Wiggle {
// Process-scoped model, new streaming state for every request. No recorder is
// opened by Warm or the offscreen check. No keyboard or desktop action API.
internal static class LocalDictation {
    static readonly Lazy<Task<Online>> loaded=new Lazy<Task<Online>>(()=>Task.Run((Func<Online>)Load));
    static int active;
    static readonly Lazy<Task<Online>> quick=new Lazy<Task<Online>>(()=>Task.Run(delegate{
        var model=Proof.Open(true);
        try{
            using(var empty=new Online.Lane(model))empty.Finish(CancellationToken.None);
            return model;
        }catch{model.Dispose();throw;}
    }));
    static readonly string ReviewPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"large");
    static readonly Lazy<Task<Online>> second=new Lazy<Task<Online>>(()=>Task.Run(delegate{
        try{
            if(Directory.Exists(ReviewPath))return new Online(ReviewPath,3);
        }catch(Exception){/* A draft does not depend on optional rescoring. */}
        return null;
    }));
    static Online Available(){
        var task=second.Value;
        return task.Status==TaskStatus.RanToCompletion?task.Result:null;
    }
    static Online Load(){
        var engine=new Online(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"asr"));
        try{
            using(var empty=new Online.Lane(engine))empty.Finish(CancellationToken.None);
            return engine;
        }catch{engine.Dispose();throw;}
    }
    public static void Warm(){
        // Only CPU dictation is available in this build.
        Task.Run((Action)Endpoint.Warm);
        var task=loaded.Value;
        task.ContinueWith(failed=>GC.KeepAlive(failed.Exception),TaskContinuationOptions.OnlyOnFaulted);
        task.ContinueWith(warmed=>Available(),TaskContinuationOptions.OnlyOnRanToCompletion);
        quick.Value.ContinueWith(failed=>GC.KeepAlive(failed.Exception),TaskContinuationOptions.OnlyOnFaulted);
    }
    public static void Verify(){
        if(Directory.Exists(ReviewPath)){
            using(var check=new Online(ReviewPath,2))
            using(var empty=new Online.Lane(check))empty.Finish(CancellationToken.None);
        }
        using(var check=Proof.Open(true))
        using(var empty=new Online.Lane(check))empty.Finish(CancellationToken.None);
        using(var model=Load()){
            using(var state=new StreamTurn(model,CancellationToken.None)){
                var silent=new byte[160];
                for(int i=0;i<95;++i)state.Push(silent,0);
                if(state.Done||state.Ready||state.Decodes==0)throw new InvalidDataException("ASR smoke");
            }
            using(var stop=new CancellationTokenSource()){
                using(var state=new StreamTurn(model,stop.Token)){
                    stop.Cancel();
                    try{state.Push(new byte[160],0);throw new InvalidDataException("ASR cancellation");}
                    catch(OperationCanceledException){}
                }
            }
        }
    }
    public static Task<string> Listen(CancellationToken token,Action ready,Action<string,bool> caption,DraftEvidence draftEvidence){
        if(draftEvidence==null)throw new ArgumentNullException("draftEvidence");
        return Start(token,ready,caption,null,null,false,null,draftEvidence);
    }
    public static Task<string> ListenAuthorized(CancellationToken token,Action ready,Func<StreamTurn,bool> sample,Action<string,Action> commit,bool protect){
        if(sample==null||commit==null)throw new ArgumentNullException("sample");
        return Start(token,ready,null,sample,commit,protect);
    }
    public static Task<string> ListenPad(CancellationToken token,Action ready,EditTransaction edit){
        if(edit==null)throw new ArgumentNullException("edit");
        return Start(token,ready,null,null,null,false,edit);
    }
    static Task<string> Start(CancellationToken token,Action ready,Action<string,bool> caption,Func<StreamTurn,bool> sample,Action<string,Action> commit,bool protect,EditTransaction edit=null,DraftEvidence draftEvidence=null){
        return Task.Factory.StartNew(()=>{
            if(Interlocked.CompareExchange(ref active,1,0)!=0)throw new Halt("正在关闭上一次听写。");
            try{
                token.ThrowIfCancellationRequested();
                Online model;
                try{
                    var task=loaded.Value;
                    task.Wait(token);
                    model=task.GetAwaiter().GetResult();
                }catch(OperationCanceledException){throw;}
                 catch(Exception){throw new Halt("无法加载离线中文模型，请检查安装包或用键盘输入。");}
                Online verifier;
                if(sample!=null||edit!=null){
                    Gpu.Wait(token);
                    quick.Value.Wait(token);
                    verifier=quick.Value.GetAwaiter().GetResult();
                }else
                verifier=Available();
                Halt.Unless((sample==null&&edit==null)||verifier!=null,"校对模型尚未就绪，不会发送输入。");
                return Capture(model,token,ready,caption,sample,verifier,commit,protect,edit,draftEvidence);
            }finally{Interlocked.Exchange(ref active,0);}
        },token,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    static string Capture(Online model,CancellationToken token,Action ready,Action<string,bool> caption,Func<StreamTurn,bool> sample,Online verifier,Action<string,Action> commit,bool protect,EditTransaction edit,DraftEvidence draftEvidence){
        using(var q=new BlockingCollection<byte[]>(160))
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(token)){
            stop.CancelAfter(16500);
            var watch=stop.Token;
            Exception fault=null;
            Action<Exception> fail=err=>{
                Interlocked.CompareExchange(ref fault,err,null);
                try{stop.Cancel();}catch(ObjectDisposedException){}
            };
            var end=draftEvidence==null?null:draftEvidence.End;
            using(var mic=new Microphone(data=>{
                if(watch.IsCancellationRequested)return;
                try{
                    bool queued=end==null?q.TryAdd(data):end.Enqueue(()=>q.TryAdd(data));
                    if(!queued)fail(new InvalidOperationException("ASR input overrun"));
                }
                catch(ObjectDisposedException){}
            },fail))
            using(watch.Register(mic.RequestStop))
            using(var turn=new StreamTurn(model,watch,(s,valid)=>{
                if(!watch.IsCancellationRequested&&caption!=null)caption(s,valid);
            },true,verifier
                ,sample!=null||edit!=null,sample!=null||edit!=null,sample==null&&edit==null
            )){
                try{
                    watch.ThrowIfCancellationRequested();
                    turn.DictationEnd=end;
                    turn.DraftRisk=draftEvidence;turn.Protect=protect;turn.WatchEdits=edit!=null;
                    if(edit!=null){
                        edit.Watch=watch;
                        Halt.Unless(edit.Active,"控制权已切换，不开始监听。");
                    }
                    mic.Start();watch.ThrowIfCancellationRequested();
                    ready();
                    while(!turn.Done){
                        byte[] b=q.Take(watch);
                        if(b==null||b.Length==0||b.Length%160!=0)throw new InvalidDataException("PCM block");
                        if(end!=null)end.BeginPacket();
                        for(int off=0;off<b.Length&&!turn.Done;off+=160){
                            if(end!=null)end.EndOfPacket=off+160==b.Length;
                            turn.Backlog=q.Count>12;
                            turn.Push(b,off);
                            if(edit!=null){
                                watch.ThrowIfCancellationRequested();
                                if(turn.Backlog)throw new Halt("声音积压，练习已停止。");
                                edit.Step(turn,q.Count==0&&off+160==b.Length);
                                if(edit.Lost||edit.ReturnedAt!=0)return edit.Reason;
                                continue;
                            }
                            if(sample!=null){
                                watch.ThrowIfCancellationRequested();
                                bool prepared=sample(turn);
                                Halt.Unless(!turn.HardVeto&&!turn.ProofFailed&&!turn.Backlog&&!StopIntent.Hard(turn.Partial),
                                    "疑似否定、取消或语音积压，已停止。");
                                if(prepared && turn.ReviewAt>0 && q.Count==0 && off+160==b.Length){
                                    Halt.Unless(turn.CanRelease,
                                        "听写存在改口或未通过校对，未执行。");
                                    watch.ThrowIfCancellationRequested();
                                    // Keep capture running through the foreground
                                    // and pixel checks. Dispose only after the receipt.
                                    Action recheck=delegate{
                                        watch.ThrowIfCancellationRequested();
                                        byte[] next;
                                        int drained=0;
                                        while(q.TryTake(out next)){
                                            if(++drained>12||next==null||next.Length==0||next.Length%160!=0)
                                                throw new Halt("语音队列有积压或数据不完整。");
                                            for(int j=0;j<next.Length;j+=160)
                                                turn.BeforeCharacter(next,j);
                                        }
                                        turn.BeforeCharacter(null,0);
                                        watch.ThrowIfCancellationRequested();
                                    };
                                    recheck();
                                    commit(turn.ReviewRaw,recheck);
                                    return turn.ReviewRaw;
                                }
                            }
                        }
                    }
                    watch.ThrowIfCancellationRequested();
                    if(edit!=null)return edit.Reason;
                    Halt.Unless(sample==null,"未收到有效校对结果，未执行。");
                    if(String.IsNullOrWhiteSpace(turn.Result))throw new Halt("没听清，请重试。");
                    return turn.Result;
                }catch(OperationCanceledException){
                    token.ThrowIfCancellationRequested();
                    if(edit!=null&&edit.AppliedAt!=0)throw new Halt("录音中断，已试写，请核对练习框。");
                    throw new Halt(fault==null?"听写超时，未执行。":"录音中断，已丢弃草稿。");
                }finally{mic.RequestStop();}
            }
        }
    }
}
}
